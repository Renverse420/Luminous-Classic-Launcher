using WheelWizard.CustomDistributions;
using WheelWizard.Settings;
using WheelWizard.Settings.Types;

namespace WheelWizard.Native;

/// <summary>The per-pack "Play with" setting: Dolphin, or the pack's native build for this computer (WiiCompiled).</summary>
public static class NativePlay
{
    public const string Dolphin = "dolphin";
    public const string Native = "native";

    public static Setting<string> SettingOf(ISettingsManager settings, PackDefinition pack) =>
        pack.Id == PackId.Classic ? settings.CLASSIC_PLAY_WITH : settings.LUMINOUS_PLAY_WITH;

    /// <summary>What the native version is called on this system.</summary>
    public static string Name => $"Native {Computer}";

    public static string Computer => OperatingSystem.IsMacOS() ? "Mac" : "PC";

    /// <summary>Native is chosen and this computer can run it.</summary>
    public static bool IsChosen(ISettingsManager settings, INativeBuildService native, PackDefinition pack) =>
        native.IsSupported && settings.Get(SettingOf(settings, pack)) == Native;

    /// <summary>One of the packs is played like that. If not, what is only in the native version (<see cref="DlssSource"/>) doesn't show yet.</summary>
    public static bool IsChosenForAny(ISettingsManager settings, INativeBuildService native) =>
        Packs.All.Any(pack => IsChosen(settings, native, pack));
}
