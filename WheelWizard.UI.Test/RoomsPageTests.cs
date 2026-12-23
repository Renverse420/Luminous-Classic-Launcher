using System.IO.Abstractions;
using System.Net;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Testably.Abstractions.Testing;
using WheelWizard.ApplicationData;
using WheelWizard.RrRooms;
using WheelWizard.RrRooms.Views;
using WheelWizard.Settings;
using WheelWizard.Shared.Polling;
using WheelWizard.Shared.Services;
using WheelWizard.Views.Components;
using WheelWizard.Views.Shell.Navigation;

namespace WheelWizard.UI.Test;

public class RoomsPageTests
{
    private const string OneRoom = """
        { "rooms": [ { "mode": "vs_666", "state": "racing", "players": 2, "members": [] } ], "searching": [] }
        """;

    [AvaloniaTheory]
    [InlineData(HttpStatusCode.OK, "{}", "Nobody is on Direct Connection")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "", "Can't reach the room list")]
    [InlineData(HttpStatusCode.OK, OneRoom, null)]
    public async Task DirectConnection_WithoutRooms_SaysWhy(HttpStatusCode status, string body, string? emptyTitle)
    {
        var fileSystem = new MockFileSystem();
        var directory = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "launcher-ui-rooms");
        fileSystem.Directory.CreateDirectory(directory);
        var location = Substitute.For<IApplicationDataLocation>();
        location.DirectoryPath.Returns(directory);
        var registrations = new ServiceCollection();
        registrations.AddWheelWizardServices(location);
        registrations.AddSingleton<IFileSystem>(fileSystem);
        registrations.AddTransient(typeof(IApiCaller<>), typeof(ApplicationCompositionTests.OfflineApiCaller<>));
        await using var services = registrations.BuildServiceProvider();
        services.GetRequiredService<ISettingsStartupInitializer>().Initialize();
        using var directRooms = new AnsweredDirectRooms(status, body);
        await directRooms.Refresh();
        var page = new RoomsPage(
            services.GetRequiredService<INavigationService>(),
            services.GetRequiredService<LiveRoomsService>(),
            directRooms
        );
        using var window = new UiTestWindow { Content = page };
        window.Show();

        page.FindControl<SegmentedControl>("RoomSourceTabs")!.SelectedIndex = 2;
        window.UpdateLayout();

        var empty = page.FindControl<EmptyPageInfo>("EmptyDirectRoomsView")!;
        Assert.Equal(emptyTitle is not null, empty.IsVisible);
        Assert.Equal(emptyTitle is null, page.FindControl<Control>("DirectRoomsContainer")!.IsVisible);
        if (emptyTitle is not null)
            Assert.Equal(emptyTitle, empty.Title);
        // A heading only stands over a list that has something in it.
        Assert.False(page.FindControl<Control>("DirectSearchingHeading")!.IsVisible);
        Assert.Equal(emptyTitle is null, page.FindControl<Control>("DirectRoomsHeading")!.IsVisible);

        page.FindControl<SegmentedControl>("RoomSourceTabs")!.SelectedIndex = 0;
        Assert.False(empty.IsVisible);
    }

    private sealed class AnsweredDirectRooms(HttpStatusCode status, string body)
        : DirectRoomsService(
            new Clients(status, body),
            new RoomPresence(),
            Substitute.For<IPollingScheduler>(),
            System.TimeProvider.System,
            NullLogger<DirectRoomsService>.Instance
        )
    {
        public Task Refresh() => ExecuteTaskAsync(CancellationToken.None);
    }

    private sealed class Clients(HttpStatusCode status, string body) : HttpMessageHandler, IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }
}
