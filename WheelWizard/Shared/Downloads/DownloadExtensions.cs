using Microsoft.Extensions.DependencyInjection.Extensions;

namespace WheelWizard.Shared.Downloads;

public static class DownloadExtensions
{
    public static IServiceCollection AddDownloads(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(new DownloadOptions());
        services.AddHttpClient(
            DownloadService.ClientName,
            (provider, client) =>
            {
                client.ConfigureWheelWizardClient(provider);
                client.Timeout = TimeSpan.FromSeconds(30);
            }
        );
        services.AddSingleton<IDownloadService, DownloadService>();
        return services;
    }

    /// <summary>
    /// The next bytes from a connection. It counts as lost when none come for a while: the other side can be gone without a word, as after this computer
    /// has slept, and a read alone would wait for it forever.
    /// </summary>
    /// <exception cref="ConnectionLostException">Also for whatever else ends it in the middle, such as half of an encrypted block.</exception>
    public static async ValueTask<int> ReadOrGiveUpAsync(
        this Stream connection,
        Memory<byte> buffer,
        TimeSpan limit,
        CancellationToken cancellationToken
    )
    {
        using var silence = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        silence.CancelAfter(limit);
        try
        {
            return await connection.ReadAsync(buffer, silence.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ConnectionLostException($"Nothing has come for {limit.TotalSeconds:0} seconds.");
        }
        catch (IOException error) when (error is not HttpIOException)
        {
            throw new ConnectionLostException(error.Message, error);
        }
    }
}
