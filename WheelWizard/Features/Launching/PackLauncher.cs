using WheelWizard.CustomDistributions;
using WheelWizard.Models.Enums;
using WheelWizard.Mods;
using WheelWizard.Native;
using WheelWizard.Settings;
using WheelWizard.TrackUpdates;

namespace WheelWizard.Launching;

/// <summary>Play, install and update for one pack. Play starts Dolphin, or the pack's native build when that is chosen.</summary>
public sealed class PackLauncher(
    PackDefinition pack,
    IPackLaunchService launch,
    ICustomDistributionSingletonService distributions,
    IDistributionOperationPresentation presentation,
    INativeBuildService native,
    IModLaunch mods,
    ITrackUpdateService tracks,
    ISettingsManager settings
) : ILauncher
{
    public PackDefinition Pack => pack;

    public string GameTitle => pack.Title;

    public bool PlaysNative => NativePlay.IsChosen(settings, native, pack);

    public async Task<OperationResult> Launch()
    {
        // First, because mods can be made for the pack's own tracks. Without them the game starts with the tracks that are there
        var current = await tracks.BringUpToDateAsync(pack, presentation);
        if (current.IsFailure)
            return current;
        var prepared = await mods.PrepareAsync(pack);
        if (prepared.IsFailure)
            return prepared;
        return await (PlaysNative ? LaunchNativeAsync() : launch.LaunchAsync(pack));
    }

    private async Task<OperationResult> LaunchNativeAsync()
    {
        await BringDlssUpToDateAsync();
        await native.CheckLoginCodeAsync(pack);
        if (native.GetStatus(pack).State != NativeBuildState.Ready)
        {
            var built = await presentation.RunAsync(
                $"Building {pack.Title} for this {NativePlay.Computer}",
                operation => native.BuildAsync(pack, operation)
            );
            var status = native.GetStatus(pack);
            if (built.IsFailure)
            {
                // Only something new in the launcher was to be built in: the game that is there plays as it did before
                if (status.State != NativeBuildState.Ready)
                    return built;
                presentation.Warn(
                    $"{pack.Title} starts as it was built before: building it again failed. {built.Error.Message.Split('\n')[0]}"
                );
                return native.Launch(pack);
            }
            // A cancelled build ends without an error; nothing to start then.
            if (status.State != NativeBuildState.Ready)
                return Ok();
            if (NativePlay.NoteAfterBuild(pack, status) is { } note)
                presentation.Warn(note);
        }
        return native.Launch(pack);
    }

    /// <summary>NVIDIA's files, should they be missing though DLSS is on. The game plays without them, too: if they can't be had, a note says so.</summary>
    private async Task BringDlssUpToDateAsync()
    {
        if (!native.NeedsDlssFiles)
            return;
        var result = await presentation.RunAsync("Downloading NVIDIA DLSS", native.GetDlssFilesAsync);
        if (result.IsFailure)
            presentation.Warn($"The game starts without DLSS. {result.Error.Message}");
    }

    public Task<OperationResult> Install() => presentation.RunAsync(distributions.Get(pack), DistributionAction.Install);

    public Task<OperationResult> Update() => presentation.RunAsync(distributions.Get(pack), DistributionAction.Update);

    public Task<TrackUpdate?> FindNewTracks() => tracks.FindAsync(pack);

    public async Task<OperationResult> UpdateTracks(TrackUpdate update)
    {
        var cancelled = false;
        var result = await presentation.RunAsync(
            $"{update.Name} for {pack.Title}",
            async operation =>
            {
                var installed = await tracks.InstallAsync(pack, update, operation);
                cancelled = installed.IsFailure && operation.CancellationToken.IsCancellationRequested;
                return installed;
            }
        );
        // Whoever pressed Cancel doesn't have to be told
        return cancelled ? Ok() : result;
    }

    public async Task<WheelWizardStatus> GetCurrentStatus()
    {
        var result = await distributions.Get(pack).GetCurrentStatusAsync();
        return result.IsSuccess ? result.Value : WheelWizardStatus.NotInstalled;
    }
}
