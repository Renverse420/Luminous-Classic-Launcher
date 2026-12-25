using WheelWizard.CustomDistributions;
using WheelWizard.Models.Enums;
using WheelWizard.Mods;
using WheelWizard.Native;
using WheelWizard.Settings;

namespace WheelWizard.Launching;

/// <summary>Play, install and update for one pack. Play starts Dolphin, or the pack's native build when that is chosen.</summary>
public sealed class PackLauncher(
    PackDefinition pack,
    IPackLaunchService launch,
    ICustomDistributionSingletonService distributions,
    IDistributionOperationPresentation presentation,
    INativeBuildService native,
    IModLaunch mods,
    ISettingsManager settings
) : ILauncher
{
    public PackDefinition Pack => pack;

    public string GameTitle => pack.Title;

    public bool PlaysNative => NativePlay.IsChosen(settings, native, pack);

    public async Task<OperationResult> Launch()
    {
        var prepared = await mods.PrepareAsync(pack);
        if (prepared.IsFailure)
            return prepared;
        return await (PlaysNative ? LaunchNativeAsync() : launch.LaunchAsync(pack));
    }

    private async Task<OperationResult> LaunchNativeAsync()
    {
        await native.CheckLoginCodeAsync(pack);
        if (native.GetStatus(pack).State != NativeBuildState.Ready)
        {
            var built = await presentation.RunAsync(
                $"Building {pack.Title} for this {NativePlay.Computer}",
                operation => native.BuildAsync(pack, operation)
            );
            if (built.IsFailure)
                return built;
            // A cancelled build ends without an error; nothing to start then.
            if (native.GetStatus(pack).State != NativeBuildState.Ready)
                return Ok();
        }
        return native.Launch(pack);
    }

    public Task<OperationResult> Install() => presentation.RunAsync(distributions.Get(pack), DistributionAction.Install);

    public Task<OperationResult> Update() => presentation.RunAsync(distributions.Get(pack), DistributionAction.Update);

    public async Task<WheelWizardStatus> GetCurrentStatus()
    {
        var result = await distributions.Get(pack).GetCurrentStatusAsync();
        return result.IsSuccess ? result.Value : WheelWizardStatus.NotInstalled;
    }
}
