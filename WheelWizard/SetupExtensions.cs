using WheelWizard.ApplicationData;
using WheelWizard.ApplicationLifecycle;
using WheelWizard.AutoUpdating;
using WheelWizard.Branding;
using WheelWizard.Changelog;
using WheelWizard.CustomCharacters;
using WheelWizard.CustomDistributions;
using WheelWizard.DiscImages;
using WheelWizard.DolphinInstaller;
using WheelWizard.GitHub;
using WheelWizard.Launching;
using WheelWizard.Localization;
using WheelWizard.MiiAnimations;
using WheelWizard.MiiImages;
using WheelWizard.Mods;
using WheelWizard.Onboarding;
using WheelWizard.RrRooms;
using WheelWizard.Settings;
using WheelWizard.Views.Shell;
using WheelWizard.WiiManagement;

namespace WheelWizard;

public static class SetupExtensions
{
    /// <summary>Composes feature services and their desktop presentation adapters.</summary>
    public static void AddWheelWizardServices(this IServiceCollection services, IApplicationDataLocation? applicationData = null)
    {
        services.AddSharedServices();
        services.AddApplicationData(applicationData);
        services.AddApplicationLifecycle();
        services.AddLaunching();
        services.AddDolphinInstaller();
        services.AddLocalization();
        services.AddSettings();
        services.AddCustomCharacters();
        services.AddAutoUpdating();
        services.AddBranding();
        services.AddGitHub();
        services.AddRrRooms();
        services.AddDiscImages();
        services.AddWiiManagement();
        services.AddMiiImages();
        services.AddMiiAnimations();
        services.AddCustomDistributionService();
        services.AddMods();
        services.AddChangelog();
        services.AddOnboarding();
        services.AddPresentation();
    }
}
