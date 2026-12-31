using System.IO.Abstractions;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using WheelWizard.ApplicationData;
using WheelWizard.Dolphin.Paths;
using WheelWizard.Shared.Binary;
using WheelWizard.Shared.IO;
using WheelWizard.Shared.Processes;
using WheelWizard.WiiManagement;

namespace WheelWizard.Native;

/// <summary>
/// The Miis of the native programs and of Dolphin. The native programs have a console memory (NAND) of their own and no Mii Channel, so they get Dolphin's list when
/// they start. The packs' own Mii Creator can make and change Miis in the native version as well, and what it did comes into Dolphin's list first.
/// </summary>
public interface INativeMiis
{
    /// <summary>For the start of a native program: it gets Dolphin's Miis, after Dolphin got what was made or changed in the native version.</summary>
    void Exchange();

    /// <summary>For whoever is about to read Dolphin's Miis: what was made or changed in the native version is among them afterwards.</summary>
    /// <returns><see langword="false"/> while some are waiting for Dolphin to be closed.</returns>
    bool BringBack();
}

public sealed class NativeMiis(
    IFileSystem fileSystem,
    IApplicationDataLocation applicationData,
    IDolphinPaths dolphinPaths,
    IProcessLauncher processes,
    ILogger<NativeMiis> logger
) : INativeMiis
{
    // The console's list of Miis (RFL_DB.dat): a word, 100 places of 74 bytes, more, and the checksum of everything before it
    private const int FirstPlace = 4;
    private const int PlaceCount = 100;
    private const int MiiSize = 74;
    private const int IdOffset = 0x18; // eight bytes: when it was made, and by which console. None in a free place
    private const int ChecksumOffset = 0x1F1DE;

    /// <summary>
    /// What the native version's list was when Dolphin's was last copied there, and the hash of that. It stays beside that list, because deleting the native programs keeps
    /// their NAND. The packs look for it as well: without it, as with launchers up to 1.12, their Mii Creator doesn't save anything there, because it would be gone at the
    /// next start. Until there was something to copy it is empty.
    /// </summary>
    private const string GivenExtension = ".given";

    /// <summary>
    /// The hashes of the last lists that were given, beside Dolphin's list. Only when the given one is among them, a Mii that isn't there was erased. The folder's path can't
    /// tell: the folder may have been deleted and made anew, be from a backup, or have got the data of another Dolphin. There are several, because more than one computer can
    /// use the same Dolphin folder.
    /// </summary>
    private const string KnownExtension = ".known";
    private const int KnownLists = 16;
    private const int HashSize = SHA256.HashSizeInBytes;

    private readonly Lock _gate = new();
    private (DateTime Native, DateTime Dolphin, string Folder) _seen; // the last changes of the lists, and Dolphin's folder, when nothing in the one was missing in the other

    private string NativeListPath => fileSystem.Path.GetMiiDbFilePath(NativeBuildService.NandIn(applicationData.DirectoryPath));

    public void Exchange() => Run(copiesAlways: true);

    public bool BringBack() => Run(copiesAlways: false);

    private bool Run(bool copiesAlways)
    {
        lock (_gate)
        {
            try
            {
                var native = NativeListPath;
                var wii = dolphinPaths.WiiFolderPath;
                var dolphin = string.IsNullOrWhiteSpace(wii) ? "" : fileSystem.Path.GetMiiDbFilePath(wii);
                var knownPath = fileSystem.Path.ChangeExtension(dolphin, KnownExtension);
                if (
                    !copiesAlways
                    && (
                        dolphin.Length == 0
                        || !fileSystem.File.Exists(native)
                        || LastChanges(native, dolphin, wii) == _seen && fileSystem.File.Exists(knownPath)
                    )
                )
                    return true;
                // While there is no whole list, the next one there is another one: a game, the setup or My Miis makes it
                if (Read(dolphin) is not { } list || !IsWhole(list))
                    ListIsAnother(fileSystem, dolphin);
                // A program that runs has its list in its own memory, too, and writes that one
                if (IsRunning("LuminousRedux", "CTGPClassic"))
                    return true;

                var givenPath = fileSystem.Path.ChangeExtension(native, GivenExtension);
                var given = Read(givenPath);
                if (copiesAlways && given is null)
                {
                    fileSystem.Directory.CreateDirectory(fileSystem.Path.GetDirectoryName(givenPath)!);
                    fileSystem.File.WriteAllBytes(givenPath, []);
                }
                if (string.IsNullOrWhiteSpace(wii) || !fileSystem.Directory.Exists(wii))
                    return true;

                var known = (Read(knownPath) ?? []).Chunk(HashSize).ToList();
                // Another list, such as the one of a new Dolphin: nothing was erased there, it never had what the native version has
                var isAnother = given?.Length >= HashSize && !known.Any(one => one.AsSpan().SequenceEqual(given.AsSpan(^HashSize..)));
                byte[]? before =
                    given is null || given.Length < HashSize ? null
                    : isAnother ? []
                    : given[..^HashSize];
                var lists = Merge(Read(dolphin), Read(native), before);
                if (lists.Dolphin is { } forDolphin)
                {
                    // Dolphin may have the list open and write it back; and the native version keeps its Miis until they are in there
                    if (IsDolphinRunning())
                        return false;
                    if (!Write(dolphin, forDolphin))
                        return true;
                }
                if (lists.Native is not { } forNative)
                    return true;
                if (copiesAlways || isAnother || lists.Dolphin is not null)
                {
                    var hash = SHA256.HashData(forNative);
                    known.RemoveAll(one => one.SequenceEqual(hash));
                    known.Add(hash);
                    if (
                        !Write(native, forNative)
                        || !Write(givenPath, [.. forNative, .. hash])
                        || !Write(knownPath, [.. known.TakeLast(KnownLists).SelectMany(one => one)]) // last, or it would know a list that was never given
                    )
                        return true;
                }
                if (fileSystem.File.Exists(native))
                    _seen = LastChanges(native, dolphin, wii);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(ex, "The Miis of Dolphin and of the native version could not be brought together");
            }
            return true;
        }
    }

    private (DateTime, DateTime, string) LastChanges(string native, string dolphin, string folder) =>
        (fileSystem.File.GetLastWriteTimeUtc(native), fileSystem.File.GetLastWriteTimeUtc(dolphin), folder);

    /// <summary>For whoever is about to make or replace Dolphin's list: nothing was erased in the new one, so the native version keeps what it has.</summary>
    internal static OperationResult ListIsAnother(IFileSystem fileSystem, string listPath)
    {
        var knownPath = fileSystem.Path.ChangeExtension(listPath, KnownExtension);
        return fileSystem.File.Exists(knownPath) ? fileSystem.TryDeleteFile(knownPath) : Ok();
    }

    /// <summary>What the two lists have to become; null: that one stays as it is.</summary>
    internal readonly record struct Lists(byte[]? Dolphin, byte[]? Native);

    /// <summary>
    /// Everything that is new or different in the native version's list since it was <paramref name="given"/> goes into Dolphin's, whose list the native version then has.
    /// So a Mii that was erased in Dolphin is gone in both, and one that was changed in both is as in Dolphin. No Mii gets lost: while one doesn't fit into Dolphin's list, or
    /// can't be read, the native version keeps its own.
    /// </summary>
    /// <remarks>
    /// A Mii's number doesn't always tell which one it is: there are lists in which two different Miis have the same. So the same Mii is first of all one that is the same byte for byte, and
    /// each Mii of a list stands for one of the other list only.
    /// </remarks>
    /// <param name="given"><see langword="null"/>: not known (launchers up to 1.12 didn't write it down); no list: nothing.</param>
    internal static Lists Merge(byte[]? dolphin, byte[]? native, byte[]? given)
    {
        if (dolphin is not null && !IsWhole(dolphin))
            return default;
        if (native is null || !IsWhole(native))
            return new(null, dolphin);
        if (dolphin is null) // it never had a list, or lost it: it gets the native version's, if there is a Mii in it
            return Enumerable.Range(0, PlaceCount).Any(place => !IsFree(MiiAt(native, place))) ? new(native, native) : default;
        var before = given is not null && IsWhole(given) ? given : null;

        // What is the same in both. In the native version's list only what isn't as it was given is left over
        var merged = (byte[])dolphin.Clone();
        var isTaken = new bool[PlaceCount]; // the places of Dolphin's list that stand for one of the native version's Miis
        var wasTaken = new bool[PlaceCount]; // the same for the list that was given
        var left = new List<int>();
        for (var place = 0; place < PlaceCount; place++)
        {
            var mii = MiiAt(native, place);
            if (IsFree(mii))
                continue;
            Take(FindSame(merged, mii, isTaken), isTaken);
            if (!Take(FindSame(before, mii, wasTaken), wasTaken))
                left.Add(place);
        }

        var isChanged = false;
        var isLeftOut = false;
        foreach (var place in left)
        {
            var mii = MiiAt(native, place);
            // When nobody knows what was given, a Mii that Dolphin doesn't have is only certain to be new when the native version made it
            if (given is null && !IsMadeThere(mii) || FindSame(merged, mii, null) >= 0)
                continue;
            // What it was before it was changed: the one at this place, or another one with its number. None: it is new
            var old =
                before is not null && !wasTaken[place] && HasNumberOf(MiiAt(before, place), mii)
                    ? place
                    : FindNumber(before, mii, wasTaken);
            Take(old, wasTaken);
            var there = old < 0 ? -1 : FindSame(merged, MiiAt(before!, old), isTaken);
            if (there < 0)
            {
                if (Take(FindChanged(merged, before, mii, isTaken), isTaken))
                    continue; // it was changed in Dolphin, too
                there = FindFree(merged);
            }
            if (there < 0)
            {
                isLeftOut = true;
                continue;
            }
            mii.CopyTo(merged.AsSpan(FirstPlace + there * MiiSize));
            isTaken[there] = true;
            isChanged = true;
        }
        if (isChanged)
            BigEndianBinary.WriteUInt16BigEndian(merged, ChecksumOffset, Crc.ComputeCrc16Ccitt(merged, 0, ChecksumOffset));
        return new(isChanged ? merged : null, isLeftOut ? null : merged);
    }

    private static bool IsWhole(byte[] list) =>
        list.Length >= ChecksumOffset + 2
        && BigEndianBinary.BufferToUint16(list, ChecksumOffset) == Crc.ComputeCrc16Ccitt(list, 0, ChecksumOffset);

    private static ReadOnlySpan<byte> MiiAt(byte[] list, int place) => list.AsSpan(FirstPlace + place * MiiSize, MiiSize);

    private static bool IsFree(ReadOnlySpan<byte> mii) => mii.Slice(IdOffset, 8).IndexOfAnyExcept((byte)0) < 0;

    /// <summary>WiiCompiled makes itself a network address that begins with 00:09:BF, and the first byte of the maker's number is the sum of these.</summary>
    private static bool IsMadeThere(ReadOnlySpan<byte> mii) => mii[IdOffset] >> 5 == 0b100 && mii[IdOffset + 4] == 0xC8;

    private static bool HasNumberOf(ReadOnlySpan<byte> mii, ReadOnlySpan<byte> other) =>
        mii.Slice(IdOffset, 8).SequenceEqual(other.Slice(IdOffset, 8));

    private static bool Take(int place, bool[] taken) => place >= 0 && (taken[place] = true);

    /// <summary>The first place with the same Mii, byte for byte, that isn't taken.</summary>
    private static int FindSame(byte[]? list, ReadOnlySpan<byte> mii, bool[]? taken)
    {
        for (var place = 0; list is not null && place < PlaceCount; place++)
            if (taken?[place] != true && MiiAt(list, place).SequenceEqual(mii))
                return place;
        return -1;
    }

    /// <summary>The first place with a Mii of the same number that isn't taken.</summary>
    private static int FindNumber(byte[]? list, ReadOnlySpan<byte> mii, bool[] taken)
    {
        for (var place = 0; list is not null && place < PlaceCount; place++)
            if (!taken[place] && HasNumberOf(MiiAt(list, place), mii))
                return place;
        return -1;
    }

    /// <summary>The same for a Mii that isn't as it was <paramref name="before"/>.</summary>
    private static int FindChanged(byte[] list, byte[]? before, ReadOnlySpan<byte> mii, bool[] taken)
    {
        for (var place = 0; place < PlaceCount; place++)
            if (!taken[place] && HasNumberOf(MiiAt(list, place), mii) && FindSame(before, MiiAt(list, place), null) < 0)
                return place;
        return -1;
    }

    private static int FindFree(byte[] list)
    {
        for (var place = 0; place < PlaceCount; place++)
            if (IsFree(MiiAt(list, place)))
                return place;
        return -1;
    }

    private bool IsDolphinRunning()
    {
        var own = fileSystem.Path.GetFileNameWithoutExtension(dolphinPaths.ExecutablePath.Trim('"', '\''));
        return IsRunning("Dolphin", "dolphin-emu") || own.Length > 0 && IsRunning(own);
    }

    private bool IsRunning(params string[] names) => names.Any(name => processes.GetProcessIds(name).Count > 0);

    private byte[]? Read(string path) => fileSystem.File.Exists(path) ? fileSystem.File.ReadAllBytes(path) : null;

    /// <summary>The same content is left alone. The list as it was stays beside it as a .bak file.</summary>
    private bool Write(string path, byte[] list)
    {
        if (Read(path) is { } old && old.AsSpan().SequenceEqual(list))
            return true;
        var result = fileSystem.WriteAllBytesAtomic(path, list);
        if (result.IsFailure)
            logger.LogWarning(result.Error.Exception, "The Miis could not be written to {Path}: {Message}", path, result.Error.Message);
        return result.IsSuccess;
    }
}
