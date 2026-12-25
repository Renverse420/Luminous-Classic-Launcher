namespace WheelWizard.Mods;

/// <summary>A mod on this computer. Its files are in a folder of the same name as its <see cref="Id"/>.</summary>
public sealed record InstalledMod
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string? Author { get; init; }
    public string? Version { get; init; }

    /// <summary>Its number on GameBanana, when it came from there.</summary>
    public int? GameBananaId { get; init; }

    /// <summary>The number of the download there. A mod can have several, and more than one of them can be in use.</summary>
    public int? GameBananaFile { get; init; }

    public DateTimeOffset Added { get; init; }
    public required IReadOnlyList<InstalledModPart> Parts { get; init; }

    /// <inheritdoc cref="ModContent(IReadOnlyList{ModPart}, int, int)" path="/param[@name='Unused']" />
    public int Unused { get; init; }

    /// <inheritdoc cref="ModContent(IReadOnlyList{ModPart}, int, int)" path="/param[@name='Tracks']" />
    public int Tracks { get; init; }

    /// <summary>The keys of the packs it is switched on for.</summary>
    public IReadOnlyList<string> OnFor { get; init; } = [];

    public IEnumerable<string> ChosenFiles => Parts.Where(part => part.Chosen).SelectMany(part => part.Files);

    public bool HasVersions =>
        Parts.SelectMany(part => part.Files).GroupBy(file => file, StringComparer.OrdinalIgnoreCase).Any(copies => copies.Count() > 1);
}

/// <param name="Folder">The part's folder in the mod's own.</param>
/// <param name="Name">What the mod's author called it.</param>
/// <param name="Files">The names of the game's files it replaces.</param>
public sealed record InstalledModPart(string Folder, string Name, bool Chosen, IReadOnlyList<string> Files);
