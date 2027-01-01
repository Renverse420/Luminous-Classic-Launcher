using System.IO.Abstractions;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Semver;
using WheelWizard.Models.Enums;
using WheelWizard.Settings;
using WheelWizard.Shared.Downloads;
using WheelWizard.Shared.IO;
using WheelWizard.TrackUpdates;

namespace WheelWizard.CustomDistributions;

/// <summary>
/// Installs, updates and removes one pack in its own root folder from the zips on the releases repository.
/// What the user made stays: the saves under <c>Riivolution/save</c>, Riivolution's <c>config</c>, the pack's
/// <c>My Stuff</c> folder and the Wii launcher's own settings are never in a manifest, so no install deletes them.
/// </summary>
public sealed class PackDistribution(
    PackDefinition pack,
    IFileSystem fileSystem,
    ILogger<PackDistribution> logger,
    ISettingsManager settings,
    IDownloadService downloads,
    ICustomDistributionPaths paths,
    IPackReleaseService releases,
    ITrackUpdateService tracks
) : IDistribution
{
    public PackDefinition Pack => pack;
    public string Title => pack.Title;
    public string FolderName => paths.GetPackFolderName(pack);
    public string XMLFileName => fileSystem.Path.GetFileNameWithoutExtension(pack.XmlFileName);
    public string XMLFolderName => "Riivolution";

    private string Root => paths.GetRootFolderPath(pack);

    public PackVersion? InstalledVersion => fileSystem.File.Exists(paths.GetXmlFilePath(pack)) ? paths.ReadVersion(pack) : null;

    /// <summary>"Beta 159", "Beta 159, Track Update 4" with tracks that came after it, or "v5.0.0.1". Nothing when the pack isn't installed.</summary>
    public string? InstalledName => InstalledVersion is { } version ? pack.NameOf(version, tracks.GetInstalledNumber(pack)) : null;

    /// <summary>The same where "Track Update 4" has no room.</summary>
    public string? InstalledShortName =>
        InstalledVersion is { } version ? pack.ShortNameOf(version, tracks.GetInstalledNumber(pack)) : null;

    public SemVersion? GetCurrentVersion() => InstalledVersion is { } version ? new SemVersion(version.Number, 0, 0) : null;

    public async Task<OperationResult<WheelWizardStatus>> GetCurrentStatusAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (settings.CheckExtensionConfiguration() == ExtensionConfigurationInfo.MissingDolphin)
            return Ok(WheelWizardStatus.NoDolphinExtension);
        if (!settings.PathsSetupCorrectly())
            return Ok(WheelWizardStatus.ConfigNotFinished);

        var installed = InstalledVersion;
        if (installed is null)
            return Ok(WheelWizardStatus.NotInstalled);

        var list = await releases.GetReleasesAsync(pack, cancellationToken: cancellationToken);
        if (list.IsFailure)
            return Ok(WheelWizardStatus.NoServerButInstalled);
        return Ok(PackReleaseService.Plan(installed.Number, list.Value) is null ? WheelWizardStatus.Ready : WheelWizardStatus.OutOfDate);
    }

    /// <summary>The newest beta on the releases repository, or <see langword="null"/> when it can't be read or has none.</summary>
    public async Task<PackRelease?> GetNewestReleaseAsync(CancellationToken cancellationToken = default)
    {
        var list = await releases.GetReleasesAsync(pack, cancellationToken: cancellationToken);
        return list.IsSuccess ? list.Value.Where(release => release.Full is not null).MaxBy(release => release.Number) : null;
    }

    public Task<OperationResult> InstallAsync(DistributionOperation operation) => RunAsync(operation, forceFull: true);

    public Task<OperationResult> UpdateAsync(DistributionOperation operation) => RunAsync(operation, forceFull: false);

    public async Task<OperationResult> ReinstallAsync(DistributionOperation operation)
    {
        var removed = await RemoveAsync(operation);
        return removed.IsFailure ? removed : await InstallAsync(operation);
    }

    public Task<OperationResult> RemoveAsync(DistributionOperation operation)
    {
        try
        {
            operation.Report(new(Message: $"Removing {pack.Title}"));
            if (!tracks.TakeBackHalfInstalled(pack))
                return Task.FromResult<OperationResult>(Fail($"{pack.Title}'s files are in use. Close the game and try again."));
            foreach (var entry in LoadManifest())
                DeleteFromRoot(entry);
            // Files a manifest never listed (an install from before one was kept): the pack's own folders, minus what is the user's.
            foreach (var top in pack.OwnedTopLevelEntries)
                DeleteOwnedFolder(top);
            var xml = paths.GetXmlFilePath(pack);
            if (fileSystem.File.Exists(xml))
                fileSystem.File.Delete(xml);
            if (fileSystem.File.Exists(paths.GetManifestFilePath(pack)))
                fileSystem.File.Delete(paths.GetManifestFilePath(pack));
            return Task.FromResult(Ok());
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Removing {Pack} failed", pack.Title);
            return Task.FromResult<OperationResult>(Fail($"Could not remove {pack.Title}: {exception.Message}"));
        }
    }

    private async Task<OperationResult> RunAsync(DistributionOperation operation, bool forceFull)
    {
        try
        {
            operation.Report(new(Message: "Looking for the newest version"));
            // before the new beta's files come: later it would bring old ones back over them
            if (!tracks.TakeBackHalfInstalled(pack))
                return Fail($"{pack.Title}'s files are in use. Close the game and try again.");
            var list = await releases.GetReleasesAsync(pack, refresh: true, operation.CancellationToken);
            if (list.IsFailure)
                return list.Error;

            var installed = forceFull ? null : InstalledVersion?.Number;
            var plan = PackReleaseService.Plan(installed, list.Value);
            if (plan is null)
            {
                if (list.Value.All(release => release.Full is null))
                    return Fail($"There is no release of {pack.Title} to download yet.");
                await BringTracksAsync(operation);
                return Ok(); // already the newest
            }

            var downloadFolder = paths.GetDownloadFolderPath(pack);
            fileSystem.Directory.CreateDirectory(downloadFolder);
            if (fileSystem.LacksSpace(downloadFolder, plan.TotalBytes * 2))
                return DriveExtensions.DiskFull();

            string NameOf(int number) =>
                list.Value.FirstOrDefault(release => release.Number == number) is { } release
                    ? pack.NameOf(release)
                    : $"{pack.BetaWord} {number}";
            if (plan.Full is { } full)
            {
                var result = await ApplyAsync(full, NameOf(plan.To), replaceAll: true, operation);
                if (result.IsFailure)
                    return result;
            }
            else
            {
                foreach (var patch in plan.Patches)
                {
                    var result = await ApplyAsync(patch.Asset, NameOf(patch.To), replaceAll: false, operation);
                    if (result.IsFailure)
                        return result;
                }
            }

            var now = InstalledVersion;
            if (now?.Number != plan.To)
                return Fail($"{pack.Title} should be {NameOf(plan.To)} now, but its Version.txt says {now?.Name ?? "nothing"}.");
            await BringTracksAsync(operation);
            return Ok();
        }
        catch (OperationCanceledException) when (operation.CancellationToken.IsCancellationRequested)
        {
            return Fail("The download was cancelled.");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Installing {Pack} failed", pack.Title);
            return Fail($"Could not install {pack.Title}: {exception.Message}");
        }
    }

    /// <summary>
    /// The tracks that were published after the beta's zip was made. All of the track update's files are looked at, whatever the folder
    /// says it has: a patch zip can't take files away. The pack is installed without it, too; Play tries again.
    /// </summary>
    private async Task BringTracksAsync(DistributionOperation operation)
    {
        if (await tracks.FindAsync(pack, evenIfInstalled: true, operation.CancellationToken) is not { } update)
            return;
        var result = await tracks.InstallAsync(pack, update, operation);
        if (result.IsFailure)
            logger.LogWarning("{Pack} is installed without {Update}: {Problem}", pack.Title, update.Name, result.Error.Message);
    }

    /// <summary>Downloads one zip (or takes a whole earlier download), checks it, unpacks it and moves it into the root.</summary>
    private async Task<OperationResult> ApplyAsync(PackReleaseAsset asset, string label, bool replaceAll, DistributionOperation operation)
    {
        var downloadFolder = paths.GetDownloadFolderPath(pack);
        var zipPath = fileSystem.Path.Combine(downloadFolder, SafeFileName(asset.Name));
        if (!IsWholeDownload(zipPath, asset))
        {
            operation.Report(new(Message: $"Downloading {pack.Title} {label}", Percent: 0));
            var download = await downloads.DownloadDistributionAsync(asset.Url, zipPath, operation, useExactPath: true);
            if (download.IsFailure)
                return download.Error;
        }

        operation.Report(new(Message: $"Checking {label}"));
        var check = await Task.Run(() => CheckDownload(zipPath, asset), operation.CancellationToken);
        if (check.IsFailure)
        {
            TryDelete(zipPath);
            return check;
        }

        var extractFolder = fileSystem.Path.Combine(downloadFolder, "Extracted");
        var extracted = await Task.Run(() => Extract(zipPath, extractFolder, operation), operation.CancellationToken);
        if (extracted.IsFailure)
            return extracted;

        operation.Report(new(Message: $"Installing {label}", TotalBytes: 0));
        var moved = await Task.Run(() => MoveIntoRoot(extractFolder, extracted.Value, replaceAll), operation.CancellationToken);
        DeleteFolder(extractFolder);
        if (moved.IsFailure)
            return moved;

        TryDelete(zipPath);
        return Ok();
    }

    private bool IsWholeDownload(string zipPath, PackReleaseAsset asset) =>
        fileSystem.File.Exists(zipPath) && asset.Size > 0 && fileSystem.FileInfo.New(zipPath).Length == asset.Size;

    private OperationResult CheckDownload(string zipPath, PackReleaseAsset asset)
    {
        if (asset.Size > 0 && fileSystem.FileInfo.New(zipPath).Length != asset.Size)
            return Fail($"{asset.Name} did not download completely. Please try again.");
        if (asset.Sha256 is { } expected)
        {
            using var stream = fileSystem.File.OpenRead(zipPath);
            var actual = Convert.ToHexStringLower(SHA256.HashData(stream));
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                return Fail($"{asset.Name} is damaged (its checksum doesn't match). Please try again.");
        }

        return Ok();
    }

    /// <summary>Unpacks the zip into an empty folder; returns the files' paths relative to it, '/'-separated.</summary>
    private OperationResult<List<string>> Extract(string zipPath, string destination, DistributionOperation operation)
    {
        DeleteFolder(destination);
        fileSystem.Directory.CreateDirectory(destination);
        using var stream = fileSystem.File.OpenRead(zipPath);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        var entries = archive.Entries.Where(entry => !entry.FullName.EndsWith('/') && !entry.FullName.EndsWith('\\')).ToList();
        var files = new List<string>(entries.Count);
        operation.Report(new(Message: t("state.extracting"), Goal: $"Extracting {entries.Count} files", Percent: 0));
        for (var i = 0; i < entries.Count; i++)
        {
            operation.CancellationToken.ThrowIfCancellationRequested();
            var entry = entries[i];
            if (!TryGetWithin(destination, entry.FullName, out var target, out var relative))
                return Fail($"The zip holds a path outside its folder: '{entry.FullName}'.");
            if (IsUserData(relative))
                continue; // a zip never brings saves or the launcher's settings over the user's
            fileSystem.Directory.CreateDirectory(fileSystem.Path.GetDirectoryName(target)!);
            using (var input = entry.Open())
            using (var output = fileSystem.File.Create(target))
                input.CopyTo(output);
            files.Add(relative);
            operation.Report(new(Percent: (int)((i + 1) * 100L / entries.Count)));
        }

        return Ok(files);
    }

    /// <summary>
    /// Moves the unpacked files into the root. A full install first takes away the files of the last install that the new
    /// beta no longer has; an update only adds and replaces (patch zips can't remove files, as on a console).
    /// </summary>
    private OperationResult<int> MoveIntoRoot(string extractFolder, List<string> files, bool replaceAll)
    {
        fileSystem.Directory.CreateDirectory(Root);
        var manifest = LoadManifest();
        if (files.Any(file => file.StartsWith($"{pack.PackFolder}/", StringComparison.OrdinalIgnoreCase)))
            manifest = RenameBetaFolder(manifest);
        if (replaceAll)
        {
            var incoming = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
            foreach (var old in manifest.Where(old => !incoming.Contains(old)))
                DeleteFromRoot(old);
            manifest.Clear();
        }

        var known = new HashSet<string>(manifest, StringComparer.OrdinalIgnoreCase);
        foreach (var relative in files)
        {
            if (!TryGetWithin(Root, relative, out var target, out _))
                return Fail($"'{relative}' would land outside the pack's folder.");
            var source = fileSystem.Path.Combine(extractFolder, relative.Replace('/', fileSystem.Path.DirectorySeparatorChar));
            fileSystem.Directory.CreateDirectory(fileSystem.Path.GetDirectoryName(target)!);
            fileSystem.File.Move(source, target, overwrite: true);
            if (known.Add(relative))
                manifest.Add(relative);
        }

        SaveManifest(manifest);
        return Ok(files.Count);
    }

    /// <summary>
    /// The first version of a pack that is out of beta is in another folder: the installed beta's gets that name, with the player's mods in it.
    /// Returns the manifest with the files' new places.
    /// </summary>
    private List<string> RenameBetaFolder(List<string> manifest)
    {
        if (pack.BetaPackFolder is not { } betas || paths.GetPackFolderName(pack) != betas)
            return manifest;
        string from = fileSystem.Path.Combine(Root, betas),
            to = fileSystem.Path.Combine(Root, pack.PackFolder);
        if (fileSystem.Directory.Exists(to))
        {
            // Not by this launcher, and without a pack in it: what is there stays
            foreach (var file in fileSystem.Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories).ToList())
            {
                var target = fileSystem.Path.Combine(to, fileSystem.Path.GetRelativePath(from, file));
                if (fileSystem.File.Exists(target))
                    continue;
                fileSystem.Directory.CreateDirectory(fileSystem.Path.GetDirectoryName(target)!);
                fileSystem.File.Move(file, target);
            }
        }
        else
        {
            fileSystem.Directory.Move(from, to);
        }

        manifest =
        [
            .. manifest.Select(entry =>
                entry.StartsWith($"{betas}/", StringComparison.OrdinalIgnoreCase) ? pack.PackFolder + entry[betas.Length..] : entry
            ),
        ];
        SaveManifest(manifest); // whatever comes now: these are the files of the beta
        return manifest;
    }

    /// <summary>What belongs to the player: saves, Riivolution's settings, My Stuff, what the game made, the Wii launcher's own settings.</summary>
    public bool IsUserData(string relative)
    {
        var path = relative.Replace('\\', '/').TrimStart('/');
        if (path.StartsWith("riivolution/save/", StringComparison.OrdinalIgnoreCase))
            return true;
        if (path.StartsWith("riivolution/config/", StringComparison.OrdinalIgnoreCase))
            return true;
        foreach (var folder in new[] { pack.PackFolder, pack.BetaPackFolder })
            if (path.StartsWith($"{folder}/My Stuff/", StringComparison.OrdinalIgnoreCase))
                return true;
        if (pack.IsGameData(path))
            return true;
        if (path.StartsWith("ctgpr/", StringComparison.OrdinalIgnoreCase))
            return true;
        var name = path[(path.LastIndexOf('/') + 1)..];
        return name is ".settings" or ".restart" or ".sdtest" || name.Equals("rksys.dat", StringComparison.OrdinalIgnoreCase);
    }

    private void DeleteFromRoot(string relative)
    {
        if (IsUserData(relative) || !TryGetWithin(Root, relative, out var path, out _))
            return;
        TryDelete(path);
    }

    /// <summary>Deletes a folder the pack owns, file by file, leaving the user's files (My Stuff, the launcher's settings) in it.</summary>
    private void DeleteOwnedFolder(string top)
    {
        if (!TryGetWithin(Root, top, out var folder, out _) || !fileSystem.Directory.Exists(folder))
            return;
        foreach (var file in fileSystem.Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).ToList())
        {
            var relative = fileSystem.Path.GetRelativePath(Root, file).Replace('\\', '/');
            if (!IsUserData(relative))
                TryDelete(file);
        }

        foreach (
            var dir in fileSystem.Directory.EnumerateDirectories(folder, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length)
        )
        {
            if (!fileSystem.Directory.EnumerateFileSystemEntries(dir).Any())
                fileSystem.Directory.Delete(dir);
        }

        if (!fileSystem.Directory.EnumerateFileSystemEntries(folder).Any())
            fileSystem.Directory.Delete(folder);
    }

    private List<string> LoadManifest()
    {
        try
        {
            var path = paths.GetManifestFilePath(pack);
            return fileSystem.File.Exists(path) ? JsonSerializer.Deserialize<List<string>>(fileSystem.File.ReadAllText(path)) ?? [] : [];
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not read {Pack}'s manifest", pack.Title);
            return [];
        }
    }

    private void SaveManifest(List<string> entries)
    {
        var path = paths.GetManifestFilePath(pack);
        fileSystem.Directory.CreateDirectory(fileSystem.Path.GetDirectoryName(path)!);
        fileSystem.File.WriteAllText(path, JsonSerializer.Serialize(entries, new JsonSerializerOptions { WriteIndented = true }));
    }

    private void TryDelete(string path)
    {
        try
        {
            if (fileSystem.File.Exists(path))
                fileSystem.File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Could not delete {Path}", path);
        }
    }

    private void DeleteFolder(string folder)
    {
        try
        {
            if (fileSystem.Directory.Exists(folder))
                fileSystem.Directory.Delete(folder, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Could not delete {Folder}", folder);
        }
    }

    /// <summary>
    /// A zip's or manifest's '/'-separated path below <paramref name="root"/>: never rooted, never with "..", so nothing
    /// lands outside the pack's folder. Goes through the file system abstraction, like everything else here.
    /// </summary>
    private bool TryGetWithin(string root, string path, out string fullPath, out string relative)
    {
        fullPath = string.Empty;
        relative = string.Empty;
        if (string.IsNullOrWhiteSpace(path))
            return false;
        var normalized = path.Replace('\\', '/').Trim();
        if (normalized.StartsWith('/') || normalized.Contains(':'))
            return false;
        var parts = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Any(part => part is "." or ".."))
            return false;
        relative = string.Join('/', parts);
        fullPath = fileSystem.Path.Combine([root, .. parts]);
        var rootFull =
            fileSystem.Path.GetFullPath(root).TrimEnd(fileSystem.Path.DirectorySeparatorChar) + fileSystem.Path.DirectorySeparatorChar;
        return fileSystem.Path.GetFullPath(fullPath).StartsWith(rootFull, StringComparison.OrdinalIgnoreCase);
    }

    private static string SafeFileName(string name) =>
        string.Concat(name.Select(character => Path.GetInvalidFileNameChars().Contains(character) ? '_' : character));
}
