using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace WheelWizard.CustomDistributions;

/// <summary>A zip attached to a release.</summary>
/// <param name="Sha256">Lower-case hex from GitHub's <c>digest</c> ("sha256:..."), when it gives one.</param>
public sealed record PackReleaseAsset(string Name, string Url, long Size, string? Sha256);

/// <summary>A zip that brings a pack from one version to another: a Mini zip (from the one before) or "Beta A to Beta N" (from A).</summary>
public sealed record PackPatchAsset(int From, int To, PackReleaseAsset Asset);

/// <summary>One published version of a pack: its full zip and the zips that update to it.</summary>
/// <param name="Tracks">The last number of its name when the pack is out of beta (<see cref="PackNumbering"/>).</param>
public sealed record PackRelease(int Number, string Tag, PackReleaseAsset? Full, IReadOnlyList<PackPatchAsset> Patches, int Tracks = 0);

/// <summary>How to get from the installed beta to the newest: the newest full zip, or patch zips applied in order.</summary>
public sealed record PackUpdatePlan(int? From, int To, PackReleaseAsset? Full, IReadOnlyList<PackPatchAsset> Patches)
{
    public bool IsFull => Full is not null;
    public long TotalBytes => Full?.Size ?? Patches.Sum(patch => patch.Asset.Size);
}

public interface IPackReleaseService
{
    /// <summary>The pack's releases, newest first; answered from a short cache so Home's refreshes don't use up GitHub's limit.</summary>
    Task<OperationResult<IReadOnlyList<PackRelease>>> GetReleasesAsync(
        PackDefinition pack,
        bool refresh = false,
        CancellationToken cancellationToken = default
    );
}

