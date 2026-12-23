using System.IO.Abstractions;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Microsoft.Extensions.Logging;
using WheelWizard.ApplicationData;
using WheelWizard.ApplicationData.Placement;
using WheelWizard.CustomDistributions;
using WheelWizard.DiscImages;
using WheelWizard.DolphinInstaller;
using WheelWizard.Settings;
using WheelWizard.Shared.Desktop.Storage;
using WheelWizard.Shared.IO;
using WheelWizard.Shared.MessageTranslations;
using WheelWizard.Shared.Processes;
using WheelWizard.Views.Components;
using WheelWizard.Views.Dialogs;
using WheelWizard.Views.Shell;
using WheelWizard.Views.Shell.Navigation;
using WheelWizard.Views.Shell.Views;

namespace WheelWizard.Onboarding.Views;

/// <summary>
/// The first-run setup: where the launcher is installed or whether it is portable, or else where it keeps its files, which pack to start with, a Dolphin and the game. The pack
/// itself is installed from Home. Until it finishes, the rest of the app stays out of reach.
/// </summary>
public partial class OnboardingPage : UserControl, IBlockingPage, IScenePage
{
    private enum Step
    {
        Placement,
        PlacementFolder,
        DataLocation,
        Choice,
        DolphinDetected,
        DolphinSource,
        DolphinMissingExtension,
        DolphinInstalling,
        DolphinImport,
        GameFile,
    }

    private readonly IOnboardingService _onboarding;
    private readonly IManagedDolphinService _managedDolphin;
    private readonly IFilePickerService _filePicker;
    private readonly IFileSystem _fileSystem;
    private readonly IDiscImageService _discImages;
    private readonly INavigationService _navigation;
    private readonly ISettingsManager _settings;
    private readonly IApplicationDataLocation _applicationData;
    private readonly IApplicationDataRelocation _dataRelocation;
    private readonly ILauncherPlacement _placement;
    private readonly ILogger<OnboardingPage> _logger;

    private readonly Stack<Step> _history = new();
    private Step _step;
    private DetectedDolphin? _detectedDolphin;
    private DetectedDolphinData? _detectedData;
    private string? _gameFile;
    private LauncherPlacementMode _placementMode;
    private string _placementFolder = string.Empty;
    private bool _busy;

    // What the frontend choice looked like, so backing out to it undoes the path taken from there.
    private FrontendSettingsSnapshot? _choiceSettings;

    // The running install, which Back cancels. A cancelled one may still be unwinding, so the next waits for it.
    private CancellationTokenSource? _installCancellation;
    private Task _installRun = Task.CompletedTask;

    // Set while an install is in a part that cannot be stopped halfway (a Flatpak install).
    private volatile bool _installUncancellable;

    public OnboardingPage(
        IOnboardingService onboarding,
        IManagedDolphinService managedDolphin,
        IFilePickerService filePicker,
        IFileSystem fileSystem,
        IDiscImageService discImages,
        INavigationService navigation,
        ISettingsManager settings,
        IApplicationDataLocation applicationData,
        IApplicationDataRelocation dataRelocation,
        ILauncherPlacement placement,
        ILogger<OnboardingPage> logger
    )
    {
        _settings = settings;
        _applicationData = applicationData;
        _dataRelocation = dataRelocation;
        _placement = placement;
        _onboarding = onboarding;
        _managedDolphin = managedDolphin;
        _filePicker = filePicker;
        _fileSystem = fileSystem;
        _discImages = discImages;
        _navigation = navigation;
        _logger = logger;
        InitializeComponent();

        GameDropZone.AddHandler(DragDrop.DropEvent, GameDropZone_OnDrop);
        GameDropZone.AddHandler(DragDrop.DragEnterEvent, (_, _) => GameDropZone.Classes.Set("Over", true));
        GameDropZone.AddHandler(DragDrop.DragLeaveEvent, (_, _) => GameDropZone.Classes.Set("Over", false));
        EnterCommandButton.IsVisible = OperatingSystem.IsLinux();
        ManagedTile.Detail =
            _managedDolphin.Kind == ManagedDolphinKind.Flatpak
                ? t("onboarding.dolphin_managed_description_flatpak")
                : t("onboarding.dolphin_managed_description");
        ManagedTile.IsVisible = _managedDolphin.Kind is ManagedDolphinKind.Portable or ManagedDolphinKind.Flatpak;
        ExtensionCommandText.Text = "flatpak install flathub org.DolphinEmu.dolphin-emu";

        _navigation.IsLocked = true;
        _onboarding.MarkStarted();
        InstallTile.Detail = OperatingSystem.IsWindows()
            ? t("onboarding.place_install_description")
            : t("onboarding.place_install_description_linux");
        // The program that was just installed or made portable goes on where the downloaded one stopped.
        Show(
            _placement.CanChoose ? Step.Placement
            : _placement.IsPlaced ? Step.Choice
            : Step.DataLocation
        );
    }

