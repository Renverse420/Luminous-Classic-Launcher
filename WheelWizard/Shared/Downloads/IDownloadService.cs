namespace WheelWizard.Shared.Downloads;

public sealed record DownloadProgress(long BytesReceived, long? TotalBytes, int Attempt = 1, bool Retrying = false)
{
    public int Percentage => TotalBytes is > 0 ? (int)Math.Clamp(BytesReceived * 100d / TotalBytes.Value, 0, 100) : 0;
    public string RetryNote => $"Retrying... Attempt {Attempt}";
}

/// <param name="MaxAttempts">So many in a row that bring nothing new, before a download is given up.</param>
/// <param name="Silence">How long a connection may bring nothing.</param>
public sealed record DownloadOptions(int MaxAttempts = 5, TimeSpan? RetryDelay = null, TimeSpan? Silence = null)
{
    public TimeSpan BaseRetryDelay => RetryDelay ?? TimeSpan.FromSeconds(1);
    public TimeSpan SilenceLimit => Silence ?? TimeSpan.FromSeconds(30);
}

public interface IDownloadService
{
    /// <summary>
    /// Downloads a file, and puts it in its place when all of it is there. After a broken connection it goes on where it was, if the server can do that
    /// and still has the same file; otherwise from the beginning.
    /// </summary>
    Task<OperationResult<string>> DownloadAsync(
        string url,
        string destinationPath,
        bool useExactPath = false,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default
    );
}