public sealed partial class PackReleaseService(IHttpClientFactory clients, TimeProvider time, ILogger<PackReleaseService> logger)
    : IPackReleaseService
{
    public const string ClientName = "PackReleases";
    private static readonly TimeSpan CacheTime = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _lock = new(1, 1);
    private (DateTimeOffset At, List<GitHubReleaseJson> Releases)? _cache;

    public static string ReleasesUrl =>
        Environment.GetEnvironmentVariable(Packs.ReleasesUrlEnvironmentVariable) is { Length: > 0 } url ? url : Packs.DefaultReleasesUrl;

    public async Task<OperationResult<IReadOnlyList<PackRelease>>> GetReleasesAsync(
        PackDefinition pack,
        bool refresh = false,
        CancellationToken cancellationToken = default
    )
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (refresh || _cache is not { } cache || time.GetUtcNow() - cache.At > CacheTime)
            {
                var fetched = await FetchAsync(cancellationToken);
                if (fetched.IsFailure)
                    return fetched.Error;
                _cache = cache = (time.GetUtcNow(), fetched.Value);
            }

            return Ok(Select(pack, cache.Releases));
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<OperationResult<List<GitHubReleaseJson>>> FetchAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var client = clients.CreateClient(ClientName);
            using var request = new HttpRequestMessage(HttpMethod.Get, ReleasesUrl);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await client.SendAsync(request, cancellationToken);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return Ok(new List<GitHubReleaseJson>()); // no releases repository yet: nothing published
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var releases = await JsonSerializer.DeserializeAsync<List<GitHubReleaseJson>>(stream, JsonOptions, cancellationToken);
            return Ok(releases ?? []);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Could not read the packs' releases from {Url}", ReleasesUrl);
            return Fail($"Could not reach the packs' releases: {exception.Message}");
        }
    }

    /// <summary>The releases of one pack, newest first. Drafts and releases with an unknown tag are left out.</summary>
    public static IReadOnlyList<PackRelease> Select(PackDefinition pack, IEnumerable<GitHubReleaseJson> releases)
    {
        var result = new List<PackRelease>();
        foreach (var release in releases)
        {
            if (release.Draft || release.TagName is null)
                continue;
            if (ReadTag(pack, release.TagName) is not var (number, tracks))
                continue;

            PackReleaseAsset? full = null;
            var patches = new List<PackPatchAsset>();
            foreach (var asset in release.Assets ?? [])
            {
                if (asset.Name is null || asset.BrowserDownloadUrl is null)
                    continue;
                if (!asset.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    continue;
                var item = new PackReleaseAsset(asset.Name, asset.BrowserDownloadUrl, asset.Size, ParseDigest(asset.Digest));
                if (SpanRegex().Match(asset.Name) is { Success: true } span)
                {
                    var (from, to) = (NumberIn(pack, span, 1), NumberIn(pack, span, 3));
                    if (to == number && from < to)
                        patches.Add(new(from, to, item));
                }
                else if (MiniRegex().Match(asset.Name) is { Success: true } mini)
                {
                    if (NumberIn(pack, mini, 1) == number)
                        patches.Add(new(number - 1, number, item));
                }
                else if (FullRegex().Match(asset.Name) is { Success: true } whole && NumberIn(pack, whole, 1) == number)
                    full = item;
            }

            result.Add(new(number, release.TagName, full, patches, tracks));
        }

        return result.OrderByDescending(release => release.Number).ToList();
    }

    /// <summary>"luminous-beta-181", "classic-v5-beta-68", "classic-v5.0.1.3": the version's number, and the last one of its name.</summary>
    private static (int Number, int Tracks)? ReadTag(PackDefinition pack, string tag)
    {
        if (pack.Numbering is { } numbering && tag.StartsWith($"{pack.Key}-", StringComparison.OrdinalIgnoreCase))
            if (numbering.Read(tag[(pack.Key.Length + 1)..]) is { } version)
                return version;
        if (
            !tag.StartsWith(pack.ReleaseTagPrefix, StringComparison.OrdinalIgnoreCase)
            || !int.TryParse(tag[pack.ReleaseTagPrefix.Length..], out var number)
        )
            return null;
        // "classic-v5-beta-69" is v5.0.0.0 once more, for launchers from before 1.14, which only know that name
        return number >= pack.Numbering?.First ? null : (number, 0);
    }

    /// <summary>The number in a zip's name: a beta's in that group, or else the third one of "v5.0.1.3" in the next.</summary>
    private static int NumberIn(PackDefinition pack, Match name, int group) =>
        name.Groups[group].Success ? int.Parse(name.Groups[group].Value)
        : pack.Numbering is { } numbering ? numbering.First + int.Parse(name.Groups[group + 1].Value)
        : -1;

    /// <summary>
    /// What to download for <paramref name="installed"/> (null: nothing installed) to become the newest beta that has a full
    /// zip. Patch zips when a chain of them reaches it and costs less than the full zip; <see langword="null"/> when there is
    /// nothing newer.
    /// </summary>
    public static PackUpdatePlan? Plan(int? installed, IReadOnlyList<PackRelease> releases)
    {
        var newest = releases.Where(release => release.Full is not null).MaxBy(release => release.Number);
        if (newest is null || installed >= newest.Number)
            return null;
        if (installed is not { } from)
            return new(null, newest.Number, newest.Full, []);

        // The cheapest chain of patch zips (Dijkstra over betas; the graph is tiny).
        var patches = releases.SelectMany(release => release.Patches).Where(patch => patch.To <= newest.Number).ToList();
        var best = new Dictionary<int, (long Bytes, List<PackPatchAsset> Path)> { [from] = (0, []) };
        var open = new SortedSet<(long Bytes, int Beta)> { (0, from) };
        while (open.Count > 0)
        {
            var (bytes, beta) = open.Min;
            open.Remove(open.Min);
            if (beta == newest.Number)
                break;
            foreach (var patch in patches.Where(patch => patch.From == beta))
            {
                var cost = bytes + patch.Asset.Size;
                if (best.TryGetValue(patch.To, out var known) && known.Bytes <= cost)
                    continue;
                if (best.ContainsKey(patch.To))
                    open.Remove((best[patch.To].Bytes, patch.To));
                best[patch.To] = (cost, [.. best[beta].Path, patch]);
                open.Add((cost, patch.To));
            }
        }

        if (best.TryGetValue(newest.Number, out var chain) && chain.Bytes < newest.Full!.Size)
            return new(from, newest.Number, null, chain.Path);
        return new(from, newest.Number, newest.Full, []);
    }

    private static string? ParseDigest(string? digest) =>
        digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..].ToLowerInvariant() : null;

    // GitHub turns spaces of uploaded names into dots: "Luminous.Redux.v2.Mini.Beta.142.zip", "CTGP.Classic.v5.0.1.3.Mini.zip",
    // "CTGP.Classic.v5.Beta.68.to.v5.0.0.0.zip".
    private const string AnyVersion = @"(?:Beta[ ._-](\d+)|v5\.0\.(\d+)\.\d+)";

    [GeneratedRegex(AnyVersion + @"[ ._-]to[ ._-]" + AnyVersion + @"\.zip$", RegexOptions.IgnoreCase)]
    private static partial Regex SpanRegex();

    [GeneratedRegex(@"(?:Mini[ ._-]Beta[ ._-](\d+)|v5\.0\.(\d+)\.\d+[ ._-]Mini)\.zip$", RegexOptions.IgnoreCase)]
    private static partial Regex MiniRegex();

    [GeneratedRegex(AnyVersion + @"\.zip$", RegexOptions.IgnoreCase)]
    private static partial Regex FullRegex();

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
}

/// <summary>The parts of GitHub's release JSON this launcher reads.</summary>
public sealed class GitHubReleaseJson
{
    public string? TagName { get; set; }
    public bool Draft { get; set; }
    public bool Prerelease { get; set; }
    public List<GitHubAssetJson>? Assets { get; set; }
}

public sealed class GitHubAssetJson
{
    public string? Name { get; set; }
    public string? BrowserDownloadUrl { get; set; }
    public long Size { get; set; }

    [JsonPropertyName("digest")]
    public string? Digest { get; set; }
}