    #region Steps

    private void GoTo(Step step)
    {
        _history.Push(_step);
        Show(step);
    }

    private void Show(Step step)
    {
        _step = step;
        PlacementPanel.IsVisible = step == Step.Placement;
        PlacementFolderPanel.IsVisible = step == Step.PlacementFolder;
        DataLocationPanel.IsVisible = step == Step.DataLocation;
        ChoicePanel.IsVisible = ChoiceHintText.IsVisible = step == Step.Choice;
        DetectedPanel.IsVisible = step == Step.DolphinDetected;
        SourcePanel.IsVisible = step == Step.DolphinSource;
        MissingExtensionPanel.IsVisible = step == Step.DolphinMissingExtension;
        ProgressPanel.IsVisible = step == Step.DolphinInstalling;
        ImportPanel.IsVisible = step == Step.DolphinImport;
        GamePanel.IsVisible = step == Step.GameFile;
        SourceErrorText.IsVisible = false;
        ImportErrorText.IsVisible = false;

        (TitleText.Text, BodyText.Text) = step switch
        {
            Step.Placement => (t("onboarding.place_title"), t("onboarding.place_body")),
            Step.PlacementFolder => (
                _placementMode == LauncherPlacementMode.Portable
                    ? t("onboarding.place_folder_title_portable")
                    : t("onboarding.place_folder_title"),
                t("onboarding.place_folder_body")
            ),
            Step.DataLocation => (t("onboarding.data_title"), t("onboarding.data_body")),
            Step.Choice => (t("onboarding.pack_title"), t("onboarding.pack_body")),
            Step.DolphinDetected => (t("onboarding.dolphin_detected_title"), t("onboarding.dolphin_body")),
            Step.DolphinSource => (t("onboarding.dolphin_title"), t("onboarding.dolphin_body")),
            Step.DolphinMissingExtension => (
                t("onboarding.dolphin_missing_extension_title"),
                t("onboarding.dolphin_missing_extension_body")
            ),
            Step.DolphinInstalling => (t("onboarding.dolphin_installing_title"), string.Empty),
            Step.DolphinImport => (t("onboarding.import_title"), t("onboarding.import_body")),
            Step.GameFile => (t("onboarding.game_title"), t("onboarding.game_body")),
            _ => (string.Empty, string.Empty),
        };
        BodyText.IsVisible = !string.IsNullOrEmpty(BodyText.Text);
        ShowPart(step);

        if (step == Step.DataLocation)
            ShowDataLocation();
        if (step == Step.GameFile)
            ShowGameFile(_gameFile ?? ExistingGameFile());
        UpdateBackButton();
    }

    // The setup has four parts: the launcher's place, the pack, Dolphin (in one or more steps) and the game.
    private void ShowPart(Step step)
    {
        var number = step switch
        {
            Step.Placement or Step.PlacementFolder or Step.DataLocation => 1,
            Step.Choice => 2,
            Step.GameFile => 4,
            _ => 3,
        };
        for (var i = 0; i < StepBars.Children.Count; i++)
            StepBars.Children[i].Classes.Set("Reached", i < number);
        StepText.Text = t("onboarding.step", new { number, total = StepBars.Children.Count });
        AutomationProperties.SetName(StepBars, StepText.Text);
    }

    // An install is backed out of by cancelling it; other work (detecting, importing, copying) is short.
    private bool CanGoBack => _history.Count > 0 && (_installCancellation is not null ? !_installUncancellable : !_busy);

    private void UpdateBackButton() => BackButton.IsVisible = CanGoBack;

    private void Back_OnClick(object? sender, RoutedEventArgs e) => GoBack();

