namespace WheelWizard.Changelog;

public static class ChangelogExtensions
{
    public static IServiceCollection AddChangelog(this IServiceCollection services)
    {
        services.AddSingleton<IRemoteZip, RemoteZip>();
        services.AddSingleton<IPackChangelogService, PackChangelogService>();
        return services;
    }
}
