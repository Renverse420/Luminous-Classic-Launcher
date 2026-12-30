using WheelWizard.Shared.Downloads;

namespace WheelWizard.CustomDistributions;

/// <param name="TotalBytes">The size of the download that runs; 0 when it is over, and the window's title is its own again.</param>
/// <param name="Note">Stands where the speed and the time are, until the next percent.</param>
public sealed record DistributionProgress(
    string? Message = null,
    int? Percent = null,
    string? Goal = null,
    long? TotalBytes = null,
    bool? CanCancel = null,
    string? Note = null
);

/// <param name="Unattended">Runs without asking anything, e.g. the onboarding's background install; questions take their safe default.</param>
public sealed record DistributionOperation(
    IProgress<DistributionProgress>? Progress = null,
    CancellationToken CancellationToken = default,
    bool Unattended = false
)
{
    public void Report(DistributionProgress progress) => Progress?.Report(progress);
}

public static class DistributionDownloads
{
    public static async Task<OperationResult<string>> DownloadDistributionAsync(
        this IDownloadService downloads,
        string url,
        string destination,
        DistributionOperation operation,
        bool useExactPath = false
    )
    {
        operation.Report(new(CanCancel: true));
        try
        {
            return await downloads.DownloadAsync(
                url,
                destination,
                useExactPath,
                new DownloadReporter(operation),
                operation.CancellationToken
            );
        }
        catch (OperationCanceledException) when (operation.CancellationToken.IsCancellationRequested)
        {
            // #todo: follow the shared cancellation contract here so callers can tell a cancelled download from a failed one.
            return Fail("Distribution download was cancelled.");
        }
        finally
        {
            operation.Report(new(CanCancel: false, TotalBytes: 0));
        }
    }

    private sealed class DownloadReporter(DistributionOperation operation) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value) =>
            operation.Report(value.Retrying ? new(Note: value.RetryNote) : new(Percent: value.Percentage, TotalBytes: value.TotalBytes));
    }
}
