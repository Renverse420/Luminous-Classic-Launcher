namespace WheelWizard.RrRooms;

public interface IRoomPresence
{
    bool IsOnline(string friendCode);

    /// <summary>The players Retro WFC's room list shows.</summary>
    void Replace(IEnumerable<string> onlineFriendCodes);

    /// <summary>The players one source shows (Retro WFC, the room server's Direct Connection rooms); a friend is online in either.</summary>
    void Replace(string source, IEnumerable<string> onlineFriendCodes);
}

public sealed class RoomPresence : IRoomPresence
{
    public const string RetroWfc = "rwfc";
    public const string DirectConnection = "direct";

    private readonly object _lock = new();
    private Dictionary<string, HashSet<string>> _sources = new(StringComparer.Ordinal);

    public bool IsOnline(string friendCode) => Volatile.Read(ref _sources).Values.Any(codes => codes.Contains(friendCode));

    public void Replace(IEnumerable<string> onlineFriendCodes) => Replace(RetroWfc, onlineFriendCodes);

    public void Replace(string source, IEnumerable<string> onlineFriendCodes)
    {
        var codes = onlineFriendCodes.Where(code => !string.IsNullOrWhiteSpace(code)).ToHashSet(StringComparer.Ordinal);
        lock (_lock)
        {
            var next = new Dictionary<string, HashSet<string>>(_sources, StringComparer.Ordinal) { [source] = codes };
            Volatile.Write(ref _sources, next);
        }
    }
}
