namespace WheelWizard.Shared.Downloads;

public sealed record DownloadProgress(long BytesReceived, long? TotalBytes, int Attempt = 1, bool Retrying = false)
{
    public int Percentage => TotalBytes is > 0 ? (int)Math.Clamp(BytesReceived * 100d / TotalBytes.Value, 0, 100) : 0;
    public string RetryNote => $"Retrying... Attempt {Attempt}";
    public bool IsComplete => TotalBytes is > 0 && BytesReceived >= TotalBytes;
}

/// <param name="MaxAttempts">After so many without anything new a download is given up. The one that broke off after it had brought something is the first.</param>
/// <param name="Silence">How long a connection may bring nothing.</param>
/// <param name="MaxAttemptsToGoOn">
/// The same for one that would go on in the middle: what is there already is worth waiting for, some four minutes without a network.
/// </param>
public sealed record DownloadOptions(int MaxAttempts = 5, TimeSpan? RetryDelay = null, TimeSpan? Silence = null, int MaxAttemptsToGoOn = 10)
{
    private const int LongestWait = 30;

    public TimeSpan SilenceLimit => Silence ?? TimeSpan.FromSeconds(30);

    public TimeSpan WaitAfter(int attempt) => (RetryDelay ?? TimeSpan.FromSeconds(1)) * Math.Min(Math.Pow(2, attempt), LongestWait);
}

/// <summary>A connection that broke, or that brings nothing any more.</summary>
public sealed class ConnectionLostException(string message, Exception? cause = null) : IOException(message, cause);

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
