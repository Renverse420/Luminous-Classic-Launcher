using System.IO.Abstractions;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using WheelWizard.ApplicationData;
using WheelWizard.ApplicationData.Placement;
using WheelWizard.DiscImages;
using WheelWizard.Dolphin.Discovery;
using WheelWizard.Dolphin.Paths;
using WheelWizard.DolphinInstaller;
using WheelWizard.Launching.Presentation;
using WheelWizard.Models.Enums;
using WheelWizard.Onboarding;
using WheelWizard.Settings;
using WheelWizard.Settings.Types;
using WheelWizard.Shared.Desktop.Storage;
using WheelWizard.Shared.MessageTranslations;
using WheelWizard.Shared.Processes;
using WheelWizard.Views.Components;
using WheelWizard.Views.Dialogs;
using WheelWizard.Views.Shell;
using WheelWizard.WiiManagement.GameLicense;
using SettingsButton = WheelWizard.Views.Components.ActionButton;

namespace WheelWizard.Settings.Views;

public partial class WhWzSettings : UserControl
{
    private readonly IFileSystem fileSystem;

    // #todo: move settings state into a view model so this page mostly handles the controls.

    private bool _isMovingAppData;

    private IFilePickerService FilePicker { get; }

    private IDolphinPaths DolphinPaths { get; }

    private ISettingsManager SettingsService { get; }

    private IDolphinSettingManager DolphinSettingsService { get; }

    private IDolphinDiscoveryService DolphinDiscovery { get; }

    private IApplicationDataLocation ApplicationData { get; }

    private IDiscImageService DiscImages { get; }

    private IManagedDolphinService ManagedDolphin { get; }

    private IDolphinFolderService DolphinFolders { get; }

    private IServiceProvider Services { get; }

    private IApplicationDataRelocation DataRelocation { get; }

    private ILauncherPlacement Placement { get; }

    private IPlacementChange PlacementChange { get; }

    public WhWzSettings(
        IFileSystem fileSystem,
        IApplicationDataRelocation dataRelocation,
        ILauncherPlacement placement,
        IPlacementChange placementChange,
        IFilePickerService filePicker,
        IDolphinPaths dolphinPaths,
        ISettingsManager settingsService,
        IDolphinSettingManager dolphinSettingsService,
        IDolphinDiscoveryService dolphinDiscovery,
        IApplicationDataLocation applicationData,
        IDiscImageService discImages,
        IManagedDolphinService managedDolphin,
        IDolphinFolderService dolphinFolders,
        IServiceProvider services
    )
    {
        this.fileSystem = fileSystem;
        DiscImages = discImages;
        ManagedDolphin = managedDolphin;
        DolphinFolders = dolphinFolders;
        Services = services;
        FilePicker = filePicker;
        DolphinPaths = dolphinPaths;
        SettingsService = settingsService;
        DolphinSettingsService = dolphinSettingsService;
        DolphinDiscovery = dolphinDiscovery;
        ApplicationData = applicationData;
        DataRelocation = dataRelocation;
        Placement = placement;
        PlacementChange = placementChange;
        InitializeComponent();
        ConfigureLocationFieldsForActiveFrontend();
        UpdateLocationRows();
        RefreshLocalizedCodeText();
        UpdateAppDataLocationUi();
    }

    private void ConfigureLocationFieldsForActiveFrontend()
    {
        DolphinExecutableField.IsVisible = !DolphinPaths.Layout.IsFlatpakSandboxed();
        GameLocationBorder.CornerRadius = new Avalonia.CornerRadius(4);
        DolphinUserFolderLabel.Text = t("option.dolphin_user_path");
        ToolTip.SetTip(LocationWarningIcon, t("helper_text.must_set_paths"));
    }

    private void RefreshLocalizedCodeText()
    {
        UpdateGameFileDetails();
        if (string.IsNullOrWhiteSpace(DolphinPaths.ExecutablePath))
            DolphinExecutableValueText.Text = GetDolphinExecutableHelperText();
    }

