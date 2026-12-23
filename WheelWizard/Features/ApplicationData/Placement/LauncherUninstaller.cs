using System.Diagnostics;
using System.IO.Abstractions;
using Microsoft.Extensions.Logging;
using WheelWizard.ApplicationLifecycle.Logging;
using WheelWizard.AutoUpdating;
using WheelWizard.Shared.IO;
using WheelWizard.Shared.Platform;
using WheelWizard.Shared.Processes;

namespace WheelWizard.ApplicationData.Placement;

/// <param name="LeftBehind">The data folder, when it was meant to be deleted but not all of it could be.</param>
public sealed record UninstalledLauncher(string? LeftBehind);

/// <summary>Takes an installed launcher off this PC. Windows starts it for that from its list of installed apps.</summary>
public interface ILauncherUninstaller
{
    /// <summary>This program is the one in Windows' list.</summary>
    bool CanUninstall { get; }

    /// <summary>Brings the entry's version and size up to date, after an update or when a pack was installed.</summary>
    void RefreshEntry();

    /// <summary>How much <see cref="UninstallAsync"/> deletes with the data.</summary>
    long MeasureData();

    /// <param name="deleteData">The packs, saves and settings too. Otherwise the launcher uses them when it is installed there again.</param>
    Task<OperationResult<UninstalledLauncher>> UninstallAsync(bool deleteData);

    /// <summary>Ends this program and has it deleted, which it cannot do itself while it runs.</summary>
    OperationResult Finish(bool deleteData);
}

public sealed class LauncherUninstaller(
    IFileSystem fileSystem,
    IRuntimeEnvironment environment,
    IApplicationProcess application,
    IProcessLauncher processes,
    IApplicationDataLocation applicationData,
    ApplicationDataOperationGate operationGate,
    IApplicationLogFiles logFiles,
    ILauncherPlacement placement,
    ILauncherShortcuts shortcuts,
    IInstalledAppEntry entry,
    IBundleExtractionCleanupService extraction,
    ILogger<LauncherUninstaller> logger
) : ILauncherUninstaller
{
    public bool CanUninstall =>
        environment.IsWindows
        && applicationData.PortableFolderPath is null
        && application.ExecutablePath is { } own
        && entry.ProgramPath is { } installed
        && fileSystem.Path.PathsEqual(own, installed);

    public void RefreshEntry()
    {
        try
        {
            if (application.ExecutablePath is not { } program || !(placement is { IsPlaced: true, CanMakePortable: true } || CanUninstall))
                return;
            if (entry.Write(program, fileSystem.FileInfo.New(program).Length + MeasureData()) is { IsFailure: true } failed)
                logger.LogWarning("The list of installed apps could not be updated: {Message}", failed.Error.Message);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            logger.LogWarning(exception, "The list of installed apps could not be updated");
        }
    }

    public long MeasureData() => fileSystem.MeasureFolder(applicationData.DirectoryPath);

    public async Task<OperationResult<UninstalledLauncher>> UninstallAsync(bool deleteData)
    {
        if (!CanUninstall)
            return Fail(t("uninstall.other_open"));
        // A game that runs has the packs' files open.
        if (deleteData && placement.IsGameRunning)
            return Fail(t("portable.close_game"));
        using var operation = operationGate.TryEnter();
        if (operation is null)
            return Fail(t("message_error.data_folder_move.busy"));
        return await Task.Run<OperationResult<UninstalledLauncher>>(() => Uninstall(deleteData));
    }

    private UninstalledLauncher Uninstall(bool deleteData)
    {
        var data = applicationData.DirectoryPath;
        logger.LogInformation("The launcher is uninstalled, {Kept}", deleteData ? "with its data" : $"its data stays in {data}");
        // They stay closed: this program ends now, and must not make its folder again.
        logFiles.Pause();
        string? leftBehind = null;
        if (deleteData && !TryDeleteFolder(data))
            leftBehind = data;
        shortcuts.Remove();
        entry.Remove();
        // Otherwise a launcher that is downloaded later would take the folder without asking where it belongs.
        applicationData.TryUseExisting(data, out _, remember: false);
        return new UninstalledLauncher(leftBehind);
    }

    public OperationResult Finish(bool deleteData)
    {
        var program = application.ExecutablePath!;
        var folder = fileSystem.Path.GetDirectoryName(program)!;
        List<string> script =
        [
            $"foreach ($i in 1..150) {{ try {{ [IO.File]::Delete({Quote(program)}); break }} catch {{ Start-Sleep -Milliseconds 200 }} }}",
        ];
        // The libraries it unpacked for itself, and what it may still have written.
        if (extraction.CurrentExtractionDirectory is { } libraries)
            script.Add(Delete(libraries, everything: true));
        if (deleteData)
            script.Add(Delete(applicationData.DirectoryPath, everything: true));
        script.Add(Delete(folder, everything: false));
        var start = new ProcessStartInfo("powershell.exe")
        {
            ArgumentList = { "-NoProfile", "-NonInteractive", "-Command", string.Join("; ", script) },
            UseShellExecute = false,
            CreateNoWindow = true,
            // A folder that a program works in can't be deleted.
            WorkingDirectory = fileSystem.Path.GetTempPath(),
        };
        return TryCatch(
            () =>
            {
                processes.Start(start);
                application.Exit(0);
            },
            errorMessage: t("uninstall.program_stays", new { path = program })
        );
    }

    private static string Delete(string folder, bool everything) =>
        $"try {{ [IO.Directory]::Delete({Quote(folder)}, ${(everything ? "true" : "false")}) }} catch {{ }}";

    private static string Quote(string path) => ShellQuoting.QuotePowerShellArgument(path);

    private bool TryDeleteFolder(string folder)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (fileSystem.Directory.Exists(folder))
                    fileSystem.Directory.Delete(folder, recursive: true);
                return true;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (attempt >= 5)
                    return false;
                AllowDeleting(folder);
                Thread.Sleep(200);
            }
        }
    }

    // Windows doesn't delete a file that is marked read-only.
    private void AllowDeleting(string folder)
    {
        try
        {
            foreach (var file in fileSystem.EnumerateOwnFiles(folder))
                if (fileSystem.File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly))
                    fileSystem.File.SetAttributes(file, FileAttributes.Normal);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The next attempt shows whether it mattered.
        }
    }
}
