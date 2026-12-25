using System.Text.RegularExpressions;

namespace WheelWizard.Mods;

/// <param name="Path">Where the mod has it, with forward slashes.</param>
/// <param name="Game">The game's file whose place it takes.</param>
public sealed record ModFile(string Path, GameFile Game);

/// <summary>A folder of a mod with files for the game. Many mods bring several versions of the same files, each in a folder of its own.</summary>
public sealed record ModPart(string Path, IReadOnlyList<ModFile> Files);

/// <summary>What a mod brings for the game, read from the names of its files alone: before it is unpacked, or even downloaded.</summary>
/// <param name="Unused">
/// Files the game has none of by that name: extra characters and single parts (a model, a picture) for other packs, custom tracks. My Stuff can
/// only take the place of the game's own files.
/// </param>
/// <param name="Tracks">The game's own tracks, which the packs never load, and those of another pack: 100.szs is another track here.</param>
public sealed partial record ModContent(IReadOnlyList<ModPart> Parts, int Unused, int Tracks)
{
    // The game's kinds of files
    private static readonly HashSet<string> GameTypes = new(
        "szs arc brres mdl0 tex0 chr0 clr0 pat0 srt0 shp0 vis0 tpl brctr brlyt brlan bmg brfnt brsar brstm brwsd brbnk brseq thp kcl kmp breff breft rkg".Split(
            ' '
        ),
        StringComparer.OrdinalIgnoreCase
    );

    /// <summary>Real mods have up to about 30 folders with files for the game, and a few hundred files in all.</summary>
    public const int MaxParts = 500;
    public const int MaxFiles = 100_000;

    // How many steps all of the folders begin with
    private readonly int _sharedSteps = CountSharedSteps(Parts);

    public int FileCount => Parts.Sum(part => part.Files.Count);

    /// <summary>More than anybody could choose from, so it is no mod.</summary>
    public bool IsTooLarge => Parts.Count > MaxParts;

    /// <summary>The same file is in more than one folder, so the player has a choice to make.</summary>
    public bool HasVersions => Parts.SelectMany(part => part.Files).GroupBy(file => file.Game).Any(copies => copies.Count() > 1);

    public static ModContent Read(IEnumerable<string> paths)
    {
        var parts = new OrderedDictionary<string, Dictionary<GameFile, ModFile>>(StringComparer.Ordinal);
        var unused = 0;
        var tracks = 0;
        foreach (var path in paths.Select(path => path.Replace('\\', '/').Trim('/')))
        {
            var slash = path.LastIndexOf('/');
            var folder = slash < 0 ? "" : path[..slash];
            var name = path[(slash + 1)..];
            // What macOS and version control put into archives, not the mod's author.
            if (name.StartsWith('.') || path.Split('/').Any(step => step is "__MACOSX" or ".git"))
                continue;

            var game = GameFiles.Find(name);
            if (game?.Kind == GameFileKind.Tracks || IsNumberedTrack(name))
                tracks++;
            else if (game is not null)
            {
                if (!parts.TryGetValue(folder, out var part))
                    parts.Add(folder, part = []);
                part.TryAdd(game, new(path, game));
            }
            // Some mods also write the archive behind the type: "mr.brres.fk-allkart".
            else if (name.Split('.').Skip(1).Any(GameTypes.Contains))
                unused++;
        }

        return new([.. parts.Select(part => new ModPart(part.Key, [.. part.Value.Values]))], unused, tracks);
    }

    /// <summary>
    /// What the mod's author most likely means: folders from the top down, larger ones first, without any that would bring a
    /// file twice. What they call an extra stays off, unless there is nothing else.
    /// </summary>
    public IReadOnlyList<ModPart> Suggest()
    {
        var taken = new HashSet<GameFile>();
        var chosen = new HashSet<ModPart>();
        var candidates = Parts.Where(part => !Extras().IsMatch(NameOf(part))).ToList();
        if (candidates.Count == 0)
            candidates = [.. Parts];
        foreach (
            var part in candidates.OrderBy(part => part.Path.Count(letter => letter == '/')).ThenByDescending(part => part.Files.Count)
        )
        {
            if (part.Files.Any(file => taken.Contains(file.Game)))
                continue;
            taken.UnionWith(part.Files.Select(file => file.Game));
            chosen.Add(part);
        }

        return [.. Parts.Where(chosen.Contains)];
    }

    /// <summary>The folder's name for the player, without the steps that all of the mod's folders share.</summary>
    public string NameOf(ModPart part)
    {
        var steps = part.Path.Split('/');
        var name = string.Join(" / ", steps.Skip(Math.Min(_sharedSteps, steps.Length - 1)));
        return name.Length == 0 ? t("mods.main_folder") : name;
    }

    private static int CountSharedSteps(IReadOnlyList<ModPart> parts)
    {
        if (parts.Count == 0)
            return 0;
        var first = parts[0].Path.Split('/');
        return parts.Min(part => part.Path.Split('/').Zip(first, string.Equals).TakeWhile(same => same).Count());
    }

    [GeneratedRegex(
        @"\b(alts?|alternat\w*|optional|extras?|sources?|unused|old|backup|retro ?rewind|rr|patch(es)?)\b",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex Extras();

    private static bool IsNumberedTrack(string name) =>
        name.EndsWith(".szs", StringComparison.OrdinalIgnoreCase)
        && name[..^4].Split('_') is [var number, ..]
        && number.Length > 0
        && number.All(char.IsAsciiDigit);
}
