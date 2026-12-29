using WheelWizard.CustomDistributions;
using WheelWizard.Settings;
using WheelWizard.Settings.Views;
using WheelWizard.Shared.MessageTranslations;
using WheelWizard.Views.Dialogs;

namespace WheelWizard.Native.Presentation;

/// <summary>
/// The steps between the native version and the person: building it (asking first when WiiCompiled isn't here yet), choosing it for Play, and
/// NVIDIA DLSS in it.
/// </summary>
public interface INativePresentation
{
    /// <summary>Builds the pack's native version in a progress window; true when it was built.</summary>
    Task<bool> BuildAsync(PackDefinition pack);

    /// <summary>
    /// "Play with: Native PC" or "Native Mac" (Home's switch, the Packs page): builds first when needed. Native stays chosen only with a finished build, so Play
    /// never starts a first build nobody agreed to; Dolphin otherwise. A build of an earlier launcher version that still plays counts, too: Play asks about
    /// a new one. True when Play now starts the native version.
    /// </summary>
    Task<bool> ChooseNativeAsync(PackDefinition pack);

    /// <summary>Play with Dolphin again.</summary>
    void ChooseDolphin(PackDefinition pack);

    /// <summary>After a build from the Build button: offers to play it from now on, when Play still starts Dolphin.</summary>
    Task OfferNativeAsync(PackDefinition pack);

    /// <summary>
    /// Switches NVIDIA DLSS on or off, for both packs. Switching it on asks first and downloads NVIDIA's files. When that is cancelled or
    /// doesn't work, everything stays as it was.
    /// </summary>
    Task SwitchDlssAsync(bool on);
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
        var download =
            $"WiiCompiled by patchzyy, changed for the packs ({NativeToolkitRelease.ProjectUrl}, GPL-3.0; {native.DownloadMegabytes} MB)";
        if (native.DownloadMegabytes > 0 && native.GetStatus(pack).State != NativeBuildState.NotBuilt)
        {
            var again = await operations.AskAsync(
                $"Build {pack.Title} again with a newer WiiCompiled?",
                $"The launcher downloads {download}. This build takes a few minutes; later ones about a minute.",
                "Build",
                t("action.cancel")
            );
            if (again is not true)
                return false;
        }
        else if (native.DownloadMegabytes > 0)
        {
            var go = await new YesNoWindow()
                .SetMainText($"Build {pack.Title} for this {NativePlay.Computer}?")
                .SetExtraText(
                    $"The first build downloads {download}, extracts the game from your disc image and needs about 6 GB free. It takes a few minutes; "
                        + "later builds about a minute. "
                        + (
                            OperatingSystem.IsMacOS()
                                ? "It uses Apple's Command Line Tools; macOS offers them if they aren't on this Mac yet. "
                                : ""
                        )
                        + "Unmodified PAL, NTSC-U, NTSC-J and NTSC-K (Korean) discs work. Online, the native version plays on Retro WFC and on "
                        + "Direct Connection, together with Dolphin and Wii players.\n\nIn the game, F10 "
                        + (OperatingSystem.IsMacOS() ? "(Fn+F10 on most Mac keyboards) " : "")
                        + "opens its settings: pick your controller or the keyboard there. The game starts with 60 FPS; for as many as your screen "
                        + "shows, turn on Enhanced Frame Interpolation there or in Settings > Packs."
                        + (
                            native.CanUseDlss && !native.UsesDlss
                                ? "\n\nWith your NVIDIA RTX card the game can also use DLSS for a sharper picture: you can switch it on in Settings > Packs."
                                : ""
                        )
                )
                .SetButtonText("Build", t("action.cancel"))
                .AwaitAnswer();
            if (!go)
                return false;
        }
        var isBuilt = false; // a cancelled build ends without an error, and the game of before may still be there
        var result = await operations.RunAsync(
            $"Building {pack.Title} for this {NativePlay.Computer}",
            async operation =>
            {
                var built = await native.BuildAsync(pack, operation);
                isBuilt = built.IsSuccess;
                return built;
            }
        );
        if (result.IsFailure)
            MessageTranslationHelper.ShowMessage(result.Error);
        return isBuilt;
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
        var status = native.GetStatus(pack);
        var ready = status.State == NativeBuildState.Ready || status.CanWait || await BuildAsync(pack);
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

    public async Task SwitchDlssAsync(bool on)
    {
        if (on)
        {
            var accepted = await new YesNoWindow()
                .SetMainText("Use NVIDIA DLSS in the native version?")
                .SetExtraText(
                    "With DLSS your NVIDIA RTX card makes the picture sharper and smoother. It works in the native version of both packs, not in "
                        + "Dolphin.\n\n"
                        + (
                            NativePlay.IsChosenForAny(settings, native)
                                ? ""
                                : $"Play starts Dolphin now. To play with DLSS, also choose {NativePlay.Name} on Home.\n\n"
                        )
                        + $"The launcher downloads NVIDIA's files for it ({NvidiaDlssRelease.Pinned.Megabytes} MB) from NVIDIA's page on GitHub. "
                        + "They have a license that only an adult can accept: if you aren't one yet, ask your parents first.\n\n"
                        + "In the game, F10 opens the settings. There you can change the quality of DLSS or turn it off, pick NVIDIA's model for it, "
                        + "and turn on DLSS frame generation: pictures made by the card's AI, in place of the game's own ones above 60 FPS. Frame "
                        + "generation is off until you pick it: it needs an RTX 40 or 50 card and a screen with more than 60 Hz. The Resolution "
                        + "setting does nothing while DLSS is on."
                )
                .SetLink(NvidiaDlssRelease.Pinned.LicenseUrl, "Read NVIDIA's license")
                .SetButtonText("Accept and download", t("action.cancel"))
                .AwaitAnswer();
            if (!accepted)
                return;
        }
        var result = on
            ? await operations.RunAsync("Downloading NVIDIA DLSS", native.GetDlssFilesAsync)
            : await native.RemoveDlssFilesAsync();
        if (result.IsFailure)
            MessageTranslationHelper.ShowMessage(result.Error);
        else if (native.HasDlssFiles == on) // a cancelled download ends without an error
            SettingsEditing.Set(settings, settings.NATIVE_DLSS, on);
    }
}
