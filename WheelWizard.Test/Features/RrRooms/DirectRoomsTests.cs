using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using WheelWizard.CustomDistributions;
using WheelWizard.Models.RRInfo;
using WheelWizard.RrRooms;
using WheelWizard.Shared.Polling;

namespace WheelWizard.Test.Features.RrRooms;

public class DirectRoomsTests
{
    [Theory]
    [InlineData("vs_666", PackId.Luminous, "Luminous Redux VS")]
    [InlineData("vs_667", PackId.Luminous, "Luminous Redux Online TT")]
    [InlineData("bt_666", PackId.Luminous, "Luminous Redux Battle")]
    [InlineData("vs_668", PackId.Classic, "CTGP Classic VS")]
    [InlineData("vs_669", PackId.Classic, "CTGP Classic OTT")]
    [InlineData("bt_668", PackId.Classic, "CTGP Classic Battle")]
    public void PackModes_NameBothPacksRooms(string mode, PackId pack, string name)
    {
        Assert.Equal(pack, PackModes.PackOf(mode)!.Id);
        Assert.Equal(name, PackModes.Describe(mode));
    }

    [Theory]
    [InlineData("vs_10")]
    [InlineData("vs_875")]
    [InlineData("vs")]
    [InlineData(null)]
    public void OtherRooms_AreNoPacks(string? mode) => Assert.Null(PackModes.PackOf(mode));

    [Fact]
    public void RetroWfcRooms_AreFilteredByPack()
    {
        RrRoom Room(string? rk, string type = "anybody") =>
            new()
            {
                Id = rk ?? "private",
                Created = DateTime.UtcNow,
                Type = type,
                Suspend = false,
                Rk = rk,
                Players = [],
            };

        Assert.True(Room("vs_666").IsLuminousOrClassic);
        Assert.True(Room("vs_669").IsLuminousOrClassic);
        Assert.False(Room("vs_10").IsLuminousOrClassic);
        Assert.False(Room(null, "private").IsLuminousOrClassic);
        Assert.Equal("Other (vs_10)", Room("vs_10").GameMode);
        Assert.Equal("CTGP Classic VS", Room("vs_668").GameMode);
    }

    [Fact]
    public async Task TheRoomServersList_IsReadAndItsPlayersCountAsOnline()
    {
        const string json = """
            {"updated": "2026-12-21T12:00:00Z",
             "rooms": [{"id": "DC-0000ABCD", "mode": "vs_666", "players": 3, "closed": true, "state": "racing", "since": "2026-12-21T11:50:00Z",
                        "named": true, "members": [{"name": "Ren", "fc": "1111-2222-3333", "rating": 12345}, {"name": "Guest", "fc": "", "rating": null}]},
                       {"id": "DC-0000ABCE", "mode": "bt_668", "players": 2, "closed": false, "state": "open", "since": null, "named": false, "members": []}],
             "searching": [{"mode": "vs_667", "players": [{"name": "Solo", "fc": "4444-5555-6666", "rating": 5000}], "unnamed": 2}]}
            """;
        var presence = new RoomPresence();
        presence.Replace(["9999-9999-9999"]);
        using var service = new TestDirectRooms(new Responder(HttpStatusCode.OK, json), presence);

        await service.Refresh();

        Assert.True(service.IsReachable);
        Assert.Equal(2, service.Current.Rooms.Count);
        var room = service.Current.Rooms[0];
        Assert.Equal("Luminous Redux VS", room.ModeName);
        Assert.Equal("Racing", room.StateName);
        Assert.Equal("Ren, Guest", room.MemberNames);
        Assert.Equal("12345", room.Members[0].RatingDisplay);
        Assert.Equal("--", room.Members[1].RatingDisplay);
        Assert.Equal("Waiting for players", service.Current.Rooms[1].StateName);
        Assert.Equal("CTGP Classic Battle", service.Current.Rooms[1].ModeName);
        Assert.Equal(3, service.Current.Searching[0].Count);
        Assert.Equal("Solo, 2 without a name", service.Current.Searching[0].Names);
        Assert.Equal(8, service.PlayerCount);
        // Both sources count: the Retro WFC player is still online, the Direct Connection ones are too.
        Assert.True(presence.IsOnline("9999-9999-9999"));
        Assert.True(presence.IsOnline("1111-2222-3333"));
        Assert.True(presence.IsOnline("4444-5555-6666"));
    }

    [Fact]
    public async Task AnUnreachableServer_ShowsNoRooms_AndClearsItsPlayers()
    {
        var presence = new RoomPresence();
        presence.Replace(RoomPresence.DirectConnection, ["1111-2222-3333"]);
        using var service = new TestDirectRooms(new Responder(HttpStatusCode.ServiceUnavailable, ""), presence);

        await service.Refresh();

        Assert.False(service.IsReachable);
        Assert.Empty(service.Current.Rooms);
        Assert.False(presence.IsOnline("1111-2222-3333"));
    }

    private sealed class TestDirectRooms(HttpMessageHandler handler, IRoomPresence presence)
        : DirectRoomsService(
            new Clients(handler),
            presence,
            Substitute.For<IPollingScheduler>(),
            TimeProvider.System,
            NullLogger<DirectRoomsService>.Instance
        )
    {
        public Task Refresh() => ExecuteTaskAsync(CancellationToken.None);
    }

    private sealed class Clients(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class Responder(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }
}
