using WheelWizard.CustomDistributions;

namespace WheelWizard.TrackUpdates;

public static class TrackUpdateExtensions
{
    public static IServiceCollection AddTrackUpdates(this IServiceCollection services)
    {
        services.AddHttpClient(
            TrackUpdateService.ClientName,
            client =>
            {
                client.DefaultRequestHeaders.UserAgent.ParseAdd("LuminousClassicLauncher");
                client.Timeout = TimeSpan.FromSeconds(30);
            }
        );
        services.AddSingleton<ITrackUpdateService, TrackUpdateService>();
        return services;
    }

    /// <summary>
    /// The newest tracks, in a progress window that only shows up when there are any. If it doesn't work out, or somebody presses Cancel,
    /// a note says so and everything goes on with the tracks that are there. A failure only when those are a mixture of two updates and
    /// can't be put right now: nobody may play or copy that.
    /// </summary>
    public static async Task<OperationResult> BringUpToDateAsync(
        this ITrackUpdateService tracks,
        PackDefinition pack,
        IDistributionOperationPresentation presentation
    )
    {
        if (await tracks.FindAsync(pack) is { } update)
        {
            var result = await presentation.RunAsync(
                $"{update.Name} for {pack.Title}",
                operation => tracks.InstallAsync(pack, update, operation)
            );
            if (result.IsFailure)
                presentation.Warn(result.Error.Message);
        }

        return tracks.TakeBackHalfInstalled(pack)
            ? Ok()
            : Fail($"{pack.Title}'s tracks have to be put in order first, but a game or Dolphin is still open. Close it and try again.");
    }
}
