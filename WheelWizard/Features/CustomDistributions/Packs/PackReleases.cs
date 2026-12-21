using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace WheelWizard.CustomDistributions;

/// <summary>A zip attached to a release.</summary>
/// <param name="Sha256">Lower-case hex from GitHub's <c>digest</c> ("sha256:..."), when it gives one.</param>
public sealed record PackReleaseAsset(string Name, string Url, long Size, string? Sha256);

/// <summary>A zip that brings a pack from one beta to another: a Mini zip (from the beta before) or "Beta A to Beta N" (from A).</summary>
public sealed record PackPatchAsset(int From, int To, PackReleaseAsset Asset);

/// <summary>One published beta of a pack: its full zip and the zips that update to it.</summary>
public sealed record PackRelease(int Number, string Tag, PackReleaseAsset? Full, IReadOnlyList<PackPatchAsset> Patches);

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
            if (!release.TagName.StartsWith(pack.ReleaseTagPrefix, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!int.TryParse(release.TagName[pack.ReleaseTagPrefix.Length..], out var number))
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
                    var from = int.Parse(span.Groups[1].Value);
                    var to = int.Parse(span.Groups[2].Value);
                    if (to == number && from < to)
                        patches.Add(new(from, to, item));
                }
                else if (MiniRegex().Match(asset.Name) is { Success: true } mini)
                {
                    if (int.Parse(mini.Groups[1].Value) == number)
                        patches.Add(new(number - 1, number, item));
                }
                else if (BetaRegex().Match(asset.Name) is { Success: true } beta && int.Parse(beta.Groups[1].Value) == number)
                    full = item;
            }

            result.Add(new(number, release.TagName, full, patches));
        }

        return result.OrderByDescending(release => release.Number).ToList();
    }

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

    // GitHub turns spaces of uploaded names into dots: "Luminous.Redux.v2.Mini.Beta.142.zip".
    [GeneratedRegex(@"Beta[ ._-](\d+)[ ._-]to[ ._-]Beta[ ._-](\d+)\.zip$", RegexOptions.IgnoreCase)]
    private static partial Regex SpanRegex();

    [GeneratedRegex(@"Mini[ ._-]Beta[ ._-](\d+)\.zip$", RegexOptions.IgnoreCase)]
    private static partial Regex MiniRegex();

    [GeneratedRegex(@"Beta[ ._-](\d+)\.zip$", RegexOptions.IgnoreCase)]
    private static partial Regex BetaRegex();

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