    private static string GetDolphinExecutableHelperText()
    {
        if (OperatingSystem.IsWindows())
            return t("helper_text.end_with_exe");
        if (OperatingSystem.IsLinux())
            return t("helper_text.select_dolphin_linux");
        if (OperatingSystem.IsMacOS())
            return t("helper_text.select_dolphin_macos");
        return t("helper_text.select_dolphin_linux");
    }

    private async void DolphinExeBrowse_OnClick(object sender, RoutedEventArgs e)
    {
        var executableFileType = new FilePickerFileType("Executable files")
        {
            Patterns = Environment.OSVersion.Platform switch
            {
                PlatformID.Win32NT => new[] { "*.exe" },
                PlatformID.Unix => new[] { "*", "*.sh" },
                PlatformID.MacOSX => new[] { "*", "*.app" },
                _ => new[] { "*" }, // Fallback
            },
        };

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            const string selectFile = "Select executable file";
            const string enterCommand = "Enter launch command";
            var choice = await new OptionsWindow()
                .SetWindowTitle("Change Dolphin executable")
                .AddOption("FileImport", selectFile, () => { })
                .AddOption("Code", enterCommand, () => { })
                .AwaitAnswer();

            if (choice == enterCommand)
            {
                await EnterLinuxDolphinCommandAsync();
                return;
            }

            if (choice != selectFile)
                return;
        }

        if (DolphinPaths.Layout.IsFlatpakSandboxed())
        {
            // Having a picker does not make sense if Wheel Wizard is sandboxed.
            return;
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            var dolphinAppPath = DolphinDiscovery.FindApplication();
            if (!string.IsNullOrEmpty(dolphinAppPath))
            {
                var result = await new YesNoWindow()
                    .SetMainText(t("question.dolphin_found.title"))
                    .SetExtraText($"{t("question.dolphin_found.extra")}\n{dolphinAppPath}")
                    .AwaitAnswer();

                if (result)
                {
                    await ApplyLocationSettingAsync(SettingsService.DOLPHIN_LOCATION, ShellQuoting.QuoteUnixArgument(dolphinAppPath));
                    return;
                }
            }
            else
            {
                await MessageTranslationHelper.AwaitMessageAsync(MessageTranslation.Warning_DolphinNotFound);
            }

            // Fallback to manual selection
            var folders = await FilePicker.SelectFolderAsync("Select Dolphin.app");
            if (folders != null && folders.Count >= 1)
            {
                var resolvedFolder = await ResolveSelectedFolderPathAsync(folders[0]);
                if (string.IsNullOrWhiteSpace(resolvedFolder))
                    return;

                var executablePath = fileSystem.Path.Combine(resolvedFolder, "Contents", "MacOS", "Dolphin");
                await ApplyLocationSettingAsync(SettingsService.DOLPHIN_LOCATION, ShellQuoting.QuoteUnixArgument(executablePath));
            }

            return; // do not do normal selection for MacOS
        }

        var filePath = await FilePicker.OpenSingleFileAsync("Select Dolphin Emulator", [executableFileType]);
        if (!string.IsNullOrEmpty(filePath))
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                if (string.Equals(fileSystem.Path.GetFileName(filePath), "DolphinTool.exe", StringComparison.OrdinalIgnoreCase))
                {
                    await MessageTranslationHelper.AwaitMessageAsync(MessageTranslation.Warning_DolphinToolSelected);
                    return;
                }

