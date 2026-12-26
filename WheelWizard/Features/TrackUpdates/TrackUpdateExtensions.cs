using WheelWizard.CustomDistributions;

namespace WheelWizard.TrackUpdates;

public static class TrackUpdateExtensions
{
    public static IServiceCollection AddTrackUpdates(this IServiceCollection services)
    {
        services.AddHttpClient(
            TrackUpdateService.ClientName,
            client => client.DefaultRequestHeaders.UserAgent.ParseAdd("LuminousClassicLauncher")
        );
        services.AddSingleton<ITrackUpdateService, TrackUpdateService>();
        return services;
    }

    /// <summary>
    /// The newest tracks, in a progress window that only shows up when there are any. If it doesn't work out, or somebody presses Cancel,
    /// everything goes on with the tracks that are there.
    /// </summary>
    public static async Task BringUpToDateAsync(
        this ITrackUpdateService tracks,
        PackDefinition pack,
        IDistributionOperationPresentation presentation
    )
    {
        if (await tracks.FindAsync(pack) is { } update)
            await presentation.RunAsync($"{update.Name} for {pack.Title}", operation => tracks.InstallAsync(pack, update, operation));
    }
}
