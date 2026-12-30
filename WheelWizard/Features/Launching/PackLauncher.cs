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
        var status = native.GetStatus(pack);
        if (status.State == NativeBuildState.Ready)
        {
            if (status.HasOldLogin) // it stays as it was built, or couldn't be built again
                presentation.Warn($"Retro WFC may not let this build of {pack.Title} in. Settings > Packs, Rebuild makes a new one.");
            return native.Launch(pack);
        }

        // A download that isn't needed to play: the player says when
        if (status.CanWait && native.DownloadMegabytes is > 0 and var megabytes)
        {
            var answer = await presentation.AskAsync(
                $"Build {pack.Title} again with a newer WiiCompiled?",
                $"This launcher version has a newer one. It is a download of {megabytes} MB, and the build takes a few minutes. The game you have still "
                    + "plays"
                    + (status.HasOldLogin ? ", but Retro WFC has a new login code and may not let it in" : "")
                    + ". If you keep it, you can build the new one whenever you like: Settings > Packs, Rebuild.",
                "Download and build",
                "Play as it is"
            );
            if (answer is null)
                return Ok(); // closed: nothing starts, and the next Play asks again
            if (answer is false)
            {
                native.Postpone(pack);
                return native.Launch(pack);
            }
        }

        var cancelled = false;
        var built = await presentation.RunAsync(
            $"Building {pack.Title} for this {NativePlay.Computer}",
            async operation =>
            {
                var result = await native.BuildAsync(pack, operation);
                cancelled = result.IsFailure && operation.CancellationToken.IsCancellationRequested;
                return result;
            }
        );
        if (built.IsSuccess && !cancelled)
            return native.Launch(pack);

        // Only something new in the launcher was to be built in: the game that is there plays as it did before
        var now = native.GetStatus(pack);
        var stillPlays = now.State == NativeBuildState.Ready;
        if (cancelled)
        {
            if (stillPlays)
                presentation.Warn($"Nothing new was built. Play starts {pack.Title} as it was built before, until the launcher is closed.");
            return Ok();
        }
        if (!stillPlays)
            return built;
        presentation.Warn(
            $"{pack.Title} starts as it was built before: building it again failed. {built.Error!.Message.Split('\n')[0]}"
                + (now.HasOldLogin ? " Retro WFC may not let it in." : "")
        );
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
