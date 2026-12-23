using System.Diagnostics;
using System.IO.Abstractions;
using System.Security;
using Microsoft.Extensions.Logging;
using WheelWizard.ApplicationLifecycle.Logging;
using WheelWizard.Settings;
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
    IInstalledDataLocation installedData,
    IDirectoryTransferService transfer,
    ApplicationDataOperationGate operationGate,
    ISettingsManager settings,
    IApplicationLogFiles logFiles,
    ILauncherShortcuts shortcuts,
    IInstalledAppEntry entry,
    IPortablePaths paths,
    ILogger<LauncherPlacement> logger
) : ILauncherPlacement
{
    private const string FolderName = ApplicationDataDirectories.FolderName;
    private const string ConfigFileName = "config.json";
    private const string ReplacedProgramVariable = "LCL_REPLACED_PROGRAM";

    // Dolphin and the packs' native programs. On Linux "dolphin" is KDE's file manager.
    private string[] GameProcesses => environment.IsLinux ? ["dolphin-emu"] : ["Dolphin", "dolphin-emu", "LuminousRedux", "CTGPClassic"];

    private const string PortableNote = """
        This file makes the Luminous & Classic Launcher portable: everything it needs is in this folder.
        You can move the folder or put it on a USB stick. Keep this file next to the program.
        """;

    private string ProgramName => environment.IsWindows ? FolderName + ".exe" : FolderName;

    private string? OwnFolderPath =>
        application.ExecutablePath is { } program ? fileSystem.Path.GetDirectoryName(fileSystem.Path.NormalizePath(program)) : null;

    public bool CanMakeDesktopShortcut => environment.IsWindows;

    public bool HasShortcuts => shortcuts.Exist;

    // On a Mac the app is installed by dragging it to Applications, and a Flatpak has its place already. A program that a
    // Store app started has a registry and an AppData of its own: what it installs is not there for the next start.
    private bool CanBePlaced =>
        (environment.IsWindows || environment.IsLinux)
        && !environment.IsFlatpakSandboxed(fileSystem)
        && application is { IsSingleFile: true, IsStoreAppChild: false }
        && OwnFolderPath is not null;

    public bool CanChoose => CanBePlaced && !IsPlaced;

    public bool CanMakePortable => CanBePlaced && applicationData.PortableFolderPath is null;

    public bool CanInstall => CanBePlaced && applicationData.PortableFolderPath is not null;

    public bool IsGameRunning => GameProcesses.Any(name => processes.GetProcessIds(name).Count > 0);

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

    public bool MovesDataTo(string folder)
    {
        var data = ApplicationDataDirectories.DataFolderNextTo(fileSystem, folder);
        return !IsCurrentData(data) && !HasLauncherData(data);
    }

    public OperationResult Check(LauncherPlacementMode mode, string folder)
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
            // It would lose its data folder to this one.
            if (
                mode == LauncherPlacementMode.Installed
                && applicationData.PortableFolderPath is not null
                && installedData.FindInUse() is { } other
                && !IsCurrentData(other)
            )
                return Fail(t("onboarding.place_error.other_launcher", new { path = FolderDisplay.Breakable(other) }));
            return IsFree(normalized) ? Ok() : Fail(t("onboarding.place_error.not_empty"));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return Fail(t("onboarding.place_error.no_access"));
        }
    }

    public async Task<OperationResult<PlacedLauncher>> PlaceAsync(
        LauncherPlacementMode mode,
        string folder,
        bool desktopShortcut,
        IProgress<double>? progress = null
    )
    {
        var check = Check(mode, folder);
        if (check.IsFailure)
            return check.Error;
        // A game that runs has the packs' files open.
        if (IsInUse && IsGameRunning)
            return Fail(t("portable.close_game"));
        using var operation = operationGate.TryEnter();
        if (operation is null)
            return Fail(t("message_error.data_folder_move.busy"));
        return await Task.Run(() => Place(mode, fileSystem.Path.NormalizePath(folder), desktopShortcut, progress));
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
        if (placed.ReplacedProgramPath is { } replaced)
            start.Environment[ReplacedProgramVariable] = replaced;
        return TryCatch(
            () =>
            {
                processes.Start(start);
                application.Exit(0);
            },
            errorMessage: t("onboarding.place_error.not_started", new { path = placed.ProgramPath })
        );
    }

    public void RemoveReplacedProgram()
    {
        var program = Environment.GetEnvironmentVariable(ReplacedProgramVariable);
        // Not for the programs this one starts.
        Environment.SetEnvironmentVariable(ReplacedProgramVariable, null);
        // A browser may have named the portable one "LuminousClassicLauncher (1).exe".
        if (
            string.IsNullOrEmpty(program)
            || !IsPlaced
            || !fileSystem.Path.GetFileName(program).StartsWith(FolderName, StringComparison.OrdinalIgnoreCase)
        )
            return;
        var folder = fileSystem.Path.GetDirectoryName(program)!;
        if (OwnFolderPath is not { } own || fileSystem.Path.PathsEqual(own, folder))
            return;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                fileSystem.File.Delete(program);
                if (fileSystem.Directory.Exists(folder) && fileSystem.IsDirectoryEmpty(folder))
                    fileSystem.Directory.Delete(folder, recursive: false);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Windows needs a moment after a program has ended.
                if (attempt < 10)
                {
                    Thread.Sleep(200);
                    continue;
                }
                logger.LogWarning(exception, "The earlier program stays in {Folder}", folder);
                return;
            }
        }
    }

    private OperationResult<PlacedLauncher> Place(
        LauncherPlacementMode mode,
        string folder,
        bool desktopShortcut,
        IProgress<double>? progress
    )
    {
        var undo = new Stack<Action>();
        IDisposable? pausedLogs = null;
        var earlierPortableFolder = applicationData.PortableFolderPath;
        var replaced = FindReplacedProgram(mode, folder);
        try
        {
            if (!fileSystem.Directory.Exists(folder))
            {
                fileSystem.Directory.CreateDirectory(folder);
                undo.Push(() => fileSystem.Directory.Delete(folder, recursive: false));
            }

            var program = CopiesProgramTo(folder) ? CopyProgram(folder, undo) : application.ExecutablePath!;
            var data =
                mode == LauncherPlacementMode.Portable
                    ? ApplicationDataDirectories.DataFolderNextTo(fileSystem, folder)
                    : ApplicationDataDirectories.InstalledDataFolder(fileSystem, folder);
            var marker = fileSystem.Path.Combine(folder, ApplicationDataDirectories.PortableMarkerName);
            var unfinishedMarker = marker + "_new";
            if (mode == LauncherPlacementMode.Portable)
            {
                // It only counts once the data is there: moving that can take minutes, and may be cut off.
                fileSystem.File.WriteAllText(unfinishedMarker, PortableNote);
                undo.Push(() => fileSystem.File.Delete(unfinishedMarker));
            }

            logger.LogInformation("The launcher gets its place: {Mode} in {Folder}", mode, folder);
            // The log files are moved too. They stay closed after that: this program ends now, and must not make its old folder again.
            pausedLogs = logFiles.Pause();
            var earlierData = applicationData.DirectoryPath;
            if (mode == LauncherPlacementMode.Installed)
                RenameEarlierData(folder, data, undo);
            if (!fileSystem.Directory.Exists(data))
                undo.Push(() => DeleteUnfinishedCopy(data));
            if (mode == LauncherPlacementMode.Installed && earlierPortableFolder is not null)
            {
                // Saved before anything moves, so that data is never in a folder that nothing leads to.
                var saved = installedData.Saved;
                installedData.Save(data);
                undo.Push(() => installedData.Save(saved));
            }

            string? leftBehind = null;
            var moved =
                mode == LauncherPlacementMode.Portable || earlierPortableFolder is not null
                    ? MoveData(data, progress, out leftBehind)
                    : MoveInstalledData(data, progress);
            if (moved.IsFailure)
            {
                Undo(undo);
                pausedLogs.Dispose();
                logger.LogError("The launcher's data could not be put into {Folder}: {Message}", data, moved.Error.Message);
                return moved.Error;
            }
            undo.Clear();
            if (!IsInUse && !fileSystem.Path.PathsEqual(earlierData, data))
                DeleteFirstStart(earlierData);

            if (mode == LauncherPlacementMode.Portable)
            {
                fileSystem.File.Move(unfinishedMarker, marker, overwrite: true);
                ForgetDataFolder(data);
                paths.Follow(earlierData, data);
                // They would open a launcher without its data.
                if (shortcuts.Remove() is { IsFailure: true } kept)
                    logger.LogWarning("The shortcuts of the installed launcher stay: {Message}", kept.Error.Message);
                if (entry.Remove() is { IsFailure: true } listed)
                    logger.LogWarning("The launcher stays in the list of installed apps: {Message}", listed.Error.Message);
                return new PlacedLauncher(program, null) { LeftBehind = leftBehind, ReplacedProgramPath = replaced };
            }

            // With the file next to it, a program is portable.
            DeleteMarker(marker);
            if (earlierPortableFolder is not null)
            {
                DeleteMarker(fileSystem.Path.Combine(earlierPortableFolder, ApplicationDataDirectories.PortableMarkerName));
                ForgetDataFolder(data);
                paths.Follow(earlierData, data);
            }
            var made = shortcuts.Create(program, desktopShortcut);
            var size = fileSystem.FileInfo.New(program).Length + fileSystem.MeasureFolder(data);
            if (entry.Write(program, size) is { IsFailure: true } unlisted)
                logger.LogWarning("The launcher is not in the list of installed apps: {Message}", unlisted.Error.Message);
            return new PlacedLauncher(program, made.IsFailure ? made.Error.Message : null)
            {
                LeftBehind = leftBehind,
                ReplacedProgramPath = replaced,
            };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SecurityException)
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

    /// <summary>The program that has no use anymore once everything is in <paramref name="folder"/>.</summary>
    private string? FindReplacedProgram(LauncherPlacementMode mode, string folder)
    {
        var program =
            mode == LauncherPlacementMode.Installed && applicationData.PortableFolderPath is null ? null
            : IsPlaced ? application.ExecutablePath
            // Started from another file, but with the installed one's data.
            : entry.ProgramPath;
        return
            program is not null
            && fileSystem.File.Exists(program)
            && !fileSystem.Path.PathsEqual(fileSystem.Path.GetDirectoryName(program)!, folder)
            ? program
            : null;
    }

    /// <summary>A portable copy made before there was a choice has its data under another name, which only counts next to its file.</summary>
    private void RenameEarlierData(string folder, string data, Stack<Action> undo)
    {
        var earlier = ApplicationDataDirectories.DataFolderNextTo(fileSystem, folder);
        if (fileSystem.Path.PathsEqual(earlier, data) || fileSystem.Directory.Exists(data))
            return;
        fileSystem.Directory.Move(earlier, data);
        undo.Push(() => fileSystem.Directory.Move(data, earlier));
    }

    /// <summary>
    /// What this program wrote since its first start, when the packs and settings of an earlier launcher are used instead.
    /// Anything else in the folder stays.
    /// </summary>
    private void DeleteFirstStart(string folder)
    {
        try
        {
            if (!fileSystem.Directory.Exists(folder))
                return;
            foreach (var name in (string[])[ConfigFileName, ConfigFileName + ".bak"])
                fileSystem.File.Delete(fileSystem.Path.Combine(folder, name));
            var logs = fileSystem.Path.Combine(folder, LogFileFactory.LogsFolderName);
            if (fileSystem.Directory.Exists(logs))
                fileSystem.Directory.Delete(logs, recursive: true);
            if (fileSystem.IsDirectoryEmpty(folder))
                fileSystem.Directory.Delete(folder, recursive: false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "The first start's files stay in {Folder}", folder);
        }
    }

    private void DeleteMarker(string marker)
    {
        try
        {
            if (fileSystem.File.Exists(marker))
                fileSystem.File.Delete(marker);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "{Marker} could not be deleted", marker);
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

    private OperationResult MoveInstalledData(string data, IProgress<double>? progress)
    {
        string error;
        if (HasLauncherData(data) || IsCurrentData(data))
            return applicationData.TryUseExisting(data, out error) ? Ok() : Fail(error);
        if (!applicationData.TryMove(data, out error, out _, progress))
            return Fail(error);
        if (!string.IsNullOrEmpty(error))
            logger.LogWarning("Moving the launcher's data: {Message}", error);
        return Ok();
    }

    private OperationResult MoveData(string data, IProgress<double>? progress, out string? leftBehind)
    {
        leftBehind = null;
        var source = applicationData.DirectoryPath;
        if (HasLauncherData(data) || IsCurrentData(data) || !fileSystem.Directory.Exists(source) || TryRename(source, data))
            return Ok();

        var size = fileSystem
            .Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories)
            .Sum(file => fileSystem.FileInfo.New(file).Length);
        if (fileSystem.LacksSpace(fileSystem.Path.GetDirectoryName(data)!, size))
            return DriveExtensions.DiskFull();
        var result = transfer.MoveContents(source, data, progress: progress);
        if (result.Outcome is DirectoryMoveOutcome.CopyFailed or DirectoryMoveOutcome.VerificationFailed)
            return Fail(result.ErrorMessage ?? t("onboarding.place_error.no_access"));
        if (result.Outcome == DirectoryMoveOutcome.SourceDeletionFailed)
        {
            leftBehind = source;
            logger.LogWarning("The earlier data folder could not be deleted: {Message}", result.ErrorMessage);
        }
        return Ok();
    }

    /// <summary>On the same drive everything moves at once, however much it is.</summary>
    private bool TryRename(string source, string data)
    {
        try
        {
            if (fileSystem.Path.GetPathRoot(source) != fileSystem.Path.GetPathRoot(data) || fileSystem.Directory.Exists(data))
                return false;
            // A link would only be moved itself.
            if (fileSystem.DirectoryInfo.New(source).LinkTarget is not null)
                return false;
            fileSystem.Directory.Move(source, data);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogInformation("The data has to be copied: {Message}", exception.Message);
            return false;
        }
    }

    // A portable copy leaves nothing in the registry. What this program still writes goes to the new folder.
    private void ForgetDataFolder(string data)
    {
        if (!applicationData.TryUseExisting(data, out var error, remember: false))
            logger.LogWarning("The earlier data folder stays saved: {Message}", error);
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

    // Before the setup is finished there is nothing in the data folder that someone would miss.
    private bool IsInUse => settings.Get(settings.ONBOARDING_COMPLETED);

    private bool IsCurrentData(string data) => fileSystem.Path.PathsEqual(data, applicationData.DirectoryPath);

    private bool HasLauncherData(string data) => fileSystem.File.Exists(fileSystem.Path.Combine(data, ConfigFileName));

    /// <summary>Not there yet, empty, only this program, or an earlier place of the launcher.</summary>
    private bool IsFree(string folder)
    {
        if (fileSystem.File.Exists(folder))
            return false;
        var data = ApplicationDataDirectories.DataFolderNextTo(fileSystem, folder);
        // Another launcher's packs and settings may not take the place of the ones in use here.
        if (!fileSystem.Directory.Exists(folder) || IsCurrentData(data) || HasLauncherData(data) && !IsInUse)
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
