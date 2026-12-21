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
        services.AddSingleton<IPackReleaseService, PackReleaseService>();
        services.AddSingleton<ICustomDistributionPaths, CustomDistributionPaths>();
        services.AddSingleton<ICustomDistributionSingletonService, CustomDistributionSingletonService>();
        services.AddSingleton<ISdCardInstaller, SdCardInstaller>();
        services.AddSingleton<WheelWizard.Native.INativeBuildService, WheelWizard.Native.NativeBuildService>();
        return services;
    }
}