    private void GoBack()
    {
        if (!CanGoBack)
            return;

        if (_installCancellation is { } install)
        {
            install.Cancel();
            _installCancellation = null;
            SetBusy(false);
        }

        var step = _history.Pop();
        if (step == Step.Choice && _choiceSettings is { } settings)
        {
            _onboarding.RestoreFrontendSettings(settings);
            _choiceSettings = null;
        }

        Show(step);
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        IsEnabled = !busy || _step == Step.DolphinInstalling;
        UpdateBackButton();
    }

    private void SetInstallUncancellable(bool uncancellable)
    {
        _installUncancellable = uncancellable;
        UpdateBackButton();
    }

    private void StartInstall(Func<CancellationToken, Task> install)
    {
        var cancellation = new CancellationTokenSource();
        _installCancellation = cancellation;
        _installRun = RunInstallAsync(_installRun, install, cancellation);
    }

    private async Task RunInstallAsync(Task previous, Func<CancellationToken, Task> install, CancellationTokenSource cancellation)
    {
        SetInstallUncancellable(false);
        SetBusy(true);
        StepRetryButton.IsVisible = false;
        SelectOwnInsteadButton.IsVisible = false;
        StepErrorText.IsVisible = false;
        try
        {
            await previous;
            cancellation.Token.ThrowIfCancellationRequested();
            await install(cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // Back cancelled it and already moved on.
        }
        catch (Exception exception) when (!cancellation.IsCancellationRequested)
        {
            _logger.LogError(exception, "An onboarding install failed");
            ShowStepError(exception.Message, allowOwnDolphin: _step == Step.DolphinInstalling);
        }
        finally
        {
            // Back already let go of a cancelled install, and a newer one may own the page by now.
            if (_installCancellation == cancellation)
            {
                _installCancellation = null;
                SetInstallUncancellable(false);
                SetBusy(false);
            }

            cancellation.Dispose();
        }
    }

    #endregion

    #region Installing or portable

    private void Install_OnClick(object? sender, RoutedEventArgs e) => ChoosePlacement(LauncherPlacementMode.Installed);

    private void Portable_OnClick(object? sender, RoutedEventArgs e) => ChoosePlacement(LauncherPlacementMode.Portable);

    private void ChoosePlacement(LauncherPlacementMode mode)
    {
        _placementMode = mode;
        PlaceButton.Text = mode == LauncherPlacementMode.Portable ? t("onboarding.place_action_portable") : t("onboarding.place_action");
        DesktopShortcutToggle.IsVisible = mode == LauncherPlacementMode.Installed && _placement.CanMakeDesktopShortcut;
        ShowPlacementFolder(_placement.SuggestFolder(mode));
        GoTo(Step.PlacementFolder);
    }

    private void ShowPlacementFolder(string folder)
    {
        _placementFolder = folder;
        PlacementFolderText.Text = BreakablePath(folder);
        AutomationProperties.SetName(PlacementFolderText, folder);
        ShowFreeSpace(PlacementFreeSpaceText, folder);
        PlacementHintText.IsVisible = _placement.CopiesProgramTo(folder);
        ShowPlacementError(_placement.Check(folder) is { IsFailure: true } check ? check.Error.Message : null, canPlace: false);
    }

    // A long path is continued after a backslash, not after the drive's colon or in the middle of a name.
    private static string BreakablePath(string path) => path.Replace(":\\", ":\u2060\\").Replace("\\", "\\\u200B");

    private void ShowPlacementError(string? message, bool canPlace)
    {
        PlacementErrorText.Text = message;
        PlacementErrorText.IsVisible = message is not null;
        PlaceButton.IsEnabled = message is null || canPlace;
    }

    private async void PlacementChange_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_busy)
            return;
        var folders = await _filePicker.SelectFolderAsync(TitleText.Text ?? string.Empty);
        if (folders.Count == 0)
            return;
        if (StoragePaths.TryResolveLocalPath(folders[0]) is { Length: > 0 } picked)
            ShowPlacementFolder(_placement.FolderFor(picked));
        else
            ShowPlacementError(t("onboarding.place_error.no_access"), canPlace: true);
    }

    private async void Place_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_busy)
            return;
        SetBusy(true);
        PlaceButton.IsLoading = true;
        try
        {
            var shortcut = DesktopShortcutToggle is { IsVisible: true, IsChecked: true };
            var result = await _placement.PlaceAsync(_placementMode, _placementFolder, shortcut);
            if (result.IsFailure)
            {
                ShowPlacementError(result.Error.Message, canPlace: true);
                return;
            }

            if (result.Value.ShortcutError is { } shortcutError)
            {
                _logger.LogWarning("The launcher's shortcuts could not be made: {Message}", shortcutError);
                await new MessageBoxWindow()
                    .SetMessageType(MessageBoxWindow.MessageType.Warning)
                    .SetTitleText(t("onboarding.place_no_shortcut.title"))
                    .SetInfoText(t("onboarding.place_no_shortcut.extra", new { path = result.Value.ProgramPath }))
                    .ShowDialog();
            }

            // Everything is in its new place now, so this program must not go on, even when the new one has to be started by hand.
            var restarted = _placement.Restart(result.Value);
            if (restarted.IsFailure)
            {
                ShowPlacementError(restarted.Error.Message, canPlace: false);
                PlacementChangeButton.IsVisible = false;
                _history.Clear();
            }
        }
        finally
        {
            PlaceButton.IsLoading = false;
            SetBusy(false);
        }
    }

    #endregion

    #region Data location

    private void ShowDataLocation()
    {
        var folder = _applicationData.DirectoryPath;
        DataFolderText.Text = folder;
        ShowFreeSpace(DataFreeSpaceText, folder);
    }

    private void ShowFreeSpace(TextBlock text, string folder)
    {
        try
        {
            var drive = _fileSystem.DriveContaining(folder);
            var size = $"{drive.AvailableFreeSpace / (1024d * 1024 * 1024):0.#} GB";
            text.Text = t("onboarding.data_free_space", new { size, drive = drive.Name });
            text.IsVisible = true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _logger.LogDebug(exception, "Could not read the free space for {Folder}", folder);
            text.IsVisible = false;
        }
    }

    private async void DataLocationChange_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_busy)
            return;
        // Busy from the folder picker on, so Continue cannot start the download into a folder being moved.
        SetBusy(true);
        try
        {
            await _dataRelocation.ChangeAsync(_ => { });
        }
        finally
        {
            SetBusy(false);
            ShowDataLocation();
        }
    }

    private void DataLocationContinue_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_busy)
            return;
        GoTo(Step.Choice);
    }

    #endregion

    #region Pack choice

    private void ChooseLuminous_OnClick(object? sender, RoutedEventArgs e) => ChoosePack(Packs.Luminous);

    private void ChooseClassic_OnClick(object? sender, RoutedEventArgs e) => ChoosePack(Packs.Classic);

    private void ChoosePack(PackDefinition pack)
    {
        _settings.Set(_settings.ACTIVE_PACK, pack.Key);
        _choiceSettings = _onboarding.CaptureFrontendSettings();
        _ = EnterDolphinPathAsync(remember: true);
    }

    #endregion

    #region Dolphin

    private async Task EnterDolphinPathAsync(bool remember)
    {
        void Enter(Step step)
        {
            if (remember)
                GoTo(step);
            else
                Show(step);
        }

        if (_onboarding.IsMissingBundledDolphin)
        {
            Enter(Step.DolphinMissingExtension);
            return;
        }

        if (_onboarding.HasBundledDolphin)
        {
            // The Flatpak ships its own Dolphin, so there is nothing to choose.
            var result = _onboarding.UseBundledDolphin();
            if (result.IsFailure)
                _logger.LogWarning("Setting up the bundled Dolphin failed: {Message}", result.Error.Message);
            Enter(Step.GameFile);
            return;
        }

        // Asking a found Dolphin for its version starts a process, so keep it off the UI thread.
        SetBusy(true);
        try
        {
            _detectedDolphin = await Task.Run(_onboarding.DetectDolphin);
        }
        finally
        {
            SetBusy(false);
        }

        if (_detectedDolphin is not null)
        {
            DetectedVersionText.Text = _detectedDolphin.Version is { } version
                ? $"Dolphin · {t("onboarding.dolphin_detected_version", new { version })}"
                : "Dolphin";
            DetectedPathText.Text = _detectedDolphin.DisplayPath;
            Enter(Step.DolphinDetected);
            return;
        }

        Enter(Step.DolphinSource);
    }

    private void UseDetected_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_detectedDolphin is null)
            return;
        var result = _onboarding.UseOwnDolphin(_detectedDolphin.Location);
        if (result.IsFailure)
        {
            GoTo(Step.DolphinSource);
            ShowSourceError(result.Error.Message);
            return;
        }

        GoTo(Step.GameFile);
    }

    private void UseOtherDolphin_OnClick(object? sender, RoutedEventArgs e) => GoTo(Step.DolphinSource);

    private void ManagedDolphin_OnClick(object? sender, RoutedEventArgs e)
    {
        GoTo(Step.DolphinInstalling);
        StartInstall(InstallManagedDolphinAsync);
    }

    private async Task InstallManagedDolphinAsync(CancellationToken cancellationToken)
    {
        ShowProgress(0, t("onboarding.dolphin_downloading"));
        // Look for the user's other Dolphin before the install points the settings at the managed one.
        _detectedData ??= await Task.Run(_onboarding.DetectDolphinData, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        OperationResult result;
        // Coming back to this step after an install must not download Dolphin a second time.
        if (_managedDolphin.IsInstalled)
            result = _managedDolphin.Activate();
        else
        {
            // A Flatpak install cannot be stopped halfway.
            SetInstallUncancellable(_managedDolphin.Kind == ManagedDolphinKind.Flatpak);
            var progress = new Progress<ManagedDolphinProgress>(value =>
            {
                if (!cancellationToken.IsCancellationRequested)
                    ShowProgress(value.Percent, value.Message);
            });
            result = await _managedDolphin.InstallAsync(progress, cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (result.IsFailure)
        {
            ShowStepError($"{t("onboarding.dolphin_install_failed")} {result.Error.Message}", allowOwnDolphin: true);
            return;
        }

        // Replacing the install step keeps it out of the history, so Back returns to where Dolphin was picked.
        if (_detectedData is not null)
        {
            ImportPathText.Text = _detectedData.UserFolderPath;
            Show(Step.DolphinImport);
        }
        else
        {
            Show(Step.GameFile);
        }
    }

    private async void OwnDolphin_OnClick(object? sender, RoutedEventArgs e)
    {
        var location = await PickDolphinAsync();
        if (location is null)
            return;
        ApplyOwnDolphin(location);
    }

    private async void EnterCommand_OnClick(object? sender, RoutedEventArgs e)
    {
        var command = await new TextInputWindow()
            .SetMainText(t("onboarding.dolphin_enter_command"))
            .SetPlaceholderText($"Example: {ManagedDolphinService.FlatpakCommand}")
            .SetButtonText(t("action.cancel"), t("action.save"))
            .SetValidation((_, value) => string.IsNullOrWhiteSpace(value) ? Fail("Enter a launch command.") : Ok())
            .ShowDialog();
        if (!string.IsNullOrWhiteSpace(command))
            ApplyOwnDolphin(command.Trim());
    }

    private void ApplyOwnDolphin(string location)
    {
        var result = _onboarding.UseOwnDolphin(location);
        if (result.IsFailure)
        {
            ShowSourceError(result.Error.Message);
            return;
        }

        GoTo(Step.GameFile);
    }

    private async Task<string?> PickDolphinAsync()
    {
        if (OperatingSystem.IsMacOS())
        {
            var folders = await _filePicker.SelectFolderAsync("Select Dolphin.app");
            var app = folders.FirstOrDefault()?.TryGetLocalPath();
            return app is null ? null : ShellQuoting.QuoteUnixArgument(_fileSystem.Path.Combine(app, "Contents", "MacOS", "Dolphin"));
        }

        var patterns = OperatingSystem.IsWindows() ? new[] { "*.exe" } : new[] { "*" };
        var file = await _filePicker.OpenSingleFileAsync("Select Dolphin Emulator", [new("Dolphin") { Patterns = patterns }]);
        if (string.IsNullOrWhiteSpace(file))
            return null;
        if (OperatingSystem.IsWindows())
        {
            if (string.Equals(_fileSystem.Path.GetFileName(file), "DolphinTool.exe", StringComparison.OrdinalIgnoreCase))
            {
                ShowSourceError(t("onboarding.dolphin_invalid"));
                return null;
            }

            return file;
        }

        return ShellQuoting.QuoteUnixArgument(file);
    }

    // The managed install only starts from the source step, which is where the own Dolphin gets picked.
    private void SelectOwnInstead_OnClick(object? sender, RoutedEventArgs e) => GoBack();

    private void ShowSourceError(string message)
    {
        SourceErrorText.Text = message;
        SourceErrorText.IsVisible = true;
    }

    private async void Import_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_detectedData is null)
            return;
        SetBusy(true);
        ImportButton.IsLoading = true;
        try
        {
            var data = _detectedData;
            var result = await Task.Run(() => _managedDolphin.ImportUserData(data.WiiFolderPath, data.ConfigFolderPath));
            if (result.IsFailure)
            {
                ImportErrorText.Text = $"{t("onboarding.import_failed")} {result.Error.Message}";
                ImportErrorText.IsVisible = true;
                return;
            }

            GoTo(Step.GameFile);
        }
        finally
        {
            ImportButton.IsLoading = false;
            SetBusy(false);
        }
    }

    private void SkipImport_OnClick(object? sender, RoutedEventArgs e) => GoTo(Step.GameFile);

    #endregion

    #region Game file

    private string? ExistingGameFile()
    {
        var current = _settings.Get(_settings.GAME_LOCATION);
        return string.IsNullOrWhiteSpace(current) ? null : current;
    }

    private async void PickGame_OnClick(object? sender, RoutedEventArgs e)
    {
        var fileType = new FilePickerFileType("Game files")
        {
            Patterns = _discImages.SupportedExtensions.Select(extension => "*" + extension).ToArray(),
        };
        var file = await _filePicker.OpenSingleFileAsync("Select Mario Kart Wii Game File", [fileType]);
        if (!string.IsNullOrEmpty(file))
            ShowGameFile(file);
    }

    private void GameDropZone_OnDrop(object? sender, DragEventArgs e)
    {
        GameDropZone.Classes.Set("Over", false);
        var file = e.DataTransfer.TryGetFiles()?.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(file))
            ShowGameFile(file);
    }

    private void ShowGameFile(string? file)
    {
        _gameFile = file;
        if (string.IsNullOrWhiteSpace(file))
        {
            GameResult.IsVisible = false;
            GameContinueButton.IsEnabled = false;
            return;
        }

        var check = _onboarding.CheckGameFile(file);
        GameResult.IsVisible = true;
        GameResultIcon.Data = Resource<Geometry>(check.IsValid ? "SuccessTip" : "ErrorTip");
        GameResultIcon.Foreground = new SolidColorBrush(Resource<Color>(check.IsValid ? "Success400" : "Danger400"));
        GameResultText.Text = check.IsValid ? $"{check.Message}\n{_fileSystem.Path.GetFileName(file)}" : check.Message;
        GameContinueButton.IsEnabled = check.IsValid;
    }

    private async void GameContinue_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_gameFile is null || _busy)
            return;
        var result = _onboarding.SetGameFile(_gameFile);
        if (result.IsFailure)
        {
            ShowGameFile(_gameFile);
            return;
        }

        Finish(_onboarding.FinishDolphin());
        await Task.CompletedTask;
    }

    #endregion

    #region Progress and finishing

    private void ShowProgress(int percent, string message)
    {
        StepProgressBar.Value = Math.Clamp(percent, 0, 100);
        StepProgressText.Text = message;
    }

    private static bool IsKnownWarning(OperationError? error) =>
        error?.MessageTranslation is >= (MessageTranslation)1000 and < MessageTranslation.Error_StanderdError;

    private void ShowStepError(string message, bool allowOwnDolphin)
    {
        StepErrorText.Text = message;
        StepErrorText.IsVisible = true;
        StepRetryButton.IsVisible = true;
        SelectOwnInsteadButton.IsVisible = allowOwnDolphin;
    }

    private void StepRetry_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_busy)
            return;
        if (_step == Step.DolphinInstalling)
            StartInstall(InstallManagedDolphinAsync);
    }

    private void Finish(OperationResult result)
    {
        if (result.IsFailure)
        {
            _logger.LogError("Finishing the onboarding failed: {Message}", result.Error.Message);
            return;
        }

        _navigation.IsLocked = false;
        _navigation.NavigateAway(typeof(HomePage));
        if (ViewUtils.GetLayout() is { } layout)
        {
            layout.UpdateSidebarProfile();
            layout.UpdateFriendCount();
        }
    }

    #endregion

    private T Resource<T>(string key) => (T)this.FindResource(key)!;
}
