using System.IO.Abstractions;
using Microsoft.Extensions.Logging;
using WheelWizard.Shared.IO;
using WheelWizard.Shared.Platform;
using WheelWizard.TrackUpdates;

namespace WheelWizard.CustomDistributions;

/// <summary>A drive a pack can be copied to, as the app lists it.</summary>
public sealed record SdCardDrive(string RootPath, string Label, string Format, long FreeBytes, long TotalBytes)
{
    /// <summary>What the player calls it: "WII (E:)" on Windows, elsewhere the card's name.</summary>
    public string Name
    {
        get
        {
            var path = RootPath.TrimEnd('/', '\\');
            return Label.Length > 0 ? $"{Label} ({path})" : path[(path.LastIndexOf('/') + 1)..];
        }
    }

    /// <summary>The file system by the name players know. macOS says "msdos" and Linux "vfat" for FAT32.</summary>
    public string FormatName =>
        Format.ToLowerInvariant() switch
        {
            "msdos" or "vfat" => "FAT32",
            "exfat" => "exFAT",
            _ => Format,
        };

    public bool IsFat32 => FormatName.Equals("FAT32", StringComparison.OrdinalIgnoreCase);
}

/// <param name="Outdated">Files on the card that a track update has taken out of the pack: the ghost of a track that was replaced would drive on the new one.</param>
public sealed record SdCopyPlan(IReadOnlyList<SdCopyFile> Files, long BytesToCopy, int Unchanged, IReadOnlyList<string> Outdated);

/// <param name="Relative">'/'-separated, the same below the pack's root and the card's root.</param>
public sealed record SdCopyFile(string Relative, string Source, string Destination, long Size);

public sealed record SdCopyResult(int Copied, int Unchanged, long Bytes);

public interface ISdCardInstaller
{
    /// <summary>Removable drives that are ready (an SD card in a reader, a USB stick).</summary>
    IReadOnlyList<SdCardDrive> FindDrives();

    /// <summary>What would be copied: the files that are new or different on the card.</summary>
    OperationResult<SdCopyPlan> Plan(PackDefinition pack, string cardRoot, bool includeWads);

    Task<OperationResult<SdCopyResult>> CopyAsync(SdCopyPlan plan, DistributionOperation operation);
}

