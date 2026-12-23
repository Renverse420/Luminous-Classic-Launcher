using WheelWizard.ApplicationData;
using WheelWizard.ApplicationData.Presentation;
using WheelWizard.AutoUpdating;
using WheelWizard.AutoUpdating.Presentation;
using WheelWizard.CustomDistributions;
using WheelWizard.CustomDistributions.Presentation;
using WheelWizard.Launching;
using WheelWizard.Launching.Presentation;
using WheelWizard.MiiImages.Views;
using WheelWizard.Shared.Desktop.Polling;
using WheelWizard.Shared.Desktop.Storage;
using WheelWizard.Shared.Polling;
using WheelWizard.Shared.Services;
using WheelWizard.Views.DesignTime.Diagnostics;
using WheelWizard.Views.Dialogs;
using WheelWizard.Views.Shell;
using WheelWizard.Views.Shell.Navigation;
using WheelWizard.Views.Shell.Presentation;
using WheelWizard.Views.Shell.Startup;
using WheelWizard.Views.Shell.ViewModels;
using WheelWizard.Views.Themes;

namespace WheelWizard.Views.Shell;

public static class PresentationExtensions
{
    public static IServiceCollection AddPresentation(this IServiceCollection services)
    {
        services.AddSingleton<IPollingScheduler, AvaloniaPollingScheduler>();
        services.AddSingleton<DevelopmentRefreshService>();
        services.AddSingleton<IStorageProviderAccessor, DesktopStorageProviderAccessor>();
        services.AddSingleton<IDesktopExplorer, DesktopExplorer>();
        services.AddSingleton<IFilePickerService, FilePickerService>();
        services.AddSingleton<IApplicationDataRelocation, ApplicationDataRelocation>();
        services.AddSingleton<IPlacementChange, PlacementChange>();
        services.AddSingleton<IUninstallPrompt, UninstallPrompt>();
        services.AddSingleton<IDistributionPrompts, DistributionPrompts>();
        services.AddSingleton<IDolphinLaunchPresentation, DolphinLaunchPresentation>();
        services.AddSingleton<IUpdatePresentation, UpdatePresentation>();
        services.AddTransient<HomeViewModel>();
        services.AddSingleton<IHomePresentation, HomePresentation>();
        services.AddSingleton<IPageFactory, PageFactory>();
        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton<IModalFactory, ModalFactory>();
        services.AddSingleton<MiiControlThemes>();
        services.AddTransient<Layout>();
        services.AddSingleton<Func<Layout>>(provider => () => provider.GetRequiredService<Layout>());
        services.AddSingleton<IMainWindowService, MainWindowService>();
        services.AddSingleton<WindowAppearance>();
        services.AddSingleton<PackAppearance>();
        services.AddSingleton<IDesktopStartup, DesktopStartup>();
        services.AddSingleton<IManagedDolphinUpdatePrompt, ManagedDolphinUpdatePrompt>();
        services.AddTransient<AvaloniaLoggerAdapter>();
        services.AddSingleton<ILaunchPrompts, LaunchPrompts>();
        services.AddSingleton<IDistributionOperationPresentation, DistributionOperationPresentation>();
        services.AddSingleton<WheelWizard.Native.Presentation.INativePresentation, WheelWizard.Native.Presentation.NativePresentation>();
        return services;
    }
}
