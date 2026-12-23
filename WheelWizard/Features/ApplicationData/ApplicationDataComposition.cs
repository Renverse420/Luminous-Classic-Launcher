using System.IO.Abstractions;
using WheelWizard.ApplicationData.Placement;
using WheelWizard.Shared.IO;
using WheelWizard.Shared.Platform;

namespace WheelWizard.ApplicationData;

public static class ApplicationDataComposition
{
    public static IServiceCollection AddApplicationData(this IServiceCollection services, IApplicationDataLocation? applicationData = null)
    {
        services.AddSingleton<ApplicationDataOperationGate>();
        services.AddSingleton<ILauncherPlacement, LauncherPlacement>();
        services.AddSingleton<IPortablePaths, PortablePaths>();
        if (OperatingSystem.IsWindows())
            services.AddSingleton<ILauncherShortcuts, WindowsLauncherShortcuts>();
        else
            services.AddSingleton<ILauncherShortcuts, LinuxLauncherShortcuts>();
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
        // The registry belongs to the user of this PC, so a portable copy keeps a changed data folder to itself.
        IApplicationDataLocationStore store =
            environment.IsWindows && directories.PortableFolderPath is null
                ? new WindowsApplicationDataLocationStore()
                : new FileApplicationDataLocationStore(fileSystem, directories);
        return new ApplicationDataLocation(fileSystem, directories, store, new DirectoryTransferService(fileSystem));
    }
}
