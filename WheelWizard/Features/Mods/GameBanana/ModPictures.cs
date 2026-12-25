using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace WheelWizard.Mods.GameBanana;

/// <summary>Pictures of mods from GameBanana, kept in memory for a while. A picture that doesn't come is no error: the page shows a sign instead.</summary>
public interface IModPictures
{
    Task<byte[]?> GetAsync(string url, CancellationToken cancellationToken = default);
}

public sealed class ModPictures(IHttpClientFactory clients, ILogger<ModPictures> logger) : IModPictures
{
    public const string ClientName = "ModPictures";

    /// <summary>The client stops reading there (<see cref="ModsExtensions"/>). GameBanana's own pictures are far smaller.</summary>
    public const int MaxBytes = 8 * 1024 * 1024;
    private const int MaxKept = 150;
    private readonly ConcurrentDictionary<string, byte[]> _kept = new();

    // A page has 15 of them; the server gets them one after another rather than all at once.
    private readonly SemaphoreSlim _atOnce = new(4);

    public async Task<byte[]?> GetAsync(string url, CancellationToken cancellationToken = default)
    {
        if (_kept.TryGetValue(url, out var known))
            return known;
        await _atOnce.WaitAsync(cancellationToken);
        try
        {
            using var client = clients.CreateClient(ClientName);
            using var response = await client.GetAsync(url, cancellationToken);
            response.EnsureSuccessStatusCode();
            var picture = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            if (_kept.Count >= MaxKept)
                _kept.Clear();
            _kept[url] = picture;
            return picture;
        }
        catch (Exception exception)
            when (exception is HttpRequestException || exception is OperationCanceledException && !cancellationToken.IsCancellationRequested
            )
        {
            logger.LogInformation("A mod's picture did not come: {Message}", exception.Message);
            return null;
        }
        finally
        {
            _atOnce.Release();
        }
    }
}
