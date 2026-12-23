using System.Diagnostics;
using System.IO.Abstractions;
using Microsoft.Extensions.Logging;
using WheelWizard.ApplicationLifecycle.Logging;
using WheelWizard.Shared.IO;
using WheelWizard.Shared.Platform;
using WheelWizard.Shared.Processes;

namespace WheelWizard.ApplicationData.Placement;

public sealed class LauncherPlacement(
    IFileSystem fileSystem,
    IRuntimeEnvironment environment,
    IApplicationProcess application,
    IProcessLauncher processes,
    IApplicationDataLocation applicationData,
    IDirectoryTransferService transfer,
    ApplicationDataOperationGate operationGate,
    IApplicationLogFiles logFiles,
    ILauncherShortcuts shortcuts,
    ILogger<LauncherPlacement> logger
) : ILauncherPlacement
{
    private const string FolderName = ApplicationDataDirectories.FolderName;
    private const string ConfigFileName = "config.json";

    private const string PortableNote = """
        This file makes the Luminous & Classic Launcher portable: everything it needs is in this folder.
        You can move the folder or put it on a USB stick. Keep this file next to the program.
        """;

    private string ProgramName => environment.IsWindows ? FolderName + ".exe" : FolderName;

    private string? OwnFolderPath =>
        application.ExecutablePath is { } program ? fileSystem.Path.GetDirectoryName(fileSystem.Path.NormalizePath(program)) : null;

    public bool CanMakeDesktopShortcut => environment.IsWindows;

    // On a Mac the app is installed by dragging it to Applications, and a Flatpak has its place already. A program that a
    // Store app started has a registry and an AppData of its own: what it installs is not there for the next start.
    public bool CanChoose =>
        (environment.IsWindows || environment.IsLinux)
        && !environment.IsFlatpakSandboxed(fileSystem)
        && application is { IsSingleFile: true, IsStoreAppChild: false }
        && OwnFolderPath is not null
        && !IsPlaced;

    public bool IsPlaced =>
        applicationData.PortableFolderPath is not null
        || applicationData.IsCustom
            && OwnFolderPath is { } folder
            && fileSystem.Path.PathsEqual(applicationData.DirectoryPath, ApplicationDataDirectories.DataFolderNextTo(fileSystem, folder));

    public string SuggestFolder(LauncherPlacementMode mode)
    {
        if (mode == LauncherPlacementMode.Portable)
            return FolderFor(OwnFolderPath ?? application.WorkingDirectory);

        var programs = environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return environment.IsWindows
            ? fileSystem.Path.Combine(programs, "Programs", FolderName)
            : fileSystem.Path.Combine(programs, FolderName);
    }

    public string FolderFor(string picked)
    {
        var folder = fileSystem.Path.NormalizePath(picked);
        return !fileSystem.Path.IsRootDirectory(folder) && IsFree(folder) ? folder : fileSystem.Path.Combine(folder, FolderName);
    }

    public bool CopiesProgramTo(string folder) => OwnFolderPath is not { } own || !fileSystem.Path.PathsEqual(own, folder);

    public OperationResult Check(string folder)
    {
        try
        {
            var normalized = fileSystem.Path.NormalizePath(folder);
            if (IsProtected(normalized))
                return Fail(t("onboarding.place_error.protected"));
            if (
                fileSystem.Path.PathsEqual(normalized, applicationData.DirectoryPath)
                || fileSystem.Path.IsDescendantPath(normalized, applicationData.DirectoryPath)
            )
                return Fail(t("onboarding.place_error.own_data"));
            return IsFree(normalized) ? Ok() : Fail(t("onboarding.place_error.not_empty"));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return Fail(t("onboarding.place_error.no_access"));
        }
    }

    public async Task<OperationResult<PlacedLauncher>> PlaceAsync(LauncherPlacementMode mode, string folder, bool desktopShortcut)
    {
        var check = Check(folder);
        if (check.IsFailure)
            return check.Error;
        using var operation = operationGate.TryEnter();
        if (operation is null)
            return Fail(t("message_error.data_folder_move.busy"));
        return await Task.Run(() => Place(mode, fileSystem.Path.NormalizePath(folder), desktopShortcut));
    }

    public OperationResult Restart(PlacedLauncher placed)
    {
        var start = new ProcessStartInfo(placed.ProgramPath)
        {
            UseShellExecute = false,
            WorkingDirectory = fileSystem.Path.GetDirectoryName(placed.ProgramPath)!,
        };
        // Would send the new program back to this one's folder.
        start.Environment.Remove("LCL_BASEDIR");
        return TryCatch(
            () =>
            {
                processes.Start(start);
                application.Exit(0);
            },
            errorMessage: t("onboarding.place_error.not_started", new { path = placed.ProgramPath })
        );
    }

    private OperationResult<PlacedLauncher> Place(LauncherPlacementMode mode, string folder, bool desktopShortcut)
    {
        var undo = new Stack<Action>();
        IDisposable? pausedLogs = null;
        try
        {
            if (!fileSystem.Directory.Exists(folder))
            {
                fileSystem.Directory.CreateDirectory(folder);
                undo.Push(() => fileSystem.Directory.Delete(folder, recursive: false));
            }

            var program = CopiesProgramTo(folder) ? CopyProgram(folder, undo) : application.ExecutablePath!;
            var data = ApplicationDataDirectories.DataFolderNextTo(fileSystem, folder);
            var marker = fileSystem.Path.Combine(folder, ApplicationDataDirectories.PortableMarkerName);
            if (mode == LauncherPlacementMode.Portable && !fileSystem.File.Exists(marker))
            {
                fileSystem.File.WriteAllText(marker, PortableNote);
                undo.Push(() => fileSystem.File.Delete(marker));
            }
            else if (mode == LauncherPlacementMode.Installed)
            {
                // Left by a portable copy that was in this folder before; the program would stay portable.
                fileSystem.File.Delete(marker);
            }

            if (!fileSystem.Directory.Exists(data))
                undo.Push(() => DeleteUnfinishedCopy(data));

            logger.LogInformation("The launcher gets its place: {Mode} in {Folder}", mode, folder);
            // The log files are moved too. They stay closed after that: this program ends now, and must not make its old folder again.
            pausedLogs = logFiles.Pause();
            var moved = mode == LauncherPlacementMode.Portable ? MovePortableData(data) : MoveInstalledData(data);
            if (moved.IsFailure)
            {
                Undo(undo);
                pausedLogs.Dispose();
                logger.LogError("The launcher's data could not be put into {Folder}: {Message}", data, moved.Error.Message);
                return moved.Error;
            }
            undo.Clear();

            if (mode == LauncherPlacementMode.Portable)
                return new PlacedLauncher(program, null);

            var made = shortcuts.Create(program, desktopShortcut);
            return new PlacedLauncher(program, made.IsFailure ? made.Error.Message : null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Undo(undo);
            pausedLogs?.Dispose();
            logger.LogError(exception, "The launcher could not be put into {Folder}", folder);
            return new OperationError
            {
                Message =
                    exception is IOException full && DriveExtensions.IsDiskFull(full)
                        ? DriveExtensions.DiskFull().Message
                        : t("onboarding.place_error.no_access"),
                Exception = exception,
            };
        }
    }

    /// <summary>Copies only the contents: Windows' "downloaded from the internet" note would ask about the program a second time.</summary>
    private string CopyProgram(string folder, Stack<Action> undo)
    {
        var program = fileSystem.Path.Combine(folder, ProgramName);
        var unfinished = program + "_new";
        var isNew = !fileSystem.File.Exists(program);
        try
        {
            using (var source = fileSystem.FileStream.New(application.ExecutablePath!, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var target = fileSystem.File.Create(unfinished))
                source.CopyTo(target);
            if (!environment.IsWindows)
                MakeExecutable(unfinished);
            fileSystem.File.Move(unfinished, program, overwrite: true);
        }
        catch
        {
            fileSystem.File.Delete(unfinished);
            throw;
        }

        if (isNew)
            undo.Push(() => fileSystem.File.Delete(program));
        return program;
    }

    private void MakeExecutable(string program)
    {
        if (!OperatingSystem.IsWindows())
            fileSystem.File.SetUnixFileMode(
                program,
                UnixFileMode.UserRead
                    | UnixFileMode.UserWrite
                    | UnixFileMode.UserExecute
                    | UnixFileMode.GroupRead
                    | UnixFileMode.GroupExecute
                    | UnixFileMode.OtherRead
                    | UnixFileMode.OtherExecute
            );
    }

    private OperationResult MoveInstalledData(string data)
    {
        string error;
        if (HasLauncherData(data) || IsCurrentData(data))
            return applicationData.TryUseExisting(data, out error) ? Ok() : Fail(error);
        if (!applicationData.TryMove(data, out error, out _))
            return Fail(error);
        if (!string.IsNullOrEmpty(error))
            logger.LogWarning("Moving the launcher's data: {Message}", error);
        return Ok();
    }

    // The registry must not hear of a portable copy.
    private OperationResult MovePortableData(string data)
    {
        if (!HasLauncherData(data) && !IsCurrentData(data) && fileSystem.Directory.Exists(applicationData.DirectoryPath))
        {
            var result = transfer.MoveContents(applicationData.DirectoryPath, data);
            if (result.Outcome is DirectoryMoveOutcome.CopyFailed or DirectoryMoveOutcome.VerificationFailed)
                return Fail(result.ErrorMessage ?? t("onboarding.place_error.no_access"));
        }

        // It still names the folder of an install that was deleted.
        if (applicationData.IsCustom && !applicationData.TryUseExisting(applicationData.DefaultDirectoryPath, out var error))
            logger.LogWarning("The earlier data folder stays saved: {Message}", error);
        return Ok();
    }

    // Only until the data has moved: the files are still complete in the old folder then.
    private void DeleteUnfinishedCopy(string data)
    {
        if (fileSystem.Directory.Exists(data))
            fileSystem.Directory.Delete(data, recursive: true);
    }

    private void Undo(Stack<Action> undo)
    {
        while (undo.TryPop(out var step))
        {
            try
            {
                step();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                logger.LogDebug(exception, "Something stays behind after the launcher could not be placed");
            }
        }
    }

    private bool IsCurrentData(string data) => fileSystem.Path.PathsEqual(data, applicationData.DirectoryPath);

    private bool HasLauncherData(string data) => fileSystem.File.Exists(fileSystem.Path.Combine(data, ConfigFileName));

    /// <summary>Not there yet, empty, only this program, or an earlier place of the launcher.</summary>
    private bool IsFree(string folder)
    {
        if (fileSystem.File.Exists(folder))
            return false;
        var data = ApplicationDataDirectories.DataFolderNextTo(fileSystem, folder);
        if (!fileSystem.Directory.Exists(folder) || HasLauncherData(data) || IsCurrentData(data))
            return true;
        var own = application.ExecutablePath;
        return fileSystem
            .Directory.EnumerateFileSystemEntries(folder)
            .All(entry => own is not null && fileSystem.Path.PathsEqual(entry, own));
    }

    /// <summary>Folders where only an administrator may write: Dolphin and the launcher's own updates would fail there.</summary>
    private bool IsProtected(string folder)
    {
        if (!environment.IsWindows)
            return false;
        Environment.SpecialFolder[] ownedByWindows =
        [
            Environment.SpecialFolder.ProgramFiles,
            Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.Windows,
        ];
        return ownedByWindows
            .Select(environment.GetFolderPath)
            .Where(path => !string.IsNullOrEmpty(path))
            .Any(path => fileSystem.Path.PathsEqual(folder, path) || fileSystem.Path.IsDescendantPath(folder, path));
    }
}
