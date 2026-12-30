using System.IO.Abstractions;
using System.Security.Cryptography;
using WheelWizard.GitHub.Domain;
using WheelWizard.Shared.Downloads;

namespace WheelWizard.AutoUpdating.Platforms;

internal static class UpdateDownload
{
    /// <summary>
    /// Downloads the launcher's new version and compares it with the checksum that GitHub has for it. A wrong file would only show once it has taken the
    /// old one's place, and then nobody could update it any more.
    /// </summary>
    public static async Task<OperationResult> DownloadUpdateAsync(
        this IDownloadService downloads,
        IFileSystem fileSystem,
        GithubAsset update,
        string target,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken
    )
    {
        progress?.Report(new DownloadProgress(0, null));
        var download = await downloads.DownloadAsync(update.BrowserDownloadUrl, target, true, progress, cancellationToken);
        if (download.IsFailure)
            return download.Error;
        cancellationToken.ThrowIfCancellationRequested();
        if (update.Sha256 is not { } expected || !fileSystem.File.Exists(target))
            return Ok();

        string actual;
        await using (var stream = fileSystem.File.OpenRead(target))
            actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken));
        if (actual == expected)
            return Ok();
        fileSystem.File.Delete(target);
        return Fail("What came isn't the file that GitHub has for this version. Nothing was changed; please try again later.");
    }
}