                // On Windows, the file path is directly used as the executable, not in some command
                await ApplyLocationSettingAsync(SettingsService.DOLPHIN_LOCATION, filePath);
            }
            else
            {
                await ApplyLocationSettingAsync(SettingsService.DOLPHIN_LOCATION, ShellQuoting.QuoteUnixArgument(filePath));
            }
        }
    }

    private async Task EnterLinuxDolphinCommandAsync()
    {
        var currentValue = DolphinPaths.ExecutablePath;
        var command = await new TextInputWindow()
            .SetMainText("Enter Dolphin launch command")
            .SetExtraText("Enter the terminal command Luminous & Classic Launcher should use to launch Dolphin.")
            .SetPlaceholderText("Example: flatpak run org.DolphinEmu.dolphin-emu")
            .SetInitialText(IsConfiguredExecutableFile(currentValue) ? string.Empty : currentValue)
            .SetButtonText(t("action.cancel"), t("action.save"))
            .SetValidation((_, value) => string.IsNullOrWhiteSpace(value) ? Fail("Enter a launch command.") : Ok())
            .ShowDialog();

        if (command != null)
            await ApplyLocationSettingAsync(SettingsService.DOLPHIN_LOCATION, command.Trim());
    }

    private async void GameLocationBrowse_OnClick(object sender, RoutedEventArgs e)
    {
        var fileType = new FilePickerFileType("Game files")
        {
            Patterns = DiscImages.SupportedExtensions.Select(extension => "*" + extension).ToArray(),
        };

        var filePath = await FilePicker.OpenSingleFileAsync("Select Mario Kart Wii Game File", [fileType]);
        if (string.IsNullOrEmpty(filePath))
            return;

        var info = DiscImages.ReadInfo(filePath);
        if (info.IsFailure || GameRegion.FromGameId(info.Value.GameId) == MarioKartWiiEnums.Regions.None)
        {
            var reason = info.IsFailure
                ? t("message_error.invalid_game_file.unreadable")
                : t("message_error.invalid_game_file.wrong_game", new { name = info.Value.InternalName, id = info.Value.GameId });
            await new MessageBoxWindow()
                .SetMessageType(MessageBoxWindow.MessageType.Error)
                .SetTitleText(t("message_error.invalid_game_file.title"))
                .SetInfoText(reason)
                .ShowDialog();
            return;
        }

        if (await ApplyLocationSettingAsync(SettingsService.GAME_LOCATION, filePath))
        {
            // A game from another region switches to that region's save.
            var layout = ViewUtils.GetLayout();
            layout.UpdateSidebarProfile();
            layout.UpdateFriendCount();
        }
    }

    private void UpdateGameFileDetails()
    {
        var info = DiscImages.ReadInfo(SettingsService.Get<string>(SettingsService.GAME_LOCATION));
        var region = info.IsSuccess ? GameRegion.FromGameId(info.Value.GameId) : MarioKartWiiEnums.Regions.None;
        MarioKartHelperText.Text =
            region != MarioKartWiiEnums.Regions.None
                ? $"Mario Kart Wii · {GameRegion.GetDisplayName(region)} · {info.Value.Format.ToString().ToUpperInvariant()}"
                : t("helper_text.end_with_x") + " " + string.Join("/", DiscImages.SupportedExtensions);
    }

    private async void DolphinUserPathBrowse_OnClick(object sender, RoutedEventArgs e)
    {
        var folderPath = DolphinDiscovery.FindUserDirectory(
            SettingsService.Get<string>(SettingsService.DOLPHIN_LOCATION),
            SettingsService.Get<string>(SettingsService.USER_FOLDER_PATH)
        );

        if (!string.IsNullOrEmpty(folderPath))
        {
            // Ask the user if they want to use the automatically found folder
            var result = await new YesNoWindow()
                .SetMainText(t("question.dolphin_found.title"))
                .SetExtraText($"{t("question.dolphin_found.extra")}\n{folderPath}")
                .AwaitAnswer();

            if (result)
            {
                if (!await TryUseUserFolderAsync(folderPath))
                    await PickUserFolderAsync();
                return;
            }
        }
        else if (DolphinFolders.FindInsteadOf(null) is { } newFolder)
        {
            // Asked for a folder that isn't there, people pick the one with Dolphin.exe.
            var question = DolphinFolderQuestion.Create(DolphinFolders, null, newFolder, t("onboarding.data_change"));
            if (await question.AwaitAnswer())
            {
                await UseUserFolderAsync(newFolder, insteadOf: null);
                return;
            }
            if (!question.NoButtonClicked)
                return;
        }

        await PickUserFolderAsync();
    }

    private async Task PickUserFolderAsync()
    {
        while (true)
        {
            // If a current folder exists and is valid, suggest it as the starting location
            var currentFolder = SettingsService.Get<string>(SettingsService.USER_FOLDER_PATH);
            var start =
                !string.IsNullOrEmpty(currentFolder) && fileSystem.Directory.Exists(currentFolder)
                    ? await TopLevel.GetTopLevel(this)!.StorageProvider.TryGetFolderFromPathAsync(currentFolder)
                    : null;
            var folders = await FilePicker.SelectFolderAsync("Select Dolphin User Path", start);
            if (folders is not { Count: >= 1 })
                return;

            var folder = await ResolveSelectedFolderPathAsync(folders[0]);
            if (string.IsNullOrWhiteSpace(folder) || await TryUseUserFolderAsync(folder))
                return;
        }
    }

    /// <summary>Sets the folder, or asks about a better one. False when the player wants to choose again.</summary>
    private async Task<bool> TryUseUserFolderAsync(string folder)
    {
        var works = DolphinFolders.CanSave(folder) && !DolphinFolders.IsProgramFolder(folder);
        if (works || DolphinFolders.FindInsteadOf(folder) is not { } other)
        {
            await ApplyLocationSettingAsync(SettingsService.USER_FOLDER_PATH, folder);
            return true;
        }

        var question = DolphinFolderQuestion.Create(DolphinFolders, folder, other, t("onboarding.data_change"));
        if (!await question.AwaitAnswer())
            return !question.NoButtonClicked;
        await UseUserFolderAsync(other, insteadOf: folder);
        return true;
    }

    private async Task UseUserFolderAsync(DolphinFolder folder, string? insteadOf)
    {
        var result = await DolphinFolders.UseAsync(folder, insteadOf);
        UpdateLocationRows();
        if (result.IsFailure)
            MessageTranslationHelper.ShowMessage(result.Error);
        else
            await MessageTranslationHelper.AwaitMessageAsync(MessageTranslation.Success_PathSettingsSaved);
    }

    private async Task<bool> ApplyLocationSettingAsync(Setting<string> setting, string path)
    {
        var normalizedPath = setting == SettingsService.USER_FOLDER_PATH ? fileSystem.Path.TrimEndingDirectorySeparator(path) : path;

        if (!SettingsEditing.Set(SettingsService, setting, normalizedPath))
        {
            UpdateLocationRows();
            return false;
        }

        // Picking a Dolphin or user folder by hand means the user now manages Dolphin themselves.
        if ((setting == SettingsService.DOLPHIN_LOCATION || setting == SettingsService.USER_FOLDER_PATH) && ManagedDolphin.IsActive)
            ManagedDolphin.Deactivate();

        UpdateLocationRows();

        await MessageTranslationHelper.AwaitMessageAsync(MessageTranslation.Success_PathSettingsSaved);
        return true;
    }

    private void DolphinExecutableOpen_OnClick(object sender, RoutedEventArgs e) => OpenContainingFolder(DolphinPaths.ExecutablePath);

    private void GameLocationOpen_OnClick(object sender, RoutedEventArgs e) =>
        OpenContainingFolder(SettingsService.Get<string>(SettingsService.GAME_LOCATION));

    private void DolphinUserFolderOpen_OnClick(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(DolphinPaths.UserFolderPath) && fileSystem.Directory.Exists(DolphinPaths.UserFolderPath))
            FilePicker.OpenFolder(DolphinPaths.UserFolderPath);
    }

    private void OpenContainingFolder(string filePath)
    {
        try
        {
            var unquotedPath = filePath.Trim().Trim('\'', '"');
            var folderPath = fileSystem.Path.GetDirectoryName(fileSystem.Path.GetFullPath(unquotedPath));
            if (!string.IsNullOrWhiteSpace(folderPath) && fileSystem.Directory.Exists(folderPath))
                FilePicker.OpenFolder(folderPath);
        }
        catch
        {
            // Commands such as Flatpak launch strings do not have a folder to open.
        }
    }

    private void AppDataLocationOpen_OnClick(object sender, RoutedEventArgs e)
    {
        if (!fileSystem.Directory.Exists(ApplicationData.DirectoryPath))
            fileSystem.Directory.CreateDirectory(ApplicationData.DirectoryPath);

        FilePicker.OpenFolder(ApplicationData.DirectoryPath);
    }

    private void UpdateLocationRows()
    {
        SetLocationRowState(
            DolphinExecutableCompleteIcon,
            DolphinExecutableWarningIcon,
            DolphinExecutableChangeButton,
            SettingsService.DOLPHIN_LOCATION.IsValid() && !string.IsNullOrWhiteSpace(DolphinPaths.ExecutablePath)
        );
        SetLocationRowState(
            GameLocationCompleteIcon,
            GameLocationWarningIcon,
            GameLocationChangeButton,
            SettingsService.GAME_LOCATION.IsValid()
                && !string.IsNullOrWhiteSpace(SettingsService.Get<string>(SettingsService.GAME_LOCATION))
        );
        SetLocationRowState(
            DolphinUserFolderCompleteIcon,
            DolphinUserFolderWarningIcon,
            DolphinUserFolderChangeButton,
            SettingsService.USER_FOLDER_PATH.IsValid()
        );

        LocationWarningIcon.IsVisible = !SettingsService.PathsSetupCorrectly();
        DolphinExecutableValueText.Text =
            ManagedDolphin.IsActive ? ManagedDolphinText()
            : string.IsNullOrWhiteSpace(DolphinPaths.ExecutablePath) ? GetDolphinExecutableHelperText()
            : DolphinPaths.ExecutablePath;
        UpdateManagedDolphinActions();
        DolphinExecutableOpenButton.IsVisible = !OperatingSystem.IsLinux() || IsConfiguredExecutableFile(DolphinPaths.ExecutablePath);
        DolphinExecutableOpenButton.IsEnabled =
            DolphinExecutableOpenButton.IsVisible && CanOpenContainingFolder(DolphinPaths.ExecutablePath);
        GameLocationOpenButton.IsEnabled = CanOpenContainingFolder(SettingsService.Get<string>(SettingsService.GAME_LOCATION));
        UpdateGameFileDetails();
        DolphinUserFolderValueText.Text = DolphinPaths.ConfiguredUserFolderPath is { Length: > 0 } userFolder
            ? userFolder
            : t("helper_text.dolphin_user_folder");
        DolphinUserFolderOpenButton.IsEnabled = (
            !string.IsNullOrWhiteSpace(DolphinPaths.UserFolderPath) && fileSystem.Directory.Exists(DolphinPaths.UserFolderPath)
        );
    }

    private string ManagedDolphinText()
    {
        var version = ManagedDolphin.Kind == ManagedDolphinKind.Portable ? ManagedDolphin.InstalledVersion : null;
        return version is null ? t("onboarding.managed_dolphin_label") : $"{t("onboarding.managed_dolphin_label")} · {version}";
    }

    private void UpdateManagedDolphinActions()
    {
        var canManage = ManagedDolphin.Kind is ManagedDolphinKind.Portable or ManagedDolphinKind.Flatpak;
        ManageDolphinButton.IsVisible = canManage && !ManagedDolphin.IsActive;
        RemoveManagedDolphinButton.IsVisible =
            ManagedDolphin.Kind == ManagedDolphinKind.Portable && ManagedDolphin.IsInstalled && ManagedDolphin.CanRemove;
        ManagedDolphinActions.IsVisible = ManageDolphinButton.IsVisible || RemoveManagedDolphinButton.IsVisible;
    }

    private async void ManageDolphin_OnClick(object? sender, RoutedEventArgs e)
    {
        var confirmed = await new YesNoWindow()
            .SetMainText(t("onboarding.managed_dolphin_switch"))
            .SetExtraText(t("onboarding.managed_dolphin_switch_question"))
            .AwaitAnswer();
        if (!confirmed)
            return;

        // Read the current Dolphin's data folders before the switch points the settings elsewhere.
        var sourceWii = SettingsService.USER_FOLDER_PATH.IsValid() ? DolphinPaths.WiiFolderPath : null;
        var sourceConfig = SettingsService.USER_FOLDER_PATH.IsValid() ? DolphinPaths.ConfigFolderPath : null;
        // The switch points the settings at the managed Dolphin before the import; a failure goes back to the user's own.
        // The snapshot also restores paths that were empty (the validators reject "") or on an unplugged drive.
        var onboarding = Services.GetRequiredService<IOnboardingService>();
        var previousSettings = onboarding.CaptureFrontendSettings();
        var wasManaged = ManagedDolphin.IsActive;
        // An already installed managed Dolphin keeps its own saves; only a fresh one gets the other Dolphin's data.
        var wasInstalled = ManagedDolphin.IsInstalled;

        var window = new ProgressWindow(t("onboarding.dolphin_installing_title"));
        OperationResult result;
        try
        {
            window.Show();
            var progress = new Progress<ManagedDolphinProgress>(value =>
            {
                window.SetExtraText(value.Message);
                window.UpdateProgress(value.Percent);
            });
            result = wasInstalled ? ManagedDolphin.Activate() : await ManagedDolphin.InstallAsync(progress);
            if (result.IsSuccess && !wasInstalled && sourceWii is not null && sourceConfig is not null)
                result = await Task.Run(() => ManagedDolphin.ImportUserData(sourceWii, sourceConfig));
        }
        finally
        {
            window.Close();
        }

        if (result.IsFailure && !wasManaged)
            onboarding.RestoreFrontendSettings(previousSettings);

        UpdateLocationRows();
        if (result.IsFailure)
        {
            await new MessageBoxWindow()
                .SetMessageType(MessageBoxWindow.MessageType.Error)
                .SetTitleText(t("onboarding.dolphin_install_failed"))
                .SetInfoText(result.Error.Message)
                .ShowDialog();
            return;
        }

        RefreshLicensesAfterDolphinChange();
    }

    private async void RemoveManagedDolphin_OnClick(object? sender, RoutedEventArgs e)
    {
        var size = await Task.Run(ManagedDolphin.GetInstalledSize);
        var confirmed = await new YesNoWindow()
            .SetMainText(t("onboarding.managed_dolphin_remove"))
            .SetExtraText(t("onboarding.managed_dolphin_remove_question", new { size = $"{size / (1024d * 1024d):0} MB" }))
            .AwaitAnswer();
        if (!confirmed)
            return;

        var result = await Task.Run(ManagedDolphin.Remove);
        UpdateLocationRows();
        if (result.IsFailure)
        {
            await new MessageBoxWindow()
                .SetMessageType(MessageBoxWindow.MessageType.Error)
                .SetTitleText(t("onboarding.managed_dolphin_remove"))
                .SetInfoText(result.Error.Message)
                .ShowDialog();
        }
    }

    private static void RefreshLicensesAfterDolphinChange()
    {
        var layout = ViewUtils.GetLayout();
        layout.UpdateSidebarProfile();
        layout.UpdateFriendCount();
    }

    private static void SetLocationRowState(PathIcon completeIcon, PathIcon warningIcon, SettingsButton changeButton, bool isValid)
    {
        completeIcon.IsVisible = isValid;
        warningIcon.IsVisible = !isValid;
        changeButton.Tone = isValid ? ActionButtonTone.Secondary : ActionButtonTone.Brand;
    }

    private bool CanOpenContainingFolder(string filePath)
    {
        try
        {
            var unquotedPath = filePath.Trim().Trim('\'', '"');
            var folderPath = fileSystem.Path.GetDirectoryName(fileSystem.Path.GetFullPath(unquotedPath));
            return !string.IsNullOrWhiteSpace(folderPath) && fileSystem.Directory.Exists(folderPath);
        }
        catch
        {
            return false;
        }
    }

    private bool IsConfiguredExecutableFile(string value) =>
        !string.IsNullOrWhiteSpace(value.Trim().Trim('\'', '"')) && fileSystem.File.Exists(value.Trim().Trim('\'', '"'));

    /// <summary>An installed launcher's data belongs next to it, so that folder is nothing to reset although it had to be saved.</summary>
    private bool CanResetAppData => ApplicationData.IsCustom && (ApplicationData.PortableFolderPath is not null || !Placement.IsPlaced);

    private void UpdateAppDataLocationUi()
    {
        var statusText =
            _isMovingAppData ? t("status.data_folder.moving")
            : CanResetAppData ? t("status.data_folder.custom")
            : string.Empty;

        AppDataLocationStatus.Text = statusText;
        AppDataLocationStatus.IsVisible = !string.IsNullOrEmpty(statusText);
        AppDataLocationChangeButton.IsEnabled = !_isMovingAppData;
        AppDataLocationResetButton.IsEnabled = !_isMovingAppData && CanResetAppData;
        AppDataLocationOpenButton.IsEnabled = !_isMovingAppData;
        UpdatePortableRow();
        ToolTip.SetTip(AppDataLocationResetButton, ApplicationData.DefaultDirectoryPath);
    }

    private void UpdatePortableRow()
    {
        var folder = ApplicationData.PortableFolderPath;
        PortableStatusText.Text =
            folder is null ? t("portable.description")
            : ApplicationData.IsCustom ? t("portable.data_elsewhere", new { path = folder })
            : t("portable.active", new { path = folder });
        PortableOpenButton.IsVisible = folder is not null;
        // A portable launcher keeps its files with it. Only where they were put elsewhere earlier, this leads back.
        AppDataLocationRow.IsVisible = folder is null || ApplicationData.IsCustom;
        MakePortableButton.IsVisible = Placement.CanMakePortable;
        MakePortableButton.IsEnabled = !_isMovingAppData;
        InstallButton.IsVisible = Placement.CanInstall;
        InstallButton.IsEnabled = !_isMovingAppData;
        PortableRow.IsVisible = folder is not null || Placement.CanMakePortable;
    }

    private void PortableOpen_OnClick(object sender, RoutedEventArgs e)
    {
        if (ApplicationData.PortableFolderPath is { } folder)
            FilePicker.OpenFolder(folder);
    }

    private void MakePortable_OnClick(object sender, RoutedEventArgs e) => ChangePlacement(LauncherPlacementMode.Portable);

    private void Install_OnClick(object sender, RoutedEventArgs e) => ChangePlacement(LauncherPlacementMode.Installed);

    private async void ChangePlacement(LauncherPlacementMode mode)
    {
        if (_isMovingAppData)
            return;
        await PlacementChange.RunAsync(mode, SetAppDataLocationBusyState);
        UpdateAppDataLocationUi();
    }

    private void SetAppDataLocationBusyState(bool isBusy)
    {
        MakePortableButton.IsEnabled = !isBusy;
        InstallButton.IsEnabled = !isBusy;
        _isMovingAppData = isBusy;
        AppDataLocationChangeButton.IsEnabled = !isBusy;
        AppDataLocationResetButton.IsEnabled = !isBusy && CanResetAppData;
        AppDataLocationOpenButton.IsEnabled = !isBusy;
        if (isBusy)
        {
            AppDataLocationStatus.Text = t("status.data_folder.moving");
            AppDataLocationStatus.IsVisible = true;
        }
    }

    private async void AppDataLocationChange_OnClick(object sender, RoutedEventArgs e)
    {
        if (_isMovingAppData)
            return;

        if (await DataRelocation.ChangeAsync(SetAppDataLocationBusyState))
            UpdateLocationRows();
        UpdateAppDataLocationUi();
    }

    private async void AppDataLocationReset_OnClick(object sender, RoutedEventArgs e)
    {
        if (_isMovingAppData || !CanResetAppData)
            return;

        if (await DataRelocation.MoveAsync(ApplicationData.DefaultDirectoryPath, SetAppDataLocationBusyState))
            UpdateLocationRows();
        UpdateAppDataLocationUi();
    }

    private async Task<string?> ResolveSelectedFolderPathAsync(IStorageFolder? folder)
    {
        if (folder == null)
            return null;

        var resolved = StoragePaths.TryResolveLocalPath(folder);
        if (!string.IsNullOrWhiteSpace(resolved))
            return resolved;

        await ShowFolderSelectionErrorAsync();
        return null;
    }

    private Task ShowFolderSelectionErrorAsync()
    {
        return new MessageBoxWindow()
            .SetMessageType(MessageBoxWindow.MessageType.Error)
            .SetTitleText(t("message_error.data_folder_move.title"))
            .SetInfoText("Luminous & Classic Launcher couldn't resolve the selected folder. Please choose a different location.")
            .ShowDialog();
    }
}
