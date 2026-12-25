using System.Reflection;

namespace WheelWizard.Mods;

/// <summary>What a file of the game belongs to, so what a mod changes.</summary>
public enum GameFileKind
{
    Karts,
    Menus,
    Music,
    Sounds,
    Items,
    Ceremony,
    Videos,

    /// <summary>The game's own tracks and arenas. The packs bring their own, so they never load these.</summary>
    Tracks,
}

public sealed record GameFile(string Name, GameFileKind Kind);

/// <summary>
/// The names of the files on the game's discs, all four regions, that a pack's My Stuff folder can replace. It goes by the
/// name alone, so a file with a name the game doesn't have does nothing. Left out: the game's own code, and Award.szs, which
/// the game has twice (the ceremony's models and its menu): one file in the place of both would crash it.
/// </summary>
public static class GameFiles
{
    private static readonly Lazy<Dictionary<string, GameFile>> All = new(Load);

    public static GameFile? Find(string fileName) => All.Value.GetValueOrDefault(fileName);

    private static Dictionary<string, GameFile> Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("WheelWizard.Mods.GameFiles.txt")!;
        using var reader = new StreamReader(stream);
        var files = new Dictionary<string, GameFile>(StringComparer.OrdinalIgnoreCase);
        // One line for each kind: "Karts: name name name"
        while (reader.ReadLine() is { } line)
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var kind = Enum.Parse<GameFileKind>(parts[0].TrimEnd(':'));
            foreach (var name in parts.Skip(1))
                files[name] = new(name, kind);
        }

        return files;
    }
}
