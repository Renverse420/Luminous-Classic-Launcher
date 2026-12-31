using System.IO.Abstractions;
using System.Security.Cryptography;
using System.Text;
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
    private const int PlacesSize = FirstPlace + PlaceCount * MiiSize;
    private const int IdOffset = 0x18; // eight bytes: when it was made, and by which console. None in a free place
    private const int ChecksumOffset = 0x1F1DE;

    /// <summary>
    /// What the native version's list was after each of the last exchanges. With that it is certain which of two versions of a Mii is the older one: the one that was in there before.
    /// The note stays beside that list, because deleting the native programs keeps their NAND. The packs look for this file as well: without it, as with launchers up to 1.12, their Mii Creator doesn't
    /// save anything there, because it would be gone at the next start. Until there was a list it is empty.
    /// </summary>
    private const string GivenExtension = ".given";
    private const int GivenExchanges = 32;

    /// <summary>
    /// The numbers of the exchanges in which Dolphin's list took part, beside that list. The newest one that is noted here, too, tells what that list had last: only then can a Mii have been erased
    /// there. The folder's path can't tell it: the folder may have been deleted and made anew, be from a backup, or have got the data of another Dolphin. And more than one computer can use it.
    /// </summary>
    private const string KnownExtension = ".known";
    private const int KnownExchanges = 1000;
    private const int NumberSize = SHA256.HashSizeInBytes;

    private readonly Lock _gate = new();
    private (DateTime Native, DateTime Dolphin, string Folder) _seen; // the last changes of the lists, and Dolphin's folder, when nothing in the one was missing in the other

    private string NativeListPath => fileSystem.Path.GetMiiDbFilePath(NativeBuildService.NandIn(applicationData.DirectoryPath));

    public void Exchange() => Run(isStart: true);

    public bool BringBack() => Run(isStart: false);

    private bool Run(bool isStart)
    {
        lock (_gate)
        {
            try
            {
                return RunOnce(isStart);
            }
            catch (Exception ex) // whatever it is: it must not keep a game from starting
            {
                logger.LogWarning(ex, "The Miis of Dolphin and of the native version could not be brought together");
                return true;
            }
        }
    }

    private bool RunOnce(bool isStart)
    {
        var native = NativeListPath;
        var wii = dolphinPaths.WiiFolderPath;
        var hasFolder = !string.IsNullOrWhiteSpace(wii) && fileSystem.Directory.Exists(wii);
        var dolphin = hasFolder ? fileSystem.Path.GetMiiDbFilePath(wii) : "";
        var knownPath = fileSystem.Path.ChangeExtension(dolphin, KnownExtension);
        var hasNative = isStart || fileSystem.File.Exists(native) || fileSystem.File.Exists(native + AtomicFileExtensions.BackupExtension);
        // One that is older than the last exchange is a leftover
        var isNameless =
            hasFolder && IsNameless(dolphin, list => IsWhole(list) && IsNewer(dolphin + AtomicFileExtensions.TempExtension, knownPath));
        // A game that is already open in Dolphin found none and makes another one, so then it is written down first that this one counts as another, too
        if (isNameless && (!IsDolphinRunning() || !hasNative && ListIsAnother(fileSystem, dolphin).IsSuccess))
            isNameless = TryCatch(() => GiveName(dolphin)).IsFailure;
        if (!isStart && (!hasFolder || (fileSystem.File.Exists(knownPath) ? LastChanges(native, dolphin, wii) == _seen : !hasNative)))
            return true;

        var inDolphin = Read(dolphin);
        var isGone = hasFolder && (inDolphin is null || !IsWhole(inDolphin));
        // While there is no whole list, the next one there is another one: a game, the setup or My Miis makes it
        if (isGone)
            ListIsAnother(fileSystem, dolphin);
        else if (hasFolder && IsNameless(knownPath, numbers => numbers.Length % NumberSize == 0))
            GiveName(knownPath);
        var known = (Read(knownPath) ?? []).Chunk(NumberSize).Where(number => number.Length == NumberSize).ToList();
        bool IsKnown(byte[] number) => number.SequenceEqual(AnyList) || known.Exists(one => one.SequenceEqual(number));

        var givenPath = fileSystem.Path.ChangeExtension(native, GivenExtension);
        if (IsNameless(givenPath, IsNote))
            GiveName(givenPath);
        var given = Read(givenPath) ?? [];
        var (begun, exchanges) = ReadGiven(given);
        if (IsNameless(native, list => IsWhole(list) && HaveSameMiis(begun?.After ?? exchanges.FirstOrDefault()?.Miis, list)))
            GiveName(native);
        var inNative = Read(native) is { } whole && IsWhole(whole) ? whole : null;
        if (!isStart && inNative is null)
        {
            _seen = LastChanges(native, dolphin, wii);
            return true;
        }
        if (given.Length == 0 && inNative is not null)
            exchanges = [CopyOfOlderLauncher(inNative)];
        var path = SHA256.HashData(Encoding.UTF8.GetBytes(dolphin));
        if (isGone) // nor may the note tell that the next one is the same: by what an older launcher gave, or when the file beside the list can't be deleted
        {
            exchanges = exchanges.ConvertAll(one => IsKnown(one.Number) ? one with { Number = NoList } : one);
            if (begun is not null && IsKnown(begun.Number))
                begun = begun with { Path = NoList }; // so its number is another one, too
        }
        if ((isGone || given.Length == 0) && !Write(givenPath, given.Length == 0 && exchanges.Count == 0 ? [] : GivenOf(begun, exchanges)))
            return true;
        if (isNameless) // that it counts as another one is written down now. Without a name, My Miis would put an empty one there
            TryCatch(() => GiveName(dolphin));
        // A program that runs has its list in its own memory, too, and writes that one
        if (!hasFolder || isGone && (inDolphin is not null || isNameless) || IsRunning("LuminousRedux", "CTGPClassic"))
            return !isNameless || !IsDolphinRunning();

        var isBegunHere = begun is not null && begun.Path.SequenceEqual(path);
        if (begun is not null)
        {
            var reached = WasGiven(native) ? begun.After : begun.Before;
            exchanges.Insert(0, new(begun.Number, reached));
            if (!HaveSameMiis(reached, begun.Before)) // it has other places since then
                begun = begun with { Replaced = new byte[PlacesSize] };
        }
        var last = exchanges.FindIndex(one => IsKnown(one.Number));
        var replaced =
            inDolphin is null || inNative is null
                ? new byte[PlacesSize]
                : FindReplaced(inDolphin, inNative, exchanges, last, isBegunHere ? 0 : last, begun);
        var lists = Merge(inDolphin, inNative, replaced);
        if (lists.Common is not { } common)
            return true;
        // Dolphin may have the list open and write it back; and the native version keeps its Miis until they are in there
        if (lists.Dolphin is not null && IsDolphinRunning())
            return false;

        var isNews = lists.Native is not null && !HaveSameMiis(inNative, lists.Native);
        var isNoted = begun is null && last >= 0 && !exchanges[last].Number.SequenceEqual(AnyList);
        if (
            !isNoted
            || lists.Dolphin is not null
            || isNews && isStart
            || !isNews && exchanges[..(last + 1)].Exists(one => !HaveSameMiis(one.Miis, common))
        )
        {
            // First of all it is written down what is to be done, so nothing depends on how far this comes
            var after = lists.Dolphin ?? inDolphin!;
            var plan = new Begun([], path, lists.Native is null ? common : inNative ?? after, replaced, after);
            var isAgain = isBegunHere && HaveSameMiis(begun!.Before, plan.Before) && HaveSameMiis(begun.After, plan.After);
            var older = isAgain ? exchanges[1..] : exchanges;
            var note = GivenOf(plan, older);
            var number = note[..NumberSize];
            if (!HaveSameMiis(plan.Before, plan.After))
            {
                // The backup tells how far the last one came
                if (
                    begun is not null
                    && !isAgain
                    && !HaveSameMiis(begun.Before, begun.After)
                    && !Write(givenPath, GivenOf(begun with { Before = exchanges[0].Miis, After = exchanges[0].Miis }, exchanges))
                )
                    return true;
                fileSystem.File.Delete(native + AtomicFileExtensions.BackupExtension);
            }
            if ((lists.Dolphin is not null || isNews) && !Write(givenPath, note))
                return true;
            if (lists.Dolphin is { } forDolphin && !Write(dolphin, forDolphin))
                return true;
            var isTold = IsKnown(number) || Write(knownPath, [.. known.Append(number).TakeLast(KnownExchanges).SelectMany(one => one)]);
            if (lists.Native is { } forNative && !Write(native, forNative) || !isTold)
                return true;
            if (!Write(givenPath, GivenOf(null, [new(number, common), .. older.Where(one => !one.Number.SequenceEqual(AnyList))])))
                return true;
        }
        else if (isStart && lists.Native is { } same && !Write(native, same)) // the Miis are, but there is more in the list
            return true;
        if (lists.Native is not null && fileSystem.File.Exists(native))
            _seen = LastChanges(native, dolphin, wii);
        return true;
    }

    private bool IsNewer(string path, string other) =>
        fileSystem.File.GetLastWriteTimeUtc(path) >= fileSystem.File.GetLastWriteTimeUtc(other);

    private (DateTime, DateTime, string) LastChanges(string native, string dolphin, string folder) =>
        (fileSystem.File.GetLastWriteTimeUtc(native), fileSystem.File.GetLastWriteTimeUtc(dolphin), folder);

    /// <summary>For whoever is about to make or replace Dolphin's list: nothing was erased in the new one, so the native version keeps what it has.</summary>
    internal static OperationResult ListIsAnother(IFileSystem fileSystem, string listPath)
    {
        var knownPath = fileSystem.Path.ChangeExtension(listPath, KnownExtension);
        foreach (var path in (string[])[knownPath + AtomicFileExtensions.TempExtension, knownPath])
            if (fileSystem.File.Exists(path) && fileSystem.TryDeleteFile(path) is { IsFailure: true } failure)
                return failure;
        return Ok();
    }

    /// <summary>An exchange: its number, and what the native version's list was afterwards.</summary>
    private sealed record Exchanged(byte[] Number, byte[] Miis);

    /// <summary>
    /// The last one while it isn't known how far it came: for which list of Dolphin it was, what the native version's list was before and is to be afterwards, and in between which Mii of Dolphin's
    /// list each one takes the place of. So nothing is decided in another way the next time.
    /// </summary>
    private sealed record Begun(byte[] Number, byte[] Path, byte[] Before, byte[] Replaced, byte[] After);

    /// <summary>The number of what an older launcher gave. It counts for every list of Dolphin: there was nothing to tell them apart.</summary>
    private static readonly byte[] AnyList = new byte[NumberSize];

    /// <summary>The number, or the path, of an exchange with a list that isn't there any more.</summary>
    private static readonly byte[] NoList = [.. Enumerable.Repeat(byte.MaxValue, NumberSize)];

    /// <summary>A hash of the rest, whether the last exchange was only begun, and the exchanges, the last one first. The number of the one that was begun is that hash.</summary>
    private static byte[] GivenOf(Begun? begun, IEnumerable<Exchanged> exchanges)
    {
        var all = begun is null
            ? exchanges
            : [new(begun.Path, begun.Before), new(NoList, begun.Replaced), new(NoList, begun.After), .. exchanges];
        byte[] content =
        [
            begun is null ? (byte)0 : (byte)1,
            .. all.Take(GivenExchanges).SelectMany(one => (byte[])[.. one.Number, .. one.Miis.AsSpan(0, PlacesSize)]),
        ];
        return [.. SHA256.HashData(content), .. content];
    }

    /// <summary>They only copied Dolphin's list and didn't write that down. So it was everything that the native version didn't make itself.</summary>
    private static Exchanged CopyOfOlderLauncher(byte[] inNative)
    {
        var miis = inNative[..PlacesSize];
        for (var place = 0; place < PlaceCount; place++)
            if (IsMadeThere(MiiAt(miis, place)))
                miis.AsSpan(FirstPlace + place * MiiSize, MiiSize).Clear();
        return new(AnyList, miis);
    }

    private static (Begun? Begun, List<Exchanged> Exchanges) ReadGiven(byte[] given)
    {
        if (!IsNote(given)) // none yet, or damaged: then nobody can have erased anything
            return (null, []);
        var all = given[(NumberSize + 1)..]
            .Chunk(NumberSize + PlacesSize)
            .Select(one => new Exchanged(one[..NumberSize], one[NumberSize..]))
            .ToList();
        return given[NumberSize] == 0
            ? (null, all)
            : (new(given[..NumberSize], all[0].Number, all[0].Miis, all[1].Miis, all[2].Miis), all[3..]);
    }

    private static bool IsNote(byte[] given) =>
        given.Length > NumberSize && SHA256.HashData(given.AsSpan(NumberSize)).AsSpan().SequenceEqual(given.AsSpan(0, NumberSize));

    /// <summary>
    /// Whether an exchange that was begun came as far as the native version's list. Then there is a backup of it, and the new list isn't beside it any more: it has taken its place.
    /// </summary>
    private bool WasGiven(string native) =>
        fileSystem.File.Exists(native + AtomicFileExtensions.BackupExtension)
        && !fileSystem.File.Exists(native + AtomicFileExtensions.TempExtension);

    /// <summary>Windows swaps two files in two steps, and in between none of them has the name. When the launcher was stopped just then, the new one is still beside it.</summary>
    private bool IsNameless(string path, Func<byte[], bool> isRight) =>
        !fileSystem.File.Exists(path)
        && fileSystem.File.Exists(path + AtomicFileExtensions.BackupExtension)
        && Read(path + AtomicFileExtensions.TempExtension) is { } next
        && isRight(next);

    private void GiveName(string path) => fileSystem.File.Move(path + AtomicFileExtensions.TempExtension, path);

    /// <summary>
    /// For each Mii of the native version's list that isn't in Dolphin's like that: the older version there of which it was made. It is the Mii itself when Dolphin's list had it, so that it was changed
    /// or erased there; and none when it is new for that list, or when nobody can know which one is the older.
    /// </summary>
    /// <param name="exchanges">All that are known, the last one first.</param>
    /// <param name="known">Which of them surely was the last one with this list; -1: none.</param>
    /// <param name="own">The same, or the one that was begun with the list in this folder.</param>
    /// <param name="begun">The first one of them, when it was only begun.</param>
    private static byte[] FindReplaced(byte[] inDolphin, byte[] inNative, List<Exchanged> exchanges, int known, int own, Begun? begun)
    {
        var replaced = new byte[PlacesSize];
        if (exchanges.Count == 0)
            return replaced;
        var since = known < 0 ? exchanges : exchanges[..(known + 1)];
        for (var place = 0; place < PlaceCount; place++)
        {
            var mii = MiiAt(inNative, place);
            if (IsFree(mii) || FindSame(inDolphin, mii, null) >= 0)
                continue;
            var number = mii.Slice(IdOffset, 8).ToArray();
            bool IsOnly(byte[]? list) => list is null || CountNumber(list, number) < 2; // otherwise the number doesn't tell which one it is
            var there =
                IsOnly(inNative) && IsOnly(inDolphin) && IsOnly(begun?.After) && since.TrueForAll(one => IsOnly(one.Miis))
                    ? FindNumber(inDolphin, number)
                    : -1;
            var last = MiiAt(exchanges[0].Miis, place);
            var earlier = begun is null ? [] : MiiAt(begun.Replaced, place);
            ReadOnlySpan<byte> older = [];
            if (HasNumber(last, number) && FindSame(inDolphin, last, null) >= 0)
                older = last; // changed in the native version since the last exchange
            else if (begun is not null && HasNumber(earlier, number) && FindSame(inDolphin, earlier, null) >= 0)
                older = earlier; // or since the one before, and the last one didn't come as far as Dolphin's list
            else if (there >= 0 && since.Exists(one => FindSame(one.Miis, MiiAt(inDolphin, there), null) >= 0))
                older = MiiAt(inDolphin, there); // the native version had it once
            else if (known >= 0 && FindSame(exchanges[known].Miis, mii, null) >= 0 && (last.SequenceEqual(mii) || !HasNumber(last, number)))
                older = mii; // changed or erased in Dolphin
            else if (
                there >= 0
                && own >= 0
                && FindNumber(exchanges[own].Miis, number) is var both and >= 0
                && FindSame(exchanges[0].Miis, MiiAt(exchanges[own].Miis, both), null) >= 0
            )
                older = mii; // changed in both
            older.CopyTo(replaced.AsSpan(FirstPlace + place * MiiSize));
        }
        return replaced;
    }

    /// <summary>What the two lists have to become; null: that one stays as it is. And what both have in common then; null: nothing can be exchanged.</summary>
    internal readonly record struct Lists(byte[]? Dolphin, byte[]? Native, byte[]? Common);

    /// <summary>
    /// Everything that is new or was changed in the native version's list goes into Dolphin's, whose list the native version then has. So a Mii that was erased in Dolphin is gone in both, and
    /// one that was changed in both is as in Dolphin. No Mii gets lost: while one doesn't fit into Dolphin's list, or can't be read, the native version keeps its own.
    /// </summary>
    /// <remarks>
    /// A Mii's number doesn't always tell which one it is: there are lists in which two different Miis have the same. So the same Mii is first of all one that is the same byte for byte, and
    /// between two with the same number nothing is guessed: at worst an old version stays beside the new one.
    /// </remarks>
    /// <param name="replaced">See <see cref="FindReplaced"/>.</param>
    internal static Lists Merge(byte[]? dolphin, byte[]? native, byte[] replaced)
    {
        if (dolphin is not null && !IsWhole(dolphin))
            return default;
        if (native is null || !IsWhole(native))
            return new(null, dolphin, dolphin);
        if (dolphin is null) // it never had a list, or lost it: it gets the native version's, if there is a Mii in it
            return Enumerable.Range(0, PlaceCount).Any(place => !IsFree(MiiAt(native, place))) ? new(native, native, native) : default;

        var merged = dolphin[..];
        var isTaken = new bool[PlaceCount]; // the places of Dolphin's list with a Mii that the native version's has, too
        for (var place = 0; place < PlaceCount; place++)
            if (!IsFree(MiiAt(native, place)) && FindSame(dolphin, MiiAt(native, place), isTaken) is var same and >= 0)
                isTaken[same] = true;

        var isChanged = false;
        byte[]? kept = null; // the native version's list without those for which there is no place in Dolphin's
        for (var place = 0; place < PlaceCount; place++)
        {
            var mii = MiiAt(native, place);
            var older = MiiAt(replaced, place);
            if (IsFree(mii) || FindSame(merged, mii, null) >= 0 || older.SequenceEqual(mii))
                continue;
            var there = IsFree(older) ? -1 : FindSame(merged, older, isTaken);
            if (there < 0)
                there = FindFree(merged);
            if (there < 0)
            {
                kept ??= native[..];
                kept.AsSpan(FirstPlace + place * MiiSize, MiiSize).Clear();
                continue;
            }
            mii.CopyTo(merged.AsSpan(FirstPlace + there * MiiSize));
            isTaken[there] = true;
            isChanged = true;
        }
        if (isChanged)
            BigEndianBinary.WriteUInt16BigEndian(merged, ChecksumOffset, Crc.ComputeCrc16Ccitt(merged, 0, ChecksumOffset));
        return new(isChanged ? merged : null, kept is null ? merged : null, kept ?? merged);
    }

    private static bool IsWhole(byte[] list) =>
        list.Length >= ChecksumOffset + 2
        && BigEndianBinary.BufferToUint16(list, ChecksumOffset) == Crc.ComputeCrc16Ccitt(list, 0, ChecksumOffset);

    private static bool HaveSameMiis(byte[]? list, byte[] other) =>
        list is not null
        && list.AsSpan(FirstPlace, PlacesSize - FirstPlace).SequenceEqual(other.AsSpan(FirstPlace, PlacesSize - FirstPlace));

    private static ReadOnlySpan<byte> MiiAt(byte[] list, int place) => list.AsSpan(FirstPlace + place * MiiSize, MiiSize);

    private static bool IsFree(ReadOnlySpan<byte> mii) => mii.Slice(IdOffset, 8).IndexOfAnyExcept((byte)0) < 0;

    /// <summary>WiiCompiled makes itself a network address that begins with 00:09:BF, and the first byte of the maker's number is the sum of these.</summary>
    private static bool IsMadeThere(ReadOnlySpan<byte> mii) => mii[IdOffset] >> 5 == 0b100 && mii[IdOffset + 4] == 0xC8;

    private static bool HasNumber(ReadOnlySpan<byte> mii, ReadOnlySpan<byte> number) => mii.Slice(IdOffset, 8).SequenceEqual(number);

    /// <summary>The first place with the same Mii, byte for byte, that isn't taken.</summary>
    private static int FindSame(byte[]? list, ReadOnlySpan<byte> mii, bool[]? taken)
    {
        for (var place = 0; list is not null && place < PlaceCount; place++)
            if (taken?[place] != true && MiiAt(list, place).SequenceEqual(mii))
                return place;
        return -1;
    }

    private static int FindNumber(byte[] list, ReadOnlySpan<byte> number)
    {
        for (var place = 0; place < PlaceCount; place++)
            if (HasNumber(MiiAt(list, place), number))
                return place;
        return -1;
    }

    private static int CountNumber(byte[] list, ReadOnlySpan<byte> number)
    {
        var count = 0;
        for (var place = 0; place < PlaceCount; place++)
            if (HasNumber(MiiAt(list, place), number))
                count++;
        return count;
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
