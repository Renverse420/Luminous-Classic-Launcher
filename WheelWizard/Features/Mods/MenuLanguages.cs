namespace WheelWizard.Mods;

/// <summary>
/// The game's menus have one more archive for each language, and a disc only has those of its own region: Race_U.szs in America,
/// Race_J.szs in Japan. They hold the same files, so one can stand in for another, as the packs' own English one does for all of
/// them. The Korean disc's archives are divided differently and are left out.
/// </summary>
public static class MenuLanguages
{
    // What to use for a language the mod has nothing for: its English one, then any other. Not a Japanese one, because the
    // other discs lack its letters.
    private const string Sources = "UEMQFGIS";
    private const string Languages = Sources + "J";

    /// <summary>The languages a mod has nothing for, and which of its own files stands in for each.</summary>
    /// <param name="names">The names of the mod's files.</param>
    public static IEnumerable<(string Name, string Source)> FillIn(IEnumerable<string> names)
    {
        var menus = names.Where(name => LetterOf(name) is not null).GroupBy(name => name[..^5], StringComparer.OrdinalIgnoreCase);
        foreach (var menu in menus)
        {
            var brought = menu.ToDictionary(name => LetterOf(name)!.Value);
            if (Sources.Where(brought.ContainsKey).Select(letter => brought[letter]).FirstOrDefault() is not { } source)
                continue;
            foreach (var letter in Languages.Where(letter => !brought.ContainsKey(letter)))
                if (GameFiles.Find($"{menu.Key}{letter}.szs") is { } missing)
                    yield return (missing.Name, source);
        }
    }

    private static char? LetterOf(string name) =>
        name.Length > 6
        && name[^6] == '_'
        && name.EndsWith(".szs", StringComparison.OrdinalIgnoreCase)
        && GameFiles.Find(name)?.Kind is GameFileKind.Menus or GameFileKind.Items
            ? char.ToUpperInvariant(name[^5])
            : null;
}
