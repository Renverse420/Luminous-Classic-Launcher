using WheelWizard.CustomDistributions;
using WheelWizard.Settings;
using WheelWizard.Settings.Types;

namespace WheelWizard.Native;

/// <summary>The per-pack "Play with" setting: Dolphin, or the pack's native PC build (WiiCompiled).</summary>
public static class NativePlay
{
    public const string Dolphin = "dolphin";
    public const string Native = "native";

    public static Setting<string> SettingOf(ISettingsManager settings, PackDefinition pack) =>
        pack.Id == PackId.Classic ? settings.CLASSIC_PLAY_WITH : settings.LUMINOUS_PLAY_WITH;

    /// <summary>Native is chosen and this PC can run it.</summary>
    public static bool IsChosen(ISettingsManager settings, INativeBuildService native, PackDefinition pack) =>
        native.IsSupported && settings.Get(SettingOf(settings, pack)) == Native;
}
