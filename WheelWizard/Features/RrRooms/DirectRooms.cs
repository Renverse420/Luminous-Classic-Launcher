using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using WheelWizard.CustomDistributions;
using WheelWizard.Shared.Polling;

namespace WheelWizard.RrRooms;

/// <summary>One player of a Direct Connection room, as its host reported it (Mii name, friend code, VR or BR).</summary>
public sealed class DirectRoomMember
{
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("fc")]
    public string FriendCode { get; set; } = string.Empty;

    public int? Rating { get; set; }

    public string RatingDisplay => Rating?.ToString() ?? "--";
}

/// <summary>A Direct Connection worldwide room on the packs' room server.</summary>
public sealed class DirectRoom
{
    public string Id { get; set; } = string.Empty;

    /// <summary>The pool: kind and region, e.g. <c>vs_666</c> (Luminous VS) or <c>bt_668</c> (CTGP Classic battle).</summary>
    public string Mode { get; set; } = string.Empty;

    public int Players { get; set; }
    public bool Closed { get; set; }

    /// <summary>racing, voting, starting (closed before the vote) or open.</summary>
    public string State { get; set; } = string.Empty;

    public DateTimeOffset? Since { get; set; }

    /// <summary>Whether the host sent who plays; hosts on a beta before Luminous 113 / Classic v5 15 don't.</summary>
    public bool Named { get; set; }

    public List<DirectRoomMember> Members { get; set; } = [];

    public PackDefinition? Pack => PackModes.PackOf(Mode);
    public string ModeName => PackModes.Describe(Mode);

    public string StateName =>
        State switch
        {
            "racing" => Mode.StartsWith("bt", StringComparison.Ordinal) ? "In a battle" : "Racing",
            "voting" => "Voting",
            "starting" => "Getting ready",
            "open" => "Waiting for players",
            _ => Named ? State : "Voting or racing",
        };

    public string MemberNames =>
        Members.Count > 0 ? string.Join(", ", Members.Select(member => member.Name)) : "No names: the host plays an older version";

    public string TimeOnline => Since is { } since ? tTime(DateTimeOffset.UtcNow - since) : string.Empty;
}

public sealed class DirectSearching
{
    public string Mode { get; set; } = string.Empty;
    public List<DirectRoomMember> Players { get; set; } = [];

    /// <summary>Consoles looking alone that sent no names.</summary>
    public int Unnamed { get; set; }

    public string ModeName => PackModes.Describe(Mode);
    public int Count => Players.Count + Unnamed;

    public string Names =>
        string.Join(", ", Players.Select(player => player.Name).Append(Unnamed > 0 ? $"{Unnamed} without a name" : null).OfType<string>());
}

public sealed class DirectRoomsResponse
{
    public DateTimeOffset? Updated { get; set; }
    public List<DirectRoom> Rooms { get; set; } = [];
    public List<DirectSearching> Searching { get; set; } = [];
}

/// <summary>What the room codes of Retro WFC and the room server mean for the two packs.</summary>
public static class PackModes
{
    /// <summary>The pack of a mode like <c>vs_666</c> or <c>bt_668</c>: Luminous 666/667, CTGP Classic 668/669.</summary>
    public static PackDefinition? PackOf(string? mode) =>
        Number(mode) switch
        {
            666 or 667 => Packs.Luminous,
            668 or 669 => Packs.Classic,
            _ => null,
        };

    public static string Describe(string? mode)
    {
        var pack = PackOf(mode);
        if (pack is null)
            return string.IsNullOrEmpty(mode) ? "Private room" : $"Other ({mode})";
        var battle = mode!.StartsWith("bt", StringComparison.Ordinal);
        var timeTrial = Number(mode) % 2 == 1;
        var kind =
            battle ? "Battle"
            : timeTrial ? (pack.Id == PackId.Classic ? "OTT" : "Online TT")
            : "VS";
        return $"{pack.Title} {kind}";
    }

    private static int? Number(string? mode)
    {
        if (string.IsNullOrEmpty(mode))
            return null;
        var underscore = mode.LastIndexOf('_');
        return underscore >= 0 && int.TryParse(mode[(underscore + 1)..], out var number) ? number : null;
    }
}

/// <summary>Polls the room server's public list of Direct Connection worldwide rooms (no room codes, no addresses).</summary>
public class DirectRoomsService(
    IHttpClientFactory clients,
    IRoomPresence presence,
    IPollingScheduler scheduler,
    TimeProvider timeProvider,
    ILogger<DirectRoomsService> logger
) : ObservablePollingService(20, scheduler, timeProvider, logger)
{
    public const string ClientName = "DirectRooms";

    /// <summary>For tests on one PC: another address of the list (e.g. a local room server).</summary>
    public const string UrlEnvironmentVariable = "LCL_DC_ROOMS_URL";

    public const string DefaultUrl = "http://server.renverse.xyz:47802/worldwide";

    public static string Url => Environment.GetEnvironmentVariable(UrlEnvironmentVariable) is { Length: > 0 } url ? url : DefaultUrl;

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public DirectRoomsResponse Current { get; private set; } = new();

    /// <summary>Whether the last request reached the server; the page says so when it didn't. Assumed until the first answer.</summary>
    public bool IsReachable { get; private set; } = true;

    public int PlayerCount => Current.Rooms.Sum(room => room.Players) + Current.Searching.Sum(entry => entry.Count);

    protected override async Task ExecuteTaskAsync(CancellationToken cancellationToken)
    {
        DirectRoomsResponse? response = null;
        try
        {
            using var client = clients.CreateClient(ClientName);
            response = await client.GetFromJsonAsync<DirectRoomsResponse>(Url, JsonOptions, cancellationToken);
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or TaskCanceledException)
        {
            if (cancellationToken.IsCancellationRequested)
                throw;
            logger.LogDebug(exception, "The Direct Connection room list could not be read");
        }

        cancellationToken.ThrowIfCancellationRequested();
        IsReachable = response is not null;
        Current = response ?? new DirectRoomsResponse();
        presence.Replace(
            RoomPresence.DirectConnection,
            Current
                .Rooms.SelectMany(room => room.Members)
                .Concat(Current.Searching.SelectMany(entry => entry.Players))
                .Select(member => member.FriendCode)
        );
    }
}
