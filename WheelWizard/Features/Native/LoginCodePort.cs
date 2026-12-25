using System.Globalization;

namespace WheelWizard.Native;

/// <summary>
/// Retro WFC's login code (<see cref="RetroWfcLogin"/>) out of Direct Connection's way. On a console it arrives with the first login, and the packs
/// take it back out of the game before a Direct Connection session, which has no server to log in to. In the native version it is always there, and two
/// things of it don't fit a player who isn't logged in:
/// <list type="bullet">
/// <item>it gives the game's socket a port of its own (22000 and the last three digits of the console's number), but a Direct Connection host has to
/// have the port that its join code stands for, or nobody finds the room;</item>
/// <item>it writes what happens in a room into the connection to the server, which was never made.</item>
/// </list>
/// So the runtime refuses that port as long as there is no such connection: the login code then takes the port that the pack asked for, as it does when
/// another program has its own, and the room is told that there is no server to report to, which the login code looks at before every report. After a
/// login to Retro WFC nothing is different.
/// </summary>
public static class LoginCodePort
{
    private const string BeforeBind = "        const int ret = (cmd == IOCTL_SO_BIND)";

    /// <summary>
    /// Where each disc keeps the address of its matchmaking data (<c>stpMatchCnt</c> in Retro WFC's own sources). That data begins with the address of
    /// the connection to the server, zero until the login makes it.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, uint> Matchmaking = new Dictionary<string, uint>
    {
        ["RMCP01"] = 0x8038630C,
        ["RMCE01"] = 0x80381F8C,
        ["RMCJ01"] = 0x80385C8C,
        ["RMCK01"] = 0x8037432C,
    };

    /// <summary>Changes the workspace's runtime for this disc, or puts it back when the login code isn't built in.</summary>
    public static void Set(string workspace, string gameId, bool withLogin)
    {
        var file = Path.Combine(workspace, "runtime", "src", "hle", "net", "network_socket.cpp");
        var original = file + ".original";
        if (!File.Exists(original))
        {
            if (!withLogin)
                return;
            File.Copy(file, original);
        }
        var text = File.ReadAllText(original);
        if (withLogin)
            text = OnlyAfterLogin(text, gameId);
        // An unchanged file keeps its time, so nothing is compiled again for it
        if (File.ReadAllText(file) != text)
            File.WriteAllText(file, text);
    }

    public static string OnlyAfterLogin(string source, string gameId)
    {
        if (!Matchmaking.TryGetValue(gameId, out var address))
            throw new InvalidDataException($"The matchmaking data of {gameId} isn't known.");
        if (source.Split(BeforeBind).Length != 2)
            throw new InvalidDataException("WiiCompiled's socket code isn't what it was.");
        var match = string.Create(CultureInfo.InvariantCulture, $"0x{address:X8}u");
        return source.Replace(
            BeforeBind,
            $$"""
                    // Luminous & Classic Launcher: Retro WFC's port only for who is logged in there (LoginCodePort.cs)
                    if (cmd == IOCTL_SO_BIND && ntohs(addr.sin_port) >= 22000 && ntohs(addr.sin_port) <= 22999) {
                        const uint32_t match = Memory::Read32({{match}});
                        const uint32_t login = match ? Memory::Read32(match) : 0;
                        if (match && (!login || Memory::Read32(login) == 0)) {
                            Memory::Write32(match, 0);
                            return -SO_EADDRINUSE;
                        }
                    }
            {{BeforeBind}}
            """.ReplaceLineEndings("\n")
        );
    }
}
