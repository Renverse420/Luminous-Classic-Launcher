using System.Collections.Concurrent;
using System.IO.Abstractions;
using System.Text;
using Microsoft.Extensions.Logging;
using WheelWizard.CustomDistributions;
using WheelWizard.TrackUpdates;

namespace WheelWizard.Changelog;

/// <param name="Installed">The version on this computer, <see langword="null"/> when the pack isn't installed.</param>
/// <param name="InstalledTracks">The track update on this computer; 0: none.</param>
public sealed record PackChangelog(IReadOnlyList<ChangelogBeta> Betas, PackVersion? Installed, int InstalledTracks = 0)
{
    /// <summary>The game marks the others too: they are out, but not on this computer yet.</summary>
    public bool IsInstalled(ChangelogBeta beta) =>
        Installed is { } installed && (beta.TrackUpdate is { } number ? number <= InstalledTracks : (beta.Number ?? 0) <= installed.Number);
}

public interface IPackChangelogService
{
    /// <summary>The installed pack's own list. Empty when the pack isn't installed.</summary>
    PackChangelog GetInstalled(PackDefinition pack);

    /// <summary>
    /// The newest beta's list when that beta or the newest track update isn't installed yet: it has everything the installed one has, with
    /// the newer ones on top.
    /// <see langword="null"/> when nothing newer is out.
    /// </summary>
    Task<OperationResult<PackChangelog?>> GetNewerAsync(PackDefinition pack, CancellationToken cancellationToken = default);
}

public sealed class PackChangelogService(
    ICustomDistributionPaths paths,
    IPackReleaseService releases,
    IRemoteZip zips,
    ITrackUpdateService tracks,
    IFileSystem files,
    ILogger<PackChangelogService> logger
) : IPackChangelogService
{
    // A published beta's list doesn't change anymore
    private readonly ConcurrentDictionary<(PackId Pack, int Beta), IReadOnlyList<ChangelogBeta>> _published = new();

    public PackChangelog GetInstalled(PackDefinition pack)
    {
        var installed = paths.ReadVersion(pack);
        try
        {
            var path = files.Path.Combine(paths.GetPackFolderPath(pack), "Binaries", PackChangelogFile.FileName);
            if (installed is null || !files.File.Exists(path))
                return new([], installed);
            var text = tracks.GetInstalledText(pack);
            return new(
                PackChangelogFile.Merge(PackChangelogFile.Parse(files.File.ReadAllText(path), pack), text, pack),
                installed,
                text.Number
            );
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Could not read the changelog of {Pack}", pack.Title);
            return new([], installed);
        }
    }

    public async Task<OperationResult<PackChangelog?>> GetNewerAsync(PackDefinition pack, CancellationToken cancellationToken = default)
    {
        var installed = paths.ReadVersion(pack);
        var list = await releases.GetReleasesAsync(pack, cancellationToken: cancellationToken);
        if (list.IsFailure)
            return list.Error;
        var newest = list.Value.Where(release => release.Full is not null).MaxBy(release => release.Number);
        var (text, installedTracks) = (await tracks.GetTextAsync(pack, cancellationToken), tracks.GetInstalledNumber(pack));
        if (newest is null || newest.Number <= installed?.Number)
        {
            if (text.Number <= installedTracks || GetInstalled(pack).Betas is not { Count: > 0 } known)
                return Ok<PackChangelog?>(null);
            return Ok<PackChangelog?>(
                new(PackChangelogFile.Merge([.. known.Where(beta => beta.TrackUpdate is null)], text, pack), installed, installedTracks)
            );
        }

        if (!_published.TryGetValue((pack.Id, newest.Number), out var betas))
        {
            var read = await ReadAsync(pack, newest, cancellationToken);
            if (read.IsFailure)
                return read.Error;
            _published[(pack.Id, newest.Number)] = betas = read.Value;
        }

        return Ok<PackChangelog?>(new(PackChangelogFile.Merge(betas, text, pack), installed, installedTracks));
    }

    private async Task<OperationResult<IReadOnlyList<ChangelogBeta>>> ReadAsync(
        PackDefinition pack,
        PackRelease release,
        CancellationToken cancellationToken
    )
    {
        // An update's zip has the list as well, and is the quicker one to look into
        var candidates = release.Patches.Select(patch => patch.Asset).Append(release.Full!).OrderBy(zip => zip.Size);
        foreach (var zip in candidates)
        {
            var content = await zips.ReadFileAsync(
                zip,
                $"{pack.PackFolderOf(release.Number)}/Binaries/{PackChangelogFile.FileName}",
                cancellationToken
            );
            if (content.IsFailure)
                return content.Error;
            if (content.Value is { } bytes && PackChangelogFile.Parse(Encoding.UTF8.GetString(bytes), pack) is { Count: > 0 } betas)
                return Ok(betas);
        }

        return Fail($"{pack.NameOf(release)} has no changelog.");
    }
}
