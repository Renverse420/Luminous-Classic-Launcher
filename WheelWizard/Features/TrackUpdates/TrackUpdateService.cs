using System.Collections.Concurrent;
using System.IO.Abstractions;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using WheelWizard.CustomDistributions;
using WheelWizard.Shared.IO;

namespace WheelWizard.TrackUpdates;

/// <summary>
/// The tracks a pack's project managers publish between two betas. The game downloads them by itself, too; the launcher puts them into the
/// pack's folder before it starts the game, so that nobody waits there, and the native version, which can't download them, has them as well.
/// </summary>
public interface ITrackUpdateService
{
    /// <summary>The track update in the pack's folder; 0: the tracks its beta came with.</summary>
    int GetInstalledNumber(PackDefinition pack);

    /// <summary>
    /// The newest track update, if the pack's folder doesn't have it and its beta can use it. Otherwise, and when the server doesn't
    /// answer in a few seconds, <see langword="null"/>: the game runs without it.
    /// </summary>
    /// <param name="evenIfInstalled">Also the one the folder says it has, to look at all of its files again.</param>
    Task<TrackUpdate?> FindAsync(PackDefinition pack, bool evenIfInstalled = false, CancellationToken cancellationToken = default);

    /// <summary>Brings the pack's folder to that track update: downloads what is missing or different, and takes away what is gone.</summary>
    Task<OperationResult> InstallAsync(PackDefinition pack, TrackUpdate update, DistributionOperation operation);

    /// <summary>What every track update brought: the newest list there is, from the server or else from the pack's folder.</summary>
    Task<TracksText> GetTextAsync(PackDefinition pack, CancellationToken cancellationToken = default);

    /// <summary>The same as the pack's folder has it.</summary>
    TracksText GetInstalledText(PackDefinition pack);

    /// <summary>Files (below the pack's folder) that the installed track update has taken away: old copies on an SD card can go, too.</summary>
    IReadOnlyList<string> GetGoneFiles(PackDefinition pack);

    /// <summary>
    /// Takes back an installation that stopped in the middle, because a file was in use or the computer went off: every file is as it was
    /// before. <see cref="FindAsync"/> and <see cref="InstallAsync"/> do that first; so does whoever else changes the pack's folder.
    /// <see langword="false"/>: it doesn't work now, the folder still has files of both, and nobody may put anything new there.
    /// </summary>
    bool TakeBackHalfInstalled(PackDefinition pack);
}

