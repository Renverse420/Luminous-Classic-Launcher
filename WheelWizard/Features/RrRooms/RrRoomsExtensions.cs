using System.Text.Json;

namespace WheelWizard.RrRooms;

public static class RrRoomsExtensions
{
    public static IServiceCollection AddRrRooms(this IServiceCollection services)
    {
        services.AddWhWzRefitApi<IRwfcApi>(
            "https://rwfc.net",
            new() { PropertyNameCaseInsensitive = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }
        );

        services.AddSingleton<IRrRoomsSingletonService, RrRoomsSingletonService>();

        services.AddSingleton<LiveRoomsService>();
        services.AddSingleton<IRoomPresence, RoomPresence>();
        services.AddHttpClient(
            DirectRoomsService.ClientName,
            client =>
            {
                client.DefaultRequestHeaders.UserAgent.ParseAdd("LuminousClassicLauncher");
                client.Timeout = TimeSpan.FromSeconds(10);
            }
        );
        services.AddSingleton<DirectRoomsService>();

        return services;
    }
}
