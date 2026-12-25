using System.IO.Abstractions;
using WheelWizard.ApplicationData.Placement;
using WheelWizard.Branding;
using WheelWizard.Shared.IO;
using WheelWizard.Shared.Platform;

namespace WheelWizard.ApplicationData;

public static class ApplicationDataComposition
{
    public static IServiceCollection AddApplicationData(this IServiceCollection services, IApplicationDataLocation? applicationData = null)
    {
        services.AddSingleton<ApplicationDataOperationGate>();
        services.AddSingleton<ILauncherPlacement, LauncherPlacement>();
        services.AddSingleton<ILauncherUninstaller, LauncherUninstaller>();
        services.AddSingleton<IPortablePaths, PortablePaths>();
        services.AddSingleton<IInstalledDataLocation>(provider =>
        {
            var fileSystem = provider.GetRequiredService<IFileSystem>();
            var environment = provider.GetRequiredService<IRuntimeEnvironment>();
            return new InstalledDataLocation(
                fileSystem,
                environment,
                CreateStore(fileSystem, environment, new(fileSystem, environment, ignorePortable: true))
            );
        });
        if (OperatingSystem.IsWindows())
        {
            services.AddSingleton<ILauncherShortcuts, WindowsLauncherShortcuts>();
            services.AddSingleton<IInstalledAppEntry>(provider => new WindowsInstalledAppEntry(
                provider.GetRequiredService<IBrandingSingletonService>()
            ));
        }
        else
        {
            if (OperatingSystem.IsMacOS())
                services.AddSingleton<ILauncherShortcuts, MacLauncherShortcuts>();
            else
                services.AddSingleton<ILauncherShortcuts, LinuxLauncherShortcuts>();
            services.AddSingleton<IInstalledAppEntry, NoInstalledAppEntry>();
        }
        if (applicationData != null)
            services.AddSingleton(applicationData);
        else
            services.AddSingleton(provider =>
                ApplicationDataComposition.CreateLocation(
                    provider.GetRequiredService<IFileSystem>(),
                    provider.GetRequiredService<IRuntimeEnvironment>()
                )
            );
        return services;
    }

    /// <summary>Creates the location before logging starts; the same instance is then registered in DI.</summary>
    public static IApplicationDataLocation CreateLocation(IFileSystem fileSystem, IRuntimeEnvironment environment)
    {
        var directories = new ApplicationDataDirectories(fileSystem, environment);
        var store = CreateStore(fileSystem, environment, directories);
        return new ApplicationDataLocation(fileSystem, directories, store, new DirectoryTransferService(fileSystem));
    }

    // The registry belongs to the user of this PC, so a portable copy keeps a changed data folder to itself.
    private static IApplicationDataLocationStore CreateStore(
        IFileSystem fileSystem,
        IRuntimeEnvironment environment,
        ApplicationDataDirectories directories
    ) =>
        environment.IsWindows && directories.PortableFolderPath is null
            ? new WindowsApplicationDataLocationStore()
            : new FileApplicationDataLocationStore(fileSystem, directories);
}
