using WheelWizard.TrackUpdates;

namespace WheelWizard.CustomDistributions;

public static class CustomDistributionsExtentions
{
    public static IServiceCollection AddCustomDistributionService(this IServiceCollection services)
    {
        services.AddHttpClient(
            PackReleaseService.ClientName,
            client =>
            {
                client.DefaultRequestHeaders.UserAgent.ParseAdd("LuminousClassicLauncher");
                client.Timeout = TimeSpan.FromSeconds(20);
            }
        );
        services
            .AddHttpClient(
                WheelWizard.Native.RetroWfcLogin.ClientName,
                client => client.DefaultRequestHeaders.UserAgent.ParseAdd("LuminousClassicLauncher")
            )
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddSingleton<IPackReleaseService, PackReleaseService>();
        services.AddSingleton<ICustomDistributionPaths, CustomDistributionPaths>();
        services.AddTrackUpdates();
        services.AddSingleton<ICustomDistributionSingletonService, CustomDistributionSingletonService>();
        services.AddSingleton<ISdCardInstaller, SdCardInstaller>();
        services.AddSingleton<WheelWizard.Native.IRetroWfcLogin, WheelWizard.Native.RetroWfcLogin>();
        services.AddSingleton<WheelWizard.Native.INvidiaDlss, WheelWizard.Native.NvidiaDlss>();
        services.AddSingleton<WheelWizard.Native.INativeMiis, WheelWizard.Native.NativeMiis>();
        services.AddSingleton<WheelWizard.Native.INativeBuildService, WheelWizard.Native.NativeBuildService>();
        return services;
    }
}
