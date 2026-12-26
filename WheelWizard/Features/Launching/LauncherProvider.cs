using WheelWizard.CustomDistributions;
using WheelWizard.Mods;
using WheelWizard.Native;
using WheelWizard.Settings;
using WheelWizard.TrackUpdates;

namespace WheelWizard.Launching;

/// <summary>Resolves the launcher of the pack the toggle on Home has selected, so no view has to work that out.</summary>
public interface ILauncherProvider
{
    ILauncher GetActiveLauncher();
    ILauncher GetLauncher(PackDefinition pack);
}

public class LauncherProvider(
    ICustomDistributionPaths paths,
    IPackLaunchService launch,
    ICustomDistributionSingletonService distributions,
    IDistributionOperationPresentation presentation,
    INativeBuildService native,
    IModLaunch mods,
    ITrackUpdateService tracks,
    ISettingsManager settings
) : ILauncherProvider
{
    public ILauncher GetActiveLauncher() => GetLauncher(paths.ActivePack);

    public ILauncher GetLauncher(PackDefinition pack) =>
        new PackLauncher(pack, launch, distributions, presentation, native, mods, tracks, settings);
}
