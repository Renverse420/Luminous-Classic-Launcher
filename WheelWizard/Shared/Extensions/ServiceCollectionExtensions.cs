using System.Text.Json;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Refit;
using WheelWizard.Shared.Services;

namespace WheelWizard.Shared;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddWhWzRefitApi<T>(
        this IServiceCollection services,
        string baseAddress,
        JsonSerializerOptions? options = null
    )
        where T : class
    {
        services.TryAddSingleton<OutgoingRequests>();
        services.TryAddTransient<OutgoingRequestHandler>();
        services
            .AddRefitClient<T>(new() { ContentSerializer = new SystemTextJsonContentSerializer(options ?? JsonSerializerOptions.Default) })
            .ConfigureHttpClient(
                (sp, client) =>
                {
                    client.ConfigureWheelWizardClient(sp);

                    client.BaseAddress = new(baseAddress);
                }
            )
            // The first handler is the outermost one: it has to go around the retries.
            .AddHttpMessageHandler<OutgoingRequestHandler>()
            .AddStandardResilienceHandler();

        return services;
    }
}