/// <summary>
/// Puts an installed pack on a Wii or Wii U SD card the way the pack's zip lays it out: the pack's folder, the
/// Riivolution XML, the Wii launcher (<c>apps/...</c> and its own folder) and, when asked, the channel WADs. The card's
/// own things are never touched: Riivolution saves and settings, My Stuff, the launcher's settings, and the update the
/// console downloaded itself (<c>&lt;mod folder&gt;/Update</c>, a folder of its own that the pack never has).
/// </summary>
public sealed class SdCardInstaller(
    IFileSystem fileSystem,
    ICustomDistributionPaths paths,
    ICustomDistributionSingletonService distributions,
    ITrackUpdateService tracks,
    IRuntimeEnvironment environment,
    ILogger<SdCardInstaller> logger
) : ISdCardInstaller
{
    // Where desktops show a card: Debian and Ubuntu, the others, and by hand
    private static readonly string[] LinuxCardPlaces = ["/media/", "/run/media/", "/mnt/"];

    public IReadOnlyList<SdCardDrive> FindDrives()
    {
        if (environment.IsLinux)
            return FindLinuxCards();

        var drives = new List<SdCardDrive>();
        foreach (var drive in fileSystem.DriveInfo.GetDrives())
        {
            try
            {
                if (!IsCard(drive) || !drive.IsReady)
                    continue;
                // Only Windows gives drives a label; elsewhere it repeats the path.
                var label = drive.VolumeLabel == drive.Name ? string.Empty : drive.VolumeLabel;
                drives.Add(new(drive.RootDirectory.FullName, label, drive.DriveFormat, drive.AvailableFreeSpace, drive.TotalSize));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                logger.LogDebug(exception, "Skipping drive {Drive}", drive.Name);
            }
        }

        return drives;
    }

    /// <summary>On macOS a card is a fixed drive like any other; what tells it apart is its place and its file system.</summary>
    private bool IsCard(IDriveInfo drive) =>
        environment.IsMacOS
            ? drive.Name.StartsWith("/Volumes/", StringComparison.Ordinal) && drive.DriveFormat is "msdos" or "exfat"
            : drive.DriveType == DriveType.Removable;

    /// <summary>
    /// From the system's own list. .NET goes by the file system alone: the computer's FAT32 start partition is a removable
    /// drive for it and an exFAT card a fixed one, and .NET 10.0.16 misses every drive with a space in its name.
    /// </summary>
    private List<SdCardDrive> FindLinuxCards()
    {
        const string mounts = "/proc/mounts";
        var cards = new List<SdCardDrive>();
        foreach (var mount in fileSystem.File.Exists(mounts) ? fileSystem.File.ReadLines(mounts) : [])
        {
            // The device, its place, its file system, and more
            if (mount.Split(' ') is not [_, var place, ("vfat" or "msdos" or "exfat") and var format, ..])
                continue;
            var path = DriveExtensions.UnescapeMountPoint(place);
            if (!LinuxCardPlaces.Any(folder => path.StartsWith(folder, StringComparison.Ordinal)))
                continue;
            try
            {
                var drive = fileSystem.DriveInfo.New(path);
                cards.Add(new(path, string.Empty, format, drive.AvailableFreeSpace, drive.TotalSize));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                logger.LogDebug(exception, "Skipping drive {Drive}", path);
            }
        }

        return cards;
    }

    public OperationResult<SdCopyPlan> Plan(PackDefinition pack, string cardRoot, bool includeWads)
    {
        var distribution = distributions.Get(pack);
        if (distribution.InstalledVersion is null)
            return Fail($"Install {pack.Title} first: the SD card gets the installed version.");
        if (!fileSystem.Directory.Exists(cardRoot))
            return Fail($"{cardRoot} can't be opened.");

        var root = paths.GetRootFolderPath(pack);
        var sources = new List<string>();
        var tops = new List<string> { pack.PackFolder };
        tops.AddRange(pack.ConsoleFolders);
        if (includeWads)
            tops.Add(pack.WadFolder);
        foreach (var top in tops)
        {
            var folder = fileSystem.Path.Combine(root, top.Replace('/', fileSystem.Path.DirectorySeparatorChar));
            if (fileSystem.Directory.Exists(folder))
                sources.AddRange(fileSystem.Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories));
        }

        var xml = paths.GetXmlFilePath(pack);
        if (fileSystem.File.Exists(xml))
            sources.Add(xml);

        var files = new List<SdCopyFile>();
        var unchanged = 0;
        long bytes = 0;
        foreach (var source in sources)
        {
            var relative = fileSystem.Path.GetRelativePath(root, source).Replace('\\', '/');
            if (distribution.IsUserData(relative) || IsConsoleOwned(pack, relative))
                continue;
            var destination = fileSystem.Path.Combine(cardRoot, relative.Replace('/', fileSystem.Path.DirectorySeparatorChar));
            var size = fileSystem.FileInfo.New(source).Length;
            if (IsSame(source, destination, size))
            {
                unchanged++;
                continue;
            }

            files.Add(new(relative, source, destination, size));
            bytes += size;
        }

        var outdated = tracks
            .GetGoneFiles(pack)
            .Select(relative => fileSystem.Path.Combine([cardRoot, pack.PackFolder, .. relative.Split('/')]))
            .Where(path => fileSystem.File.Exists(path))
            .ToList();
        return Ok(new SdCopyPlan(files, bytes, unchanged, outdated));
    }

    public async Task<OperationResult<SdCopyResult>> CopyAsync(SdCopyPlan plan, DistributionOperation operation)
    {
        try
        {
            long copied = 0;
            operation.Report(new(Message: $"Copying {plan.Files.Count} files", Percent: 0, CanCancel: true));
            for (var i = 0; i < plan.Files.Count; i++)
            {
                operation.CancellationToken.ThrowIfCancellationRequested();
                var file = plan.Files[i];
                fileSystem.Directory.CreateDirectory(fileSystem.Path.GetDirectoryName(file.Destination)!);
                var temporary = file.Destination + ".lcltmp";
                await using (var input = fileSystem.File.OpenRead(file.Source))
                await using (var output = fileSystem.File.Create(temporary))
                    await input.CopyToAsync(output, operation.CancellationToken);
                fileSystem.File.Move(temporary, file.Destination, overwrite: true);
                fileSystem.File.SetLastWriteTimeUtc(file.Destination, fileSystem.File.GetLastWriteTimeUtc(file.Source));
                DeleteMacCompanion(file.Destination);
                copied += file.Size;
                var percent = plan.BytesToCopy > 0 ? (int)(copied * 100 / plan.BytesToCopy) : (i + 1) * 100 / plan.Files.Count;
                operation.Report(new(Message: file.Relative, Percent: percent));
            }

            foreach (var path in plan.Outdated)
                fileSystem.File.Delete(path);
            return Ok(new SdCopyResult(plan.Files.Count, plan.Unchanged, copied));
        }
        catch (OperationCanceledException) when (operation.CancellationToken.IsCancellationRequested)
        {
            return Fail("Copying to the SD card was cancelled. The files copied so far are complete; copy again to finish.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogError(exception, "Copying to the SD card failed");
            return Fail($"Copying to the SD card failed: {exception.Message}");
        }
        finally
        {
            operation.Report(new(CanCancel: false));
        }
    }

    /// <summary>
    /// macOS may keep a file's attributes in a second file, "._name", on a FAT32 card. A Wii takes that for a file of
    /// its own, such as a Riivolution XML that can't be read.
    /// </summary>
    private void DeleteMacCompanion(string path)
    {
        if (!environment.IsMacOS)
            return;
        var companion = fileSystem.Path.Combine(fileSystem.Path.GetDirectoryName(path)!, "._" + fileSystem.Path.GetFileName(path));
        if (fileSystem.File.Exists(companion))
            fileSystem.File.Delete(companion);
    }

    /// <summary>The update a console downloaded in the game lives in the pack's mod folder on the card, never in the zip.</summary>
    private static bool IsConsoleOwned(PackDefinition pack, string relative) =>
        relative.StartsWith($"{pack.NandFolder}/", StringComparison.OrdinalIgnoreCase);

    /// <summary>Same size and (within FAT's 2 seconds) the same time: copied before. Same size, other time: compared byte for byte.</summary>
    private bool IsSame(string source, string destination, long size)
    {
        if (!fileSystem.File.Exists(destination))
            return false;
        var info = fileSystem.FileInfo.New(destination);
        if (info.Length != size)
            return false;
        var delta = (info.LastWriteTimeUtc - fileSystem.File.GetLastWriteTimeUtc(source)).Duration();
        if (delta <= TimeSpan.FromSeconds(2))
            return true;

        using var a = fileSystem.File.OpenRead(source);
        using var b = fileSystem.File.OpenRead(destination);
        var bufferA = new byte[81920];
        var bufferB = new byte[81920];
        while (true)
        {
            var readA = a.ReadAtLeast(bufferA, bufferA.Length, throwOnEndOfStream: false);
            var readB = b.ReadAtLeast(bufferB, bufferB.Length, throwOnEndOfStream: false);
            if (readA != readB || !bufferA.AsSpan(0, readA).SequenceEqual(bufferB.AsSpan(0, readB)))
                return false;
            if (readA == 0)
                return true;
        }
    }
}
