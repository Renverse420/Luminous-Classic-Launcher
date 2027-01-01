using System.Text.RegularExpressions;
using WheelWizard.TrackUpdates;

namespace WheelWizard.CustomDistributions;

public enum PackId
{
    Luminous,
    Classic,
}

/// <summary>
/// How a pack that is out of beta names its versions: "v5.0.1.3". The third number counts the updates of the pack, the last one the track
/// updates, both from v5.0.0.0 on. Inside, everything goes on as in the betas: v5 Beta 68 had the number 68, v5.0.0 has 69, and the track
/// updates have theirs. The game has the same rule (PulsarEngine/Update/VersionName.hpp in the packs' source).
/// </summary>
/// <param name="First">The number of the first version that is no beta.</param>
/// <param name="FirstTracks">The track update whose tracks that one came with.</param>
public sealed partial record PackNumbering(int First, int FirstTracks)
{
    private const int TracksMax = 9999;

    public int TracksOf(int trackUpdate) => Math.Clamp(trackUpdate - FirstTracks, 0, TracksMax);

    public string NameOf(int number, int trackUpdate) => $"v5.0.{number - First}.{TracksOf(trackUpdate)}";

    /// <summary>"v5.0.1.3", or "v5.0.1" without the last number, which then is 0: the version's number and its last one.</summary>
    public (int Number, int Tracks)? Read(string name) =>
        NameRegex().Match(name) is { Success: true } match && int.TryParse(match.Groups[1].Value, out var updates)
            ? (First + updates, int.TryParse(match.Groups[2].Value, out var tracks) ? tracks : 0)
            : null;

    [GeneratedRegex(@"^v5\.0\.(\d+)(?:\.(\d+))?$", RegexOptions.IgnoreCase)]
    private static partial Regex NameRegex();
}

/// <summary>
/// One of the two packs this launcher installs. Its release zips are laid out like an SD card's root: the pack's folder,
/// <c>Riivolution/&lt;xml&gt;</c>, the Wii launcher (<c>apps/...</c> and its own folder) and the channel WADs (<c>wad/...</c>).
/// </summary>
public sealed partial record PackDefinition
{
    public required PackId Id { get; init; }

    /// <summary>The name shown everywhere in the app.</summary>
    public required string Title { get; init; }

    /// <summary>The value the <c>ActivePack</c> setting stores.</summary>
    public required string Key { get; init; }

    /// <summary>The pack's folder at the root of the zip and of an SD card, e.g. <c>LumReduxBETA</c>.</summary>
    public required string PackFolder { get; init; }

    /// <summary>That folder's name in the betas of a pack that is out of beta. A beta on this computer is still in it.</summary>
    public string? BetaPackFolder { get; init; }

    /// <summary>The pack's folder in the zips of the beta or version with that number.</summary>
    public string PackFolderOf(int number) => BetaPackFolder is { } folder && NumberingOf(number) is null ? folder : PackFolder;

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

    /// <summary>
    /// Whether the game itself has made this file (a '/'-separated path below an SD card's root): settings, times, tables, the updates it
    /// downloaded. On a card they are in <see cref="NandFolder"/>. CTGP Classic's own folder is the same one, so there it is only what its
    /// zips never have.
    /// </summary>
    public bool IsGameData(string relative)
    {
        if (!relative.StartsWith($"{NandFolder}/", StringComparison.OrdinalIgnoreCase))
            return false;
        if (!NandFolder.Equals(PackFolder, StringComparison.OrdinalIgnoreCase))
            return true;
        return GameDataRegex().IsMatch(relative[NandFolder.Length..]);
    }

    // Settings.pul and its like, whole folders, and the times of each track: Ghosts has the pack's own Experts and FolderToTrackName.txt too
    [GeneratedRegex(@"^/([^/]+\.(pul|bak)|(Update|TrackUpdates|Tables)/.+|Ghosts/(?!Experts/)[^/]+/.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex GameDataRegex();

    /// <summary>What the game calls a beta, used before the number: "Beta" or "v5 Beta".</summary>
    public required string BetaWord { get; init; }

    /// <summary>For a pack that is out of beta.</summary>
    public PackNumbering? Numbering { get; init; }

    private PackNumbering? NumberingOf(int number) => number >= Numbering?.First ? Numbering : null;

    /// <summary>A pack on this computer, with its tracks: "Beta 159", "Beta 159, Track Update 4" or "v5.0.0.1".</summary>
    public string NameOf(PackVersion version, int trackUpdate) =>
        NumberingOf(version.Number)?.NameOf(version.Number, trackUpdate) ?? TrackUpdate.WithBeta(version.Name, trackUpdate);

    /// <summary>The same without "Track Update 4", where there is no room for it.</summary>
    public string ShortNameOf(PackVersion version, int trackUpdate) =>
        NumberingOf(version.Number)?.NameOf(version.Number, trackUpdate) ?? version.Name;

    /// <summary>A version that is out: "Beta 181" or "v5.0.1.3".</summary>
    public string NameOf(PackRelease release) =>
        NumberingOf(release.Number) is { } numbering
            ? $"v5.0.{release.Number - numbering.First}.{release.Tracks}"
            : $"{BetaWord} {release.Number}";

    /// <summary>A track update for the pack's version with that number: "Track Update 4" or "v5.0.0.1".</summary>
    public string NameOfTracks(int trackUpdate, int number) =>
        NumberingOf(number)?.NameOf(number, trackUpdate) ?? TrackUpdate.NameOf(trackUpdate);

    /// <summary>The pack's Discord invite, shown as a button when set.</summary>
    public string? DiscordUrl { get; init; }

    /// <summary>Top level files and folders an install owns; anything else at the root (saves, the user's files) is left alone.</summary>
    public IEnumerable<string> OwnedTopLevelEntries =>
        new[] { PackFolder, BetaPackFolder }.OfType<string>().Concat(ConsoleFolders).Append(WadFolder);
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
        PackFolder = "ctgpclassic",
        BetaPackFolder = "ctgpclassicB",
        XmlFileName = "ctgpclassic.xml",
        FallbackSection = "CTGP Classic v5",
        FallbackOption = "CTGP Classic + Save To SD Options",
        ReleaseTagPrefix = "classic-v5-beta-",
        ConsoleFolders = ["apps/CTGPClassicLauncher", "apps/riivolution", "CTGPClassicLauncher"],
        WadFolder = "wad/CTGPClassicLauncher",
        NandFolder = "ctgpclassic",
        BetaWord = "v5 Beta",
        Numbering = new(First: 69, FirstTracks: 4),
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
