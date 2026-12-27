using WheelWizard.Models.Enums;
using WheelWizard.Settings.Types;

namespace WheelWizard.Settings;

public interface IWhWzSettingManager
{
    void RegisterSetting(IWhWzSetting setting);
    void SaveSettings(string configPath, IWhWzSetting invokingSetting);
    void LoadSettings(string configPath);

    /// <summary>The settings file exists but could not be read, so what the user had in it is unknown (and it is left untouched).</summary>
    bool HadLoadError { get; }
}

public interface IDolphinSettingManager
{
    void RegisterSetting(IDolphinSetting setting);
    void SaveSettings(string configDirectory, IDolphinSetting invokingSetting);
    void ReloadSettings(string configDirectory);
    void LoadSettings(string configDirectory);
}

public interface ISettingsProperties
{
    Setting<string> USER_FOLDER_PATH { get; }
    Setting<string> DOLPHIN_LOCATION { get; }
    Setting<string> GAME_LOCATION { get; }
    Setting<bool> DOLPHIN_MANAGED { get; }

    /// <summary>A Dolphin folder the launcher can't save in, but where the player says Dolphin can.</summary>
    Setting<string> DOLPHIN_FOLDER_ACCEPTED { get; }
    Setting<bool> ONBOARDING_COMPLETED { get; }

    Setting<bool> ONBOARDING_STARTED { get; }
    Setting<string> PORTABLE_FOLDER { get; }

    /// <summary>The number of the launcher's icon that the system was last told to show.</summary>
    Setting<int> SHOWN_ICON { get; }
    Setting<bool> FORCE_WIIMOTE { get; }
    Setting<bool> LAUNCH_WITH_DOLPHIN { get; }
    Setting<bool> LAUNCH_ON_STARTUP { get; }

    /// <summary>"luminous" or "classic": the pack Home plays, installs and updates.</summary>
    Setting<string> ACTIVE_PACK { get; }

    /// <summary>The pack XML's save choice (1 = the first), per pack.</summary>
    Setting<int> LUMINOUS_SAVE_CHOICE { get; }

    Setting<int> CLASSIC_SAVE_CHOICE { get; }

    /// <summary>"dolphin" or "native" (WiiCompiled's native build): how Play starts the pack, per pack.</summary>
    Setting<string> LUMINOUS_PLAY_WITH { get; }

    Setting<string> CLASSIC_PLAY_WITH { get; }

    /// <summary>Whether the native versions of both packs use NVIDIA DLSS.</summary>
    Setting<bool> NATIVE_DLSS { get; }
    Setting<int> FOCUSED_USER { get; }
    Setting<bool> ENABLE_ANIMATIONS { get; }
    Setting<bool> LOADING_MIIS { get; }
    Setting<bool> SIDEBAR_COLLAPSED { get; }
    Setting<double> SAVED_WINDOW_SCALE { get; }
    Setting<MarioKartWiiEnums.Regions> GAME_REGION { get; }
    Setting<string> WW_LANGUAGE { get; }
    Setting<string> NAND_ROOT_PATH { get; }
    Setting<string> LOAD_PATH { get; }
    Setting<bool> VSYNC { get; }
    Setting<int> INTERNAL_RESOLUTION { get; }
    Setting<bool> SHOW_FPS { get; }
    Setting<string> GFX_BACKEND { get; }
    Setting<string> MACADDRESS { get; }
    Setting<double> WINDOW_SCALE { get; }
    Setting<bool> RECOMMENDED_SETTINGS { get; }
}

public interface ISettingsManager : ISettingsProperties
{
    OperationResult<SettingsValidationReport> ValidateCorePathSettings();

    T Get<T>(Setting<T> setting);
    bool Set<T>(Setting<T> setting, T value, bool skipSave = false);
    ExtensionConfigurationInfo CheckExtensionConfiguration();
    bool PathsSetupCorrectly();
    bool DolphinPathsSetupCorrectly();

    /// <summary>The settings file exists but could not be read; every setting is at its default and says nothing about the user.</summary>
    bool SettingsFileUnreadable { get; }

    void LoadSettings();
}

public interface ISettingsStartupInitializer
{
    void Initialize();
}

public interface ISettingsLocalizationService
{
    void Initialize();
    void ApplyCurrentLanguage();
}
