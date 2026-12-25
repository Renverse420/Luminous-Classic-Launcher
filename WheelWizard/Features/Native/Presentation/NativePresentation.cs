using WheelWizard.CustomDistributions;
using WheelWizard.Settings;
using WheelWizard.Settings.Views;
using WheelWizard.Shared.MessageTranslations;
using WheelWizard.Views.Dialogs;

namespace WheelWizard.Native.Presentation;

/// <summary>The steps between the native version and the person: building it (asking first when WiiCompiled isn't here yet), and choosing it for Play.</summary>
public interface INativePresentation
{
    /// <summary>Builds the pack's native version in a progress window; true when it is ready afterwards.</summary>
    Task<bool> BuildAsync(PackDefinition pack);

    /// <summary>
    /// "Play with: Native PC" or "Native Mac" (Home's switch, the Packs page): builds first when needed. Native stays chosen only with a finished build, so Play
    /// never starts a first build nobody agreed to; Dolphin otherwise. True when Play now starts the native version.
    /// </summary>
    Task<bool> ChooseNativeAsync(PackDefinition pack);

    /// <summary>Play with Dolphin again.</summary>
    void ChooseDolphin(PackDefinition pack);

    /// <summary>After a build from the Build button: offers to play it from now on, when Play still starts Dolphin.</summary>
    Task OfferNativeAsync(PackDefinition pack);
}

public sealed class NativePresentation(
    INativeBuildService native,
    ISettingsManager settings,
    IDistributionOperationPresentation operations,
    ICustomDistributionSingletonService distributions
) : INativePresentation
{
    public async Task<bool> BuildAsync(PackDefinition pack)
    {
        if (native.DownloadMegabytes is > 0 and var megabytes)
        {
            var go = await new YesNoWindow()
                .SetMainText($"Build {pack.Title} for this {NativePlay.Computer}?")
                .SetExtraText(
                    $"The first build downloads WiiCompiled {NativeToolkitRelease.Tag} by patchzyy ({NativeToolkitRelease.ProjectUrl}, GPL-3.0; "
                        + $"{megabytes} MB), extracts the game from your disc image and needs about 6 GB free. It takes a few minutes; later builds about a minute. "
                        + (
                            OperatingSystem.IsMacOS()
                                ? "It uses Apple's Command Line Tools; macOS offers them if they aren't on this Mac yet. "
                                : ""
                        )
                        + "Unmodified PAL, NTSC-U, NTSC-J and NTSC-K (Korean) discs work. Online, the native version plays on Retro WFC and on "
                        + "Direct Connection, together with Dolphin and Wii players.\n\nIn the game, F10 "
                        + (OperatingSystem.IsMacOS() ? "(Fn+F10 on most Mac keyboards) " : "")
                        + "opens its settings: pick your controller or the keyboard there."
                )
                .SetButtonText("Build", t("action.cancel"))
                .AwaitAnswer();
            if (!go)
                return false;
        }
        var result = await operations.RunAsync(
            $"Building {pack.Title} for this {NativePlay.Computer}",
            operation => native.BuildAsync(pack, operation)
        );
        if (result.IsFailure)
            MessageTranslationHelper.ShowMessage(result.Error);
        return native.GetStatus(pack).State == NativeBuildState.Ready;
    }

    public async Task<bool> ChooseNativeAsync(PackDefinition pack)
    {
        if (!native.IsSupported)
            return false;
        if (distributions.Get(pack).InstalledVersion is null)
        {
            MessageTranslationHelper.ShowMessage(Fail($"Install {pack.Title} first: the native version is built from the installed pack."));
            ChooseDolphin(pack);
            return false;
        }
        var ready = native.GetStatus(pack).State == NativeBuildState.Ready || await BuildAsync(pack);
        SettingsEditing.Set(settings, NativePlay.SettingOf(settings, pack), ready ? NativePlay.Native : NativePlay.Dolphin);
        return ready;
    }

    public void ChooseDolphin(PackDefinition pack) =>
        SettingsEditing.Set(settings, NativePlay.SettingOf(settings, pack), NativePlay.Dolphin);

    public async Task OfferNativeAsync(PackDefinition pack)
    {
        if (native.GetStatus(pack).State != NativeBuildState.Ready || NativePlay.IsChosen(settings, native, pack))
            return;
        var yes = await new YesNoWindow()
            .SetMainText($"Play {pack.Title} with the native version?")
            .SetExtraText(
                "Home's Play button then starts the program that was just built instead of Dolphin. Switch back any time with Home's "
                    + $"Dolphin | {NativePlay.Name} switch or in Settings > Packs."
            )
            .SetButtonText(NativePlay.Name, "Keep Dolphin")
            .AwaitAnswer();
        if (yes)
            SettingsEditing.Set(settings, NativePlay.SettingOf(settings, pack), NativePlay.Native);
    }
}
