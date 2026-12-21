namespace WheelWizard.Launching;

public static class LaunchingExtensions
{
    public static IServiceCollection AddLaunching(this IServiceCollection services)
    {
        services.AddSingleton<IPackLaunchDescriptor, PackLaunchDescriptor>();
        services.AddSingleton<IDolphinLaunchService, DolphinLaunchService>();
        services.AddSingleton<IPackLaunchService, PackLaunchService>();
        services.AddSingleton<ILauncherProvider, LauncherProvider>();
        return services;
    }
}
