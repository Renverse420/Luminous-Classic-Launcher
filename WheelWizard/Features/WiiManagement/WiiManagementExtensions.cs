using WheelWizard.WiiManagement.Controllers;
using WheelWizard.WiiManagement.GameLicense;
using WheelWizard.WiiManagement.MiiManagement;

namespace WheelWizard.WiiManagement;

public static class WiiManagementExtensions
{
    public static IServiceCollection AddWiiManagement(this IServiceCollection services)
    {
        services.AddSingleton<IWiiRemoteConfigurationService, WiiRemoteConfigurationService>();
        services.AddSingleton<ISaveRegionService, SaveRegionService>();
        services.AddSingleton<IPackRatingReader, PackRatingReader>();
        services.AddSingleton<IMiiDbService, MiiDbService>();
        services.AddSingleton<IDefaultMiiLibrary, DefaultMiiLibrary>();
        services.AddSingleton<IGameNandLocator, GameNandLocator>();
        services.AddSingleton<IMiiRepositoryService, MiiRepositoryServiceService>();
        services.AddSingleton<IGameLicenseSingletonService, GameLicenseSingletonService>();
        return services;
    }
}
