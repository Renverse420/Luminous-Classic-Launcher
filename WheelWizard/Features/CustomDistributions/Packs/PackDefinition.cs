namespace WheelWizard.CustomDistributions;

public enum PackId
{
    Luminous,
    Classic,
}

/// <summary>
/// One of the two packs this launcher installs. Its release zips are laid out like an SD card's root: the pack's folder,
/// <c>Riivolution/&lt;xml&gt;</c>, the Wii launcher (<c>apps/...</c> and its own folder) and the channel WADs (<c>wad/...</c>).
/// </summary>
public sealed record PackDefinition
{
    public required PackId Id { get; init; }

    /// <summary>The name shown everywhere in the app.</summary>
    public required string Title { get; init; }

    /// <summary>The value the <c>ActivePack</c> setting stores.</summary>
    public required string Key { get; init; }

    /// <summary>The pack's folder at the root of the zip and of an SD card, e.g. <c>LumReduxBETA</c>.</summary>
    public required string PackFolder { get; init; }

    /// <summary>The Riivolution XML's file name inside the <c>Riivolution</c> folder.</summary>
    public required string XmlFileName { get; init; }

    /// <summary>Used when the XML cannot be read: its section and the option that holds the save choices.</summary>
    public required string FallbackSection { get; init; }

    public required string FallbackOption { get; init; }

    /// <summary>Releases of this pack are tagged <c>&lt;prefix&gt;&lt;beta number&gt;</c>, e.g. <c>luminous-beta-142</c>.</summary>
    public required string ReleaseTagPrefix { get; init; }

    /// <summary>Folders (relative to the root) that only a Wii or Wii U uses: the launcher and its homebrew entry.</summary>
    public required IReadOnlyList<string> ConsoleFolders { get; init; }

    /// <summary>The folder with the Wii Menu channel's WAD files, copied to an SD card only when asked.</summary>
    public required string WadFolder { get; init; }

    /// <summary>The pack's own folder in the console's <c>shared2/Pulsar</c> (Dolphin's NAND), e.g. <c>LumRedux</c>.</summary>
    public required string NandFolder { get; init; }

    /// <summary>What the game calls a beta, used before the number: "Beta" or "v5 Beta".</summary>
    public required string BetaWord { get; init; }

    /// <summary>The pack's Discord invite, shown as a button when set.</summary>
    public string? DiscordUrl { get; init; }

    /// <summary>Top level files and folders an install owns; anything else at the root (saves, the user's files) is left alone.</summary>
    public IEnumerable<string> OwnedTopLevelEntries => new[] { PackFolder }.Concat(ConsoleFolders).Append(WadFolder);
}

public static class Packs
{
    public static readonly PackDefinition Luminous = new()
    {
        Id = PackId.Luminous,
        Title = "Luminous Redux",
        Key = "luminous",
        PackFolder = "LumReduxBETA",
        XmlFileName = "LuminousReduxBETA.xml",
        FallbackSection = "Luminous Redux v2 BETA",
        FallbackOption = "Luminous Redux",
        ReleaseTagPrefix = "luminous-beta-",
        ConsoleFolders = ["apps/LuminousLauncher", "LuminousLauncher"],
        WadFolder = "wad/LuminousLauncher",
        NandFolder = "LumRedux",
        BetaWord = "Beta",
        DiscordUrl = "https://discord.gg/JRwTyczpS4",
    };

    public static readonly PackDefinition Classic = new()
    {
        Id = PackId.Classic,
        Title = "CTGP Classic",
        Key = "classic",
        PackFolder = "ctgpclassicB",
        XmlFileName = "ctgpclassic.xml",
        FallbackSection = "CTGP Classic v5",
        FallbackOption = "CTGP Classic + Save To SD Options",
        ReleaseTagPrefix = "classic-v5-beta-",
        ConsoleFolders = ["apps/CTGPClassicLauncher", "apps/riivolution", "CTGPClassicLauncher"],
        WadFolder = "wad/CTGPClassicLauncher",
        NandFolder = "ctgpclassic",
        BetaWord = "v5 Beta",
        DiscordUrl = "https://discord.gg/cJTBfFr5Xh",
    };

    public static IReadOnlyList<PackDefinition> All { get; } = [Luminous, Classic];

    public static PackDefinition Get(PackId id) => id == PackId.Classic ? Classic : Luminous;

    /// <summary>The pack a stored <c>ActivePack</c> value names; anything unknown is Luminous.</summary>
    public static PackDefinition FromKey(string? key) =>
        All.FirstOrDefault(pack => string.Equals(pack.Key, key?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? Luminous;

    /// <summary>The owner and name of the GitHub repository whose releases carry both packs' zips.</summary>
    public const string ReleasesOwner = "Renverse420";

    public const string ReleasesRepository = "Luminous-Classic-Releases";

    /// <summary>For tests on one PC: a URL that answers like GitHub's list of releases (JSON array) replaces GitHub's.</summary>
    public const string ReleasesUrlEnvironmentVariable = "LCL_RELEASES_URL";

    public static string DefaultReleasesUrl => $"https://api.github.com/repos/{ReleasesOwner}/{ReleasesRepository}/releases?per_page=100";
}