public sealed class TrackUpdateService(
    IHttpClientFactory clients,
    ICustomDistributionPaths paths,
    IFileSystem fileSystem,
    ILogger<TrackUpdateService> logger
) : ITrackUpdateService
{
    public const string ClientName = "TrackUpdates";

    /// <summary>For tests on one PC: another room server.</summary>
    public const string UrlEnvironmentVariable = "LCL_TRACKS_URL";

    public const string DefaultUrl = "http://server.renverse.xyz:47802/tracks/";

    private static string Url => Environment.GetEnvironmentVariable(UrlEnvironmentVariable) is { Length: > 0 } url ? url : DefaultUrl;

    /// <summary>Somebody waits for the game meanwhile.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    /// <summary>The server's answer; it has more in it.</summary>
    private sealed record ServerStatus(int Revision);

    /// <summary>What <see cref="GetGoneFiles"/> needs, next to the pack's manifest.</summary>
    private sealed record InstalledList(int Number, IReadOnlyList<string> Gone);

    /// <summary>A file an installation changes, below the pack's folder. Its number in the plan is its name in the work folder.</summary>
    private sealed record PlannedFile(string Path, bool WasThere, bool IsGone);

    private readonly ConcurrentDictionary<PackId, TracksText> _texts = new();

    private string InFolder(PackDefinition pack, string relative) =>
        fileSystem.Path.Combine([paths.GetPackFolderPath(pack), .. relative.Split('/')]);

    private string TextPath(PackDefinition pack) => InFolder(pack, $"Binaries/{TracksText.FileName}");

    private string ListPath(PackDefinition pack) => fileSystem.Path.Combine(paths.GetRootFolderPath(pack), "track-update.json");

    /// <summary>
    /// An installation's work folder, next to the pack's: <c>new\n</c> is the plan's file n before it is in its place, <c>old\n</c> what was
    /// there before. With a plan in it an installation has begun and not ended.
    /// </summary>
    private string WorkFolder(PackDefinition pack) => fileSystem.Path.Combine(paths.GetRootFolderPath(pack), "track-update");

    private string PlanPath(PackDefinition pack) => fileSystem.Path.Combine(WorkFolder(pack), "plan.json");

    public int GetInstalledNumber(PackDefinition pack) => GetInstalledText(pack).Number;

    public TracksText GetInstalledText(PackDefinition pack)
    {
        try
        {
            var path = TextPath(pack);
            return fileSystem.File.Exists(path) ? TracksText.Parse(fileSystem.File.ReadAllText(path)) : TracksText.None;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Could not read which tracks {Pack} has", pack.Title);
            return TracksText.None;
        }
    }

    public IReadOnlyList<string> GetGoneFiles(PackDefinition pack)
    {
        try
        {
            var path = ListPath(pack);
            var list = fileSystem.File.Exists(path) ? JsonSerializer.Deserialize<InstalledList>(fileSystem.File.ReadAllText(path)) : null;
            return list is not null && list.Number == GetInstalledNumber(pack) ? list.Gone : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            logger.LogWarning(exception, "Could not read {Pack}'s list of old tracks", pack.Title);
            return [];
        }
    }

    /// <summary>The update is in by now, whether this works or not: without it an SD card only keeps a few old files.</summary>
    private void SaveGoneFiles(PackDefinition pack, TrackUpdate update)
    {
        try
        {
            var gone = update.Files.Where(file => file.IsGone).Select(file => TrackUpdate.InPackFolder(file.Path)).ToList();
            fileSystem.File.WriteAllText(ListPath(pack), JsonSerializer.Serialize(new InstalledList(update.Number, gone)));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Could not save which files {Update} took out of {Pack}", update.Name, pack.Title);
        }
    }

    public async Task<TrackUpdate?> FindAsync(
        PackDefinition pack,
        bool evenIfInstalled = false,
        CancellationToken cancellationToken = default
    )
    {
        if (paths.ReadVersion(pack) is not { } beta)
            return null;
        TakeBackHalfInstalled(pack);
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        patience.CancelAfter(Patience);
        try
        {
            using var client = clients.CreateClient(ClientName);
            var status = await client.GetFromJsonAsync<ServerStatus>($"{Url}{pack.Key}", JsonSerializerOptions.Web, patience.Token);
            var installed = GetInstalledNumber(pack);
            if (status is null || status.Revision == 0 || (evenIfInstalled ? status.Revision < installed : status.Revision <= installed))
                return null;

            var update = await ReadUpdateAsync(client, pack, status.Revision, patience.Token);
            if (update.IsFailure)
            {
                logger.LogWarning(
                    "{Pack}'s track update {Number} can't be used: {Problem}",
                    pack.Title,
                    status.Revision,
                    update.Error.Message
                );
                return null;
            }

            if (beta.Number >= update.Value.OldestBeta && installed >= update.Value.Oldest)
                return update.Value;
            logger.LogInformation("{Pack} needs a newer beta for {Update}", pack.Title, update.Value.Name);
            return null;
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or IOException or OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            logger.LogInformation("The room server didn't say whether {Pack} has new tracks: {Problem}", pack.Title, exception.Message);
            return null;
        }
    }

    private async Task<OperationResult<TrackUpdate>> ReadUpdateAsync(
        HttpClient client,
        PackDefinition pack,
        int number,
        CancellationToken cancellationToken
    )
    {
        var code = InFolder(pack, "Binaries/CodeR.pul");
        if (!fileSystem.File.Exists(code))
            return Fail("The pack has no CodeR.pul.");
        var keys = TrackUpdate.FindTrustedKeys(await fileSystem.File.ReadAllBytesAsync(code, cancellationToken));
        var blob = await client.GetByteArrayAsync($"{Url}{pack.Key}/revision/{number}", cancellationToken);
        var update = TrackUpdate.Read(blob, keys);
        return update.IsSuccess && update.Value.Number != number ? Fail("The server sent another track update.") : update;
    }

    public async Task<OperationResult> InstallAsync(PackDefinition pack, TrackUpdate update, DistributionOperation operation)
    {
        var downloads = fileSystem.Path.Combine(paths.GetDownloadFolderPath(pack), "Tracks");
        if (!TakeBackHalfInstalled(pack))
            return Fail($"{update.Name} could not be installed: {pack.Title}'s files are in use. Close the game and try again.");
        try
        {
            operation.Report(new(Message: $"Looking at {pack.Title}'s tracks", CanCancel: true));
            var wanted = await Task.Run(() => update.Files.Where(file => !IsThere(pack, file)).ToList(), operation.CancellationToken);
            var files = wanted.Where(file => !file.IsGone).ToList();

            fileSystem.Directory.CreateDirectory(downloads);
            var total = files.DistinctBy(file => file.Sha256).Sum(file => file.Size);
            if (fileSystem.LacksSpace(downloads, total * 2))
                return DriveExtensions.DiskFull();

            long done = 0;
            using (var client = clients.CreateClient(ClientName))
                foreach (var file in files.DistinctBy(file => file.Sha256))
                {
                    var result = await DownloadAsync(
                        client,
                        pack,
                        file,
                        fileSystem.Path.Combine(downloads, file.Sha256),
                        bytes =>
                        {
                            done += bytes;
                            operation.Report(
                                new(
                                    Message: $"Getting {update.Name}",
                                    Goal: $"{total / 1048576.0:0.0} MB",
                                    Percent: (int)Math.Min(100, done * 100 / Math.Max(1, total)),
                                    CanCancel: true
                                )
                            );
                        },
                        operation.CancellationToken
                    );
                    if (result.IsFailure)
                        return result;
                }

            operation.Report(new(Message: $"Installing {update.Name}", CanCancel: false));
            PutInPlace(pack, wanted, downloads);
            SaveGoneFiles(pack, update);
            return Ok();
        }
        catch (OperationCanceledException) when (operation.CancellationToken.IsCancellationRequested)
        {
            return Fail("The download was cancelled.");
        }
        catch (Exception exception)
            when (exception is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            logger.LogWarning(exception, "{Update} of {Pack} was not installed", update.Name, pack.Title);
            TakeBackHalfInstalled(pack);
            return Fail($"{update.Name} could not be installed: {exception.Message}");
        }
        finally
        {
            DeleteFolder(downloads);
        }
    }

    /// <summary>
    /// All of the files or none: a pack with half of an update has the wrong tracks for its list, and plays them with others online. The new
    /// ones first come next to the pack's folder, so that a full disk shows before anything has changed. Then every file changes places in a
    /// moment, and until the last one has, the plan says how to go back.
    /// </summary>
    private void PutInPlace(PackDefinition pack, IReadOnlyList<TrackUpdateFile> files, string downloads)
    {
        var work = WorkFolder(pack);
        var (newFolder, oldFolder) = (fileSystem.Path.Combine(work, "new"), fileSystem.Path.Combine(work, "old"));
        fileSystem.Directory.CreateDirectory(newFolder);
        fileSystem.Directory.CreateDirectory(oldFolder);
        // Tracks.txt last: it says that all the others are there
        var ordered = files.OrderBy(file => file.Path.EndsWith(TracksText.FileName, StringComparison.Ordinal)).ToList();
        var plan = ordered
            .Select(file => TrackUpdate.InPackFolder(file.Path))
            .Select((path, i) => new PlannedFile(path, fileSystem.File.Exists(InFolder(pack, path)), ordered[i].IsGone))
            .ToList();
        for (var i = 0; i < ordered.Count; i++)
            if (!ordered[i].IsGone)
                fileSystem.File.Copy(
                    fileSystem.Path.Combine(downloads, ordered[i].Sha256),
                    fileSystem.Path.Combine(newFolder, $"{i}"),
                    true
                );

        var planPath = PlanPath(pack);
        using (var stream = fileSystem.File.Create(planPath + ".new"))
        {
            JsonSerializer.Serialize(stream, plan);
            stream.Flush(flushToDisk: true);
        }

        fileSystem.File.Move(planPath + ".new", planPath, overwrite: true);
        for (var i = 0; i < plan.Count; i++)
        {
            var target = InFolder(pack, plan[i].Path);
            if (plan[i].WasThere)
                fileSystem.File.Move(target, fileSystem.Path.Combine(oldFolder, $"{i}"), overwrite: true);
            if (plan[i].IsGone)
                continue;
            fileSystem.Directory.CreateDirectory(fileSystem.Path.GetDirectoryName(target)!);
            fileSystem.File.Move(fileSystem.Path.Combine(newFolder, $"{i}"), target);
        }

        fileSystem.File.Delete(planPath);
        DeleteFolder(work);
    }

    public bool TakeBackHalfInstalled(PackDefinition pack)
    {
        var work = WorkFolder(pack);
        try
        {
            if (!fileSystem.Directory.Exists(work))
                return true;
            var planPath = PlanPath(pack);
            if (fileSystem.File.Exists(planPath))
            {
                var plan = ReadPlan(planPath);
                for (var i = 0; i < plan.Count; i++)
                {
                    var target = InFolder(pack, plan[i].Path);
                    var old = fileSystem.Path.Combine(work, "old", $"{i}");
                    // each step can be done twice: this can be stopped, too
                    if (plan[i].WasThere && fileSystem.File.Exists(old))
                        fileSystem.File.Move(old, target, overwrite: true);
                    else if (!plan[i].WasThere && fileSystem.File.Exists(target))
                        fileSystem.File.Delete(target);
                }

                fileSystem.File.Delete(planPath);
                logger.LogWarning("An installation of {Pack}'s tracks had stopped half way: they are as before it", pack.Title);
            }

            DeleteFolder(work);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Could not take back a half installed track update of {Pack}", pack.Title);
            return false;
        }
    }

    /// <summary>It is written whole before the first file moves; should the disk have damaged it, there is nothing to go by.</summary>
    private List<PlannedFile> ReadPlan(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<List<PlannedFile>>(fileSystem.File.ReadAllText(path)) ?? [];
        }
        catch (JsonException exception)
        {
            logger.LogWarning(exception, "The plan of a half installed track update can't be read");
            return [];
        }
    }

    /// <summary>Whether the pack's folder has that file already, or doesn't have it if it is gone.</summary>
    private bool IsThere(PackDefinition pack, TrackUpdateFile file)
    {
        var path = InFolder(pack, TrackUpdate.InPackFolder(file.Path));
        var exists = fileSystem.File.Exists(path);
        if (file.IsGone)
            return !exists;
        if (!exists || fileSystem.FileInfo.New(path).Length != file.Size)
            return false;
        using var stream = fileSystem.File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream)) == file.Sha256;
    }

    private async Task<OperationResult> DownloadAsync(
        HttpClient client,
        PackDefinition pack,
        TrackUpdateFile file,
        string to,
        Action<int> progress,
        CancellationToken cancellationToken
    )
    {
        using var response = await client.GetAsync(
            $"{Url}{pack.Key}/file/{file.Sha256}",
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken
        );
        response.EnsureSuccessStatusCode();
        await using var from = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[1 << 16];
        long size = 0;
        await using (var output = fileSystem.File.Create(to))
            while (await from.ReadAsync(buffer, cancellationToken) is > 0 and var read)
            {
                size += read;
                if (size > file.Size)
                    break;
                sha.AppendData(buffer, 0, read);
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                progress(read);
            }

        return size == file.Size && Convert.ToHexStringLower(sha.GetHashAndReset()) == file.Sha256
            ? Ok()
            : Fail($"{TrackUpdate.InPackFolder(file.Path)} came damaged. Please try again.");
    }

    public async Task<TracksText> GetTextAsync(PackDefinition pack, CancellationToken cancellationToken = default)
    {
        var installed = GetInstalledText(pack);
        if (await FindAsync(pack, cancellationToken: cancellationToken) is not { } newer)
            return installed;
        if (_texts.TryGetValue(pack.Id, out var known) && known.Number == newer.Number)
            return known;
        try
        {
            var file = newer.Files.First(file => file.Path == $"/Binaries/{TracksText.FileName}");
            using var client = clients.CreateClient(ClientName);
            var data = await client.GetByteArrayAsync($"{Url}{pack.Key}/file/{file.Sha256}", cancellationToken);
            if (Convert.ToHexStringLower(SHA256.HashData(data)) != file.Sha256)
                return installed;
            return _texts[pack.Id] = TracksText.Parse(Encoding.UTF8.GetString(data));
        }
        catch (Exception exception) when (exception is HttpRequestException or InvalidOperationException)
        {
            logger.LogInformation("What {Update} of {Pack} brought can't be read: {Problem}", newer.Name, pack.Title, exception.Message);
            return installed;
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
}
