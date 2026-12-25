using System.Diagnostics;
using System.IO.Abstractions;
using System.Security.Cryptography;
using System.Text;
using WheelWizard.GitHub.Domain;
using WheelWizard.Shared.Downloads;
using WheelWizard.Shared.Processes;

namespace WheelWizard.AutoUpdating.Platforms;

public class WindowsUpdatePlatform(
    IFileSystem fileSystem,
    IDownloadService downloads,
    IApplicationProcess application,
    IProcessLauncher processes,
    IUpdatePresentation presentation
) : IUpdatePlatform
{
    public bool SupportsAutomaticUpdate => true;

    public GithubAsset? GetAssetForCurrentPlatform(GithubRelease release)
    {
        // Select the first asset ending with ".exe"
        return release.Assets.FirstOrDefault(asset => asset.BrowserDownloadUrl.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
    }

    public async Task<OperationResult> ExecuteUpdateAsync(
        string downloadUrl,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Where the player may change the launcher's folder there is nothing to ask.
            if (application.IsAdministrator || CanChangeOwnFolder())
                return await UpdateAsync(downloadUrl, progress, cancellationToken);

            if (!await presentation.ConfirmElevationAsync())
                return Fail(
                    $"The launcher can't replace itself in this folder without administrator rights:\n{OwnFolderPath}\n\n"
                        + "Your settings and packs are unchanged."
                );
            return await UpdateElevatedAsync(downloadUrl, progress, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new OperationError { Message = $"Failed to prepare application update: {ex.Message}", Exception = ex };
        }
    }

    private string? OwnFolderPath => fileSystem.Path.GetDirectoryName(application.ExecutablePath);

    private bool CanChangeOwnFolder()
    {
        if (OwnFolderPath is not { Length: > 0 } folder)
            return true;
        try
        {
            using var probe = fileSystem.FileStream.New(
                fileSystem.Path.Combine(folder, $"launcher-{Guid.NewGuid():N}.tmp"),
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 1,
                FileOptions.DeleteOnClose
            );
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (IOException)
        {
            // A full disk or the like, which administrator rights don't help with: the download says what it is.
            return true;
        }
    }

    /// <summary>
    /// Only the exchange of the program runs with administrator rights, never the launcher itself: with the password of another
    /// Windows account it would run as that one, without the player's settings, and ask for Dolphin and the game again.
    /// </summary>
    private async Task<OperationResult> UpdateElevatedAsync(
        string downloadUrl,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken
    )
    {
        if (application.ExecutablePath is not { } program)
            return Fail(t("message_warning.unable_update_wh_wz.extra.reason_location"));

        var workFolder = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), $"LuminousClassicLauncher-update-{Guid.NewGuid():N}");
        var started = false;
        try
        {
            fileSystem.Directory.CreateDirectory(workFolder);
            var newProgram = fileSystem.Path.Combine(workFolder, "new.exe");
            progress?.Report(new DownloadProgress(0, null));
            var download = await downloads.DownloadAsync(downloadUrl, newProgram, true, progress, cancellationToken);
            if (download.IsFailure)
                return download.Error;
            cancellationToken.ThrowIfCancellationRequested();
            if (!fileSystem.File.Exists(newProgram))
                return Fail("The downloaded update executable could not be found.");

            string hash;
            await using (var stream = fileSystem.File.OpenRead(newProgram))
                hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken));

            // Returns once Windows' question was answered; a No throws.
            var replace = PowerShell(ReplaceScript(program, newProgram, hash, workFolder));
            replace.UseShellExecute = true;
            replace.Verb = "runas";
            replace.WindowStyle = ProcessWindowStyle.Hidden;
            var asked = TryCatch(() => processes.Start(replace), "The update needs administrator rights, which were not given.");
            if (asked.IsFailure)
                return asked;

            started = true;
            var restart = PowerShell(RestartScript(program, workFolder));
            restart.UseShellExecute = false;
            restart.CreateNoWindow = true;
            var restarting = TryCatch(
                () => processes.Start(restart),
                "The launcher is updated as soon as you close it. Please start it again yourself."
            );
            if (restarting.IsFailure)
                return restarting;

            application.Exit(0);
            return Ok();
        }
        finally
        {
            if (!started && fileSystem.Directory.Exists(workFolder))
                fileSystem.Directory.Delete(workFolder, recursive: true);
        }
    }

    // The commands are handed over directly: a script file could be changed before it runs with administrator rights.
    private static ProcessStartInfo PowerShell(string script) =>
        new()
        {
            FileName = "powershell.exe",
            Arguments =
                "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand "
                + Convert.ToBase64String(Encoding.Unicode.GetBytes(script)),
        };

    /// <summary>Exchanges the program once this one has ended. Whatever fails, a working program stays in its place.</summary>
    private string ReplaceScript(string program, string newProgram, string hash, string workFolder) =>
        $$"""
            $ErrorActionPreference = 'Stop'
            $program = {{ShellQuoting.QuotePowerShellArgument(program)}}
            $next = $program + '_new'
            $previous = $program + '_old'
            try {
                Wait-Process -Id {{application.Id}} -Timeout 60 -ErrorAction SilentlyContinue
                Copy-Item -LiteralPath {{ShellQuoting.QuotePowerShellArgument(newProgram)}} -Destination $next -Force
                $sha = [Security.Cryptography.SHA256]::Create()
                $stream = [IO.File]::OpenRead($next)
                try { $hash = [BitConverter]::ToString($sha.ComputeHash($stream)) -replace '-' } finally { $stream.Dispose() }
                if ($hash -ne '{{hash}}') { throw 'The download was changed.' }
                if (Test-Path -LiteralPath $previous) { Remove-Item -LiteralPath $previous -Force }
                for ($try = 1; ; $try++) {
                    try { [IO.File]::Move($program, $previous); break }
                    catch { if ($try -ge 10) { throw }; Start-Sleep -Seconds 1 }
                }
                try { [IO.File]::Move($next, $program) }
                catch { [IO.File]::Move($previous, $program); throw }
                Remove-Item -LiteralPath $previous -Force -ErrorAction SilentlyContinue
            }
            finally {
                Remove-Item -LiteralPath $next -Force -ErrorAction SilentlyContinue
                Remove-Item -LiteralPath {{ShellQuoting.QuotePowerShellArgument(workFolder)}} -Recurse -Force -ErrorAction SilentlyContinue
            }
            """;

    /// <summary>Starts the launcher as the player again; the work folder is gone when the exchange is over.</summary>
    private static string RestartScript(string program, string workFolder) =>
        $$"""
            $work = {{ShellQuoting.QuotePowerShellArgument(workFolder)}}
            for ($i = 0; $i -lt 240 -and (Test-Path -LiteralPath $work); $i++) { Start-Sleep -Milliseconds 500 }
            Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
            Start-Process -FilePath {{ShellQuoting.QuotePowerShellArgument(program)}}
            """;

    private async Task<OperationResult> UpdateAsync(
        string downloadUrl,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken
    )
    {
        var currentExecutablePath = application.ExecutablePath;
        if (currentExecutablePath is null)
            return Fail(t("message_warning.unable_update_wh_wz.extra.reason_location"));

        var currentExecutableName = fileSystem.Path.GetFileNameWithoutExtension(currentExecutablePath);
        var currentFolder = fileSystem.Path.GetDirectoryName(currentExecutablePath);

        if (currentFolder is null)
            return Fail(t("message_warning.unable_update_wh_wz.extra.reason_location"));

        // Download new executable to a temporary file.
        var newFilePath = fileSystem.Path.Combine(currentFolder, currentExecutableName + "_new.exe");
        if (fileSystem.File.Exists(newFilePath))
            fileSystem.File.Delete(newFilePath);

        progress?.Report(new DownloadProgress(0, null));
        var downloadResult = await downloads.DownloadAsync(downloadUrl, newFilePath, true, progress, cancellationToken);
        if (downloadResult.IsFailure)
            return downloadResult.Error;
        cancellationToken.ThrowIfCancellationRequested();
        if (!fileSystem.File.Exists(newFilePath))
            return Fail("The downloaded update executable could not be found.");

        // Create and run the PowerShell script to perform the update.
        var scriptResult = CreateAndRunPowerShellScript(currentExecutablePath, newFilePath);
        if (scriptResult.IsFailure)
            return scriptResult;

        application.Exit(0);

        return Ok();
    }

    private OperationResult CreateAndRunPowerShellScript(string currentFilePath, string newFilePath)
    {
        // #todo: keep the old executable as a backup and restore it if replacing or starting the update fails.
        var currentFolder = fileSystem.Path.GetDirectoryName(currentFilePath);
        if (currentFolder is null)
            return Fail(t("message_warning.unable_update_wh_wz.extra.reason_location"));

        var scriptFilePath = fileSystem.Path.Combine(currentFolder, "update.ps1");
        var originalFileName = fileSystem.Path.GetFileName(currentFilePath);
        var newFileName = fileSystem.Path.GetFileName(newFilePath);

        // #todo: (#369) include the actual exception and target path in replacement errors so failed updates can be diagnosed.
        var scriptContent = $$"""

            Write-Output 'Starting update process...'

            # Wait for the original application to exit
            while (Get-Process -Name {{ShellQuoting.QuotePowerShellArgument(fileSystem.Path.GetFileNameWithoutExtension(originalFileName))}} -ErrorAction SilentlyContinue) {
                Write-Output 'Waiting for {{originalFileName}} to exit...'
                Start-Sleep -Seconds 1
            }

            Write-Output 'Deleting old executable...'
            $maxRetries = 5
            $retryCount = 0
            $deleted = $false

            while (-not $deleted -and $retryCount -lt $maxRetries) {
                try {
                    Remove-Item -Path {{ShellQuoting.QuotePowerShellArgument(fileSystem.Path.Combine(currentFolder, originalFileName))}} -Force -ErrorAction Stop
                    $deleted = $true
                }
                catch {
                    Write-Output 'Failed to delete {{originalFileName}}. Retrying in 2 seconds...'
                    Start-Sleep -Seconds 2
                    $retryCount++
                }
            }

            if (-not $deleted) {
                Write-Output 'Could not delete {{originalFileName}}. Update aborted.'
                pause
                exit 1
            }

            Write-Output 'Renaming new executable...'
            try {
                Rename-Item -Path {{ShellQuoting.QuotePowerShellArgument(fileSystem.Path.Combine(
                currentFolder,
                newFileName
            ))}} -NewName {{ShellQuoting.QuotePowerShellArgument(originalFileName)}} -ErrorAction Stop
            }
            catch {
                Write-Output 'Failed to rename {{newFileName}} to {{originalFileName}}. Update aborted.'
                pause
                exit 1
            }

            Write-Output 'Starting the updated application...'
            Start-Process -FilePath {{ShellQuoting.QuotePowerShellArgument(fileSystem.Path.Combine(currentFolder, originalFileName))}}

            Write-Output 'Cleaning up...'
            Remove-Item -Path {{ShellQuoting.QuotePowerShellArgument(scriptFilePath)}} -Force

            Write-Output 'Update completed successfully.'

            """;

        fileSystem.File.WriteAllText(scriptFilePath, scriptContent);

        var processStartInfo = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            ArgumentList = { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", scriptFilePath },
            CreateNoWindow = false,
            UseShellExecute = false,
            WorkingDirectory = currentFolder,
        };

        return TryCatch(() => processes.Start(processStartInfo), errorMessage: "Failed to execute the update script.");
    }
}
