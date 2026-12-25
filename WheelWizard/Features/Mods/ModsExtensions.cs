using WheelWizard.Mods.GameBanana;
using WheelWizard.Shared.Services;

namespace WheelWizard.Mods;

public static class ModsExtensions
{
    /// <summary>For tests: a server that answers like GameBanana.</summary>
    public const string GameBananaUrlEnvironmentVariable = "LCL_GAMEBANANA_URL";

    public static IServiceCollection AddMods(this IServiceCollection services)
    {
        services.AddSingleton<IModLibrary, ModLibrary>();
        services.AddSingleton<IModInstaller, ModInstaller>();
        services.AddSingleton<IModPlacer, ModPlacer>();
        services.AddSingleton<IMyStuffSetting, MyStuffSetting>();
        services.AddSingleton<IModPrompts, Presentation.ModPrompts>();
        services.AddSingleton<IModLaunch, ModLaunch>();

        var url = Environment.GetEnvironmentVariable(GameBananaUrlEnvironmentVariable) is { Length: > 0 } testUrl
            ? testUrl
            : "https://gamebanana.com";
        services.AddSingleton(new GameBananaAddress(url));
        services.AddWhWzRefitApi<IGameBananaApi>(url);
        services.AddSingleton<IGameBananaMods, GameBananaMods>();
        services.AddHttpClient(
            ModPictures.ClientName,
            (provider, client) =>
            {
                client.ConfigureWheelWizardClient(provider);
                client.Timeout = TimeSpan.FromSeconds(10);
                client.MaxResponseContentBufferSize = ModPictures.MaxBytes;
            }
        );
        services.AddSingleton<IModPictures, ModPictures>();
        services.AddSingleton<Presentation.ModActions>();
        return services;
    }
}
