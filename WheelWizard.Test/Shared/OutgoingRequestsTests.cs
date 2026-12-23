using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.DependencyInjection;
using Refit;
using WheelWizard.Branding;
using WheelWizard.Shared;
using WheelWizard.Shared.Services;

namespace WheelWizard.Test.Shared;

public sealed class OutgoingRequestsTests
{
    public interface ISilentApi
    {
        [Get("/anything")]
        Task<string> GetAsync();
    }

    [Fact]
    public async Task Closing_DoesNotWaitForAServerThatNeverAnswers()
    {
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        await using var provider = CreateProvider(((IPEndPoint)server.LocalEndpoint).Port);
        var request = provider.GetRequiredService<ISilentApi>().GetAsync();
        using var connection = await server.AcceptTcpClientAsync();

        var closing = Stopwatch.StartNew();
        provider.GetRequiredService<OutgoingRequests>().Cancel();
        await provider.DisposeAsync();

        Assert.InRange(closing.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(5));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
    }

    private static ServiceProvider CreateProvider(int port)
    {
        var services = new ServiceCollection();
        services.AddBranding();
        services.AddWhWzRefitApi<ISilentApi>($"http://127.0.0.1:{port}");
        return services.BuildServiceProvider();
    }
}
