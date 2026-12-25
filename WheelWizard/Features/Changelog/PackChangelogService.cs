using System.Collections.Concurrent;
using System.IO.Abstractions;
using System.Text;
using Microsoft.Extensions.Logging;
using WheelWizard.CustomDistributions;

namespace WheelWizard.Changelog;

/// <param name="Installed">The beta on this computer, <see langword="null"/> when the pack isn't installed.</param>
public sealed record PackChangelog(IReadOnlyList<ChangelogBeta> Betas, PackVersion? Installed)
{
    /// <summary>The game marks the others too: they are out, but not on this computer yet.</summary>
    public bool IsInstalled(ChangelogBeta beta) => Installed is { } installed && (beta.Number ?? 0) <= installed.Number;
}

public interface IPackChangelogService
{
    /// <summary>The installed pack's own list. Empty when the pack isn't installed.</summary>
    PackChangelog GetInstalled(PackDefinition pack);

    /// <summary>
    /// The newest beta's list when that beta isn't installed yet: it has everything the installed one has, with the newer betas on top.
    /// <see langword="null"/> when nothing newer is out.
    /// </summary>
    Task<OperationResult<PackChangelog?>> GetNewerAsync(PackDefinition pack, CancellationToken cancellationToken = default);
}

public sealed class PackChangelogService(
    ICustomDistributionPaths paths,
    IPackReleaseService releases,
    IRemoteZip zips,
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
            return new(
                installed is not null && files.File.Exists(path) ? PackChangelogFile.Parse(files.File.ReadAllText(path)) : [],
                installed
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
        if (newest is null || newest.Number <= installed?.Number)
            return Ok<PackChangelog?>(null);

        if (!_published.TryGetValue((pack.Id, newest.Number), out var betas))
        {
            var read = await ReadAsync(pack, newest, cancellationToken);
            if (read.IsFailure)
                return read.Error;
            _published[(pack.Id, newest.Number)] = betas = read.Value;
        }

        return Ok<PackChangelog?>(new(betas, installed));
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
            var content = await zips.ReadFileAsync(zip, $"{pack.PackFolder}/Binaries/{PackChangelogFile.FileName}", cancellationToken);
            if (content.IsFailure)
                return content.Error;
            if (content.Value is { } bytes && PackChangelogFile.Parse(Encoding.UTF8.GetString(bytes)) is { Count: > 0 } betas)
                return Ok(betas);
        }

        return Fail($"{pack.BetaWord} {release.Number} has no changelog.");
    }
}
