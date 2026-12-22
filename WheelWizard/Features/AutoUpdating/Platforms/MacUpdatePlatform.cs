using System.Diagnostics;
using System.IO.Abstractions;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using WheelWizard.GitHub.Domain;
using WheelWizard.Shared.Downloads;
using WheelWizard.Shared.Platform;
using WheelWizard.Shared.Processes;

namespace WheelWizard.AutoUpdating.Platforms;

/// <summary>
/// Replaces the installed app with the one in the release's disk image. The new app is copied next to the old one and
/// checked first; only then both are renamed, so a failed update leaves the old version where it was.
/// </summary>
public sealed class MacUpdatePlatform(
    IFileSystem fileSystem,
    IDownloadService downloads,
    IApplicationProcess application,
    IProcessLauncher processes,
    IUnixProcessService tools,
    IRuntimeEnvironment environment,
    ILogger<MacUpdatePlatform> logger
) : IUpdatePlatform
{
    /// <summary>The app's name in the disk image; the installed copy may have been renamed.</summary>
    public const string AppName = "Luminous & Classic Launcher.app";

    // Next to the app, so that renaming never has to cross from one disk to another.
    public const string WorkFolderName = ".LuminousClassicLauncher-update";

    // The old copy's files stay in use until it is gone, and the new one would only hand over to it.
    private static readonly string RestartScript = """
        tries=0
        while kill -0 "$1" 2>/dev/null && [ "$tries" -lt 150 ]; do
            sleep 0.2
            tries=$((tries + 1))
        done
        open "$2"
        rm -rf "$3"
        """.ReplaceLineEndings("\n");

    public bool SupportsAutomaticUpdate => true;

    public GithubAsset? GetAssetForCurrentPlatform(GithubRelease release)
    {
        // By the Mac and not by this copy: an Intel version on Apple silicon moves on to the right one.
        var name =
            environment.OSArchitecture == Architecture.Arm64
                ? "LuminousClassicLauncher_macOS_arm64.dmg"
                : "LuminousClassicLauncher_macOS_Intel.dmg";
        return release.Assets.FirstOrDefault(asset => asset.BrowserDownloadUrl.EndsWith("/" + name, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<OperationResult> ExecuteUpdateAsync(
        string downloadUrl,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        string? workFolder = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (FindInstalledApp() is not { } app)
                return Fail(t("message_warning.unable_update_wh_wz.extra.reason_location"));

            var folder = fileSystem.Path.GetDirectoryName(app)!;
            workFolder = fileSystem.Path.Combine(folder, WorkFolderName);
            if (!TryPrepareWorkFolder(workFolder))
                // Started inside the disk image, from Downloads (macOS then runs a read-only copy), or by an account
                // that may not change the Applications folder.
                return Fail(
                    $"The launcher can't replace itself in this folder:\n{folder}\n\n"
                        + "Close it, move it to the Applications folder with the Finder, open it from there and update again."
                );

            var image = fileSystem.Path.Combine(workFolder, "update.dmg");
            progress?.Report(new DownloadProgress(0, null));
            var download = await downloads.DownloadAsync(downloadUrl, image, true, progress, cancellationToken);
            if (download.IsFailure)
                return download.Error;
            cancellationToken.ThrowIfCancellationRequested();

            var newApp = fileSystem.Path.Combine(workFolder, AppName);
            var copy = await Task.Run(() => CopyAppFromImage(image, newApp), cancellationToken);
            if (copy.IsFailure)
                return copy;
            cancellationToken.ThrowIfCancellationRequested();

            var oldApp = fileSystem.Path.Combine(workFolder, "previous.app");
            var swap = Swap(app, newApp, oldApp);
            if (swap.IsFailure)
                return swap;

            var restart = TryCatch(() => StartRestartScript(app, workFolder), "The updated launcher could not be started.");
            if (restart.IsFailure)
            {
                Swap(app, oldApp, newApp);
                return restart;
            }

            // The script removes it once this copy is gone.
            workFolder = null;
            application.Exit(0);
            return Ok();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new OperationError { Message = $"Failed to prepare application update: {ex.Message}", Exception = ex };
        }
        finally
        {
            if (workFolder is not null)
                TryDelete(workFolder);
        }
    }

    /// <summary>The .app folder this copy runs from: &lt;name&gt;.app/Contents/MacOS/&lt;executable&gt;.</summary>
    private string? FindInstalledApp()
    {
        var executableFolder = fileSystem.Path.GetDirectoryName(application.ExecutablePath);
        var app = fileSystem.Path.GetDirectoryName(fileSystem.Path.GetDirectoryName(executableFolder));
        return app is not null && app.EndsWith(".app", StringComparison.OrdinalIgnoreCase) ? app : null;
    }

    private bool TryPrepareWorkFolder(string workFolder)
    {
        try
        {
            // Left behind when an earlier update was interrupted.
            if (fileSystem.Directory.Exists(workFolder))
                fileSystem.Directory.Delete(workFolder, recursive: true);
            fileSystem.Directory.CreateDirectory(workFolder);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "The launcher's folder can't be written to");
            return false;
        }
    }

    private OperationResult CopyAppFromImage(string image, string newApp)
    {
        var mountPoint = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), $"lcl-update-{Guid.NewGuid():N}");
        fileSystem.Directory.CreateDirectory(mountPoint);
        try
        {
            var attach = Run(
                "The downloaded disk image could not be opened.",
                "hdiutil",
                ["attach", "-nobrowse", "-readonly", "-noautoopen", "-mountpoint", mountPoint, image]
            );
            if (attach.IsFailure)
                return attach;

            try
            {
                var source = fileSystem.Path.Combine(mountPoint, AppName);
                if (!fileSystem.Directory.Exists(source))
                    return Fail("The downloaded disk image does not contain the launcher.");
                var copy = Run("The new launcher could not be copied.", "ditto", [source, newApp]);
                // macOS refuses to start a damaged app, so find that out while the old one is still in place.
                return copy.IsFailure
                    ? copy
                    : Run("The downloaded launcher is damaged.", "codesign", ["--verify", "--deep", "--strict", newApp]);
            }
            finally
            {
                Run("The disk image could not be closed.", "hdiutil", ["detach", mountPoint, "-force"]);
            }
        }
        finally
        {
            TryDelete(mountPoint);
        }
    }

    private OperationResult Run(string failureMessage, string tool, string[] arguments)
    {
        var result = tools.Run(tool, arguments, out _, out var error);
        if (result.IsSuccess && result.Value == 0)
            return Ok();
        logger.LogError("{Tool} {Arguments} failed: {Error}", tool, string.Join(' ', arguments), error);
        return Fail($"{failureMessage} {error}".Trim());
    }

    /// <summary>Puts <paramref name="replacement"/> in the app's place and the app at <paramref name="previous"/>, or changes nothing.</summary>
    private OperationResult Swap(string app, string replacement, string previous)
    {
        try
        {
            fileSystem.Directory.Move(app, previous);
            try
            {
                fileSystem.Directory.Move(replacement, app);
                return Ok();
            }
            catch
            {
                fileSystem.Directory.Move(previous, app);
                throw;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogError(exception, "The installed launcher could not be replaced");
            return Fail(
                "macOS did not let the launcher replace itself. Download the new version from its GitHub releases page and drag it to the Applications folder."
                    + $"\n\n{exception.Message}"
            );
        }
    }

    private void StartRestartScript(string app, string workFolder) =>
        processes.Start(
            new ProcessStartInfo
            {
                FileName = "/bin/sh",
                ArgumentList = { "-c", RestartScript, "sh", application.Id.ToString(), app, workFolder },
                UseShellExecute = false,
                // Not the folder this copy started in: that one is about to be deleted.
                WorkingDirectory = "/",
            }
        );

    private void TryDelete(string folder)
    {
        try
        {
            if (fileSystem.Directory.Exists(folder))
                fileSystem.Directory.Delete(folder, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Could not remove {Folder}", folder);
        }
    }
}
