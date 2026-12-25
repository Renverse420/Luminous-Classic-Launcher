using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using WheelWizard.CustomDistributions;

namespace WheelWizard.Native;

/// <summary>A pack as WiiCompiled's translator sees it: one profile of the disc's translation project.</summary>
/// <param name="Key">The profile's name ("luminous" / "classic"); also the folder its Code.pul is copied to in the workspace.</param>
/// <param name="Choice">The XML choice (the save folder) built into the program: the runtime applies it instead of a Riivolution config.</param>
public sealed record NativeProfile(string Key, string PackFolder, string XmlFileName, string Section, string Option, int Choice);

/// <summary>
/// Reads and writes WiiCompiled's translation project files (<c>projects/&lt;release&gt;/recomp.yml</c>). The shipped file
/// has one profile, Retro Rewind's; the launcher switches it off and adds one profile per installed pack, with the
/// region's facts (module addresses) copied from it. Plain text edits: the file's layout is fixed and small.
/// </summary>
public static partial class NativeProject
{
    /// <summary>The project whose clean main.dol has this SHA-256, among the payload's projects (name, file text).</summary>
    public static string? FindProjectForDol(IEnumerable<(string Name, string Yaml)> projects, string dolSha256) =>
        projects.FirstOrDefault(project => DolSha256(project.Yaml)?.Equals(dolSha256, StringComparison.OrdinalIgnoreCase) == true).Name;

    /// <summary>The <c>inputs: dol: sha256:</c> of a project file.</summary>
    public static string? DolSha256(string yaml)
    {
        var inputs = Block(yaml, "inputs", 0);
        var dol = inputs is null ? null : Block(inputs, "dol", 2);
        return dol is null ? null : Field(dol, "sha256", 4);
    }

    /// <summary>Where the game loads its StaticR.rel (<c>inputs: rel: load_address:</c>).</summary>
    public static uint? StaticRAddress(string yaml) =>
        Block(yaml, "inputs", 0) is { } inputs && Block(inputs, "rel", 2) is { } rel ? Address(Field(rel, "load_address", 4)) : null;

    public static string? Region(string yaml) => Block(yaml, "project", 0) is { } project ? Field(project, "region", 2) : null;

    public static string? GameId(string yaml) => Block(yaml, "project", 0) is { } project ? Field(project, "game_id", 2) : null;

    /// <summary>
    /// Where Pulsar packs hook the game's login for Retro WFC (<c>retro_wfc_legacy_bootstrap_hook</c>). The hook loads the server's own code
    /// and runs it, which a program translated beforehand can't do: the native version has that code built in (<see cref="RetroWfcLogin"/>).
    /// </summary>
    public static uint? LoginHook(string yaml) =>
        Block(yaml, "profiles", 0) is { } profiles && Block(profiles, "retro-rewind", 2) is { } template
            ? Address(Field(template, "retro_wfc_legacy_bootstrap_hook", 4))
            : null;

    private static uint? Address(string? value) =>
        value is ['0', 'x', .. var digits] && uint.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var address)
            ? address
            : null;

    /// <summary>The first translation entry point (<c>translation: entry_points:</c>).</summary>
    public static string? EntryPoint(string yaml) =>
        EntryPointRegex().Match(yaml) is { Success: true } match ? match.Groups[1].Value : null;

    /// <summary>
    /// The project with Retro Rewind's profile switched off and one profile per pack. The module addresses, region, game id and
    /// clean DOL come from the shipped Retro Rewind profile, which holds this release's values.
    /// </summary>
    /// <param name="loginCode">Whether the server's login code is built in; the translator gets its file separately.</param>
    public static string WithPackProfiles(string yaml, IEnumerable<NativeProfile> profiles, bool loginCode)
    {
        var profilesBlock = Block(yaml, "profiles", 0) ?? throw new InvalidDataException("The project file has no profiles.");
        var template =
            Block(profilesBlock, "retro-rewind", 2)
            ?? throw new InvalidDataException("The project file has no profile to copy the region's facts from.");
        string Copy(string name) =>
            Field(template, name, 4) ?? throw new InvalidDataException($"The project file's profile has no {name}.");

        var text = RetroRewindEnabledRegex().Replace(yaml, "${1}false", 1);
        var builder = new StringBuilder(text.TrimEnd()).Append('\n');
        string[] login = loginCode
            ?
            [
                "enable_retro_wfc: true",
                $"retro_wfc_payload: {Copy("retro_wfc_payload")}",
                $"retro_wfc_legacy_bootstrap_hook: {Copy("retro_wfc_legacy_bootstrap_hook")}",
            ]
            : ["enable_retro_wfc: false"];
        foreach (var profile in profiles)
        {
            builder.Append(
                CultureInfo.InvariantCulture,
                $"""
                  {profile.Key}:
                    enabled: true
                    requires_game_id: {Copy("requires_game_id")}
                    requires_dol_sha256: {Copy("requires_dol_sha256")}
                    code_pul: PulsarPacks/{profile.Key}/CodeR.pul
                    mod_root: PulsarPacks/{profile.Key}/{profile.PackFolder}
                    region: {Copy("region")}
                    module_guest_base: {Copy("module_guest_base")}
                    module_link_base: {Copy("module_link_base")}
                    output: build/mods/{profile.Key}_full_cpp
                    {string.Join("\n    ", login)}
                    riivolution:
                      xml: ../Riivolution/{profile.XmlFileName}
                      options:
                        - section: {Quote(profile.Section)}
                          option: {Quote(profile.Option)}
                          choice: {profile.Choice}
                
                """
            );
        }
        return builder.ToString();
    }

    public static NativeProfile ProfileOf(PackDefinition pack, PackXmlInfo? xml, int choice) =>
        new(
            pack.Key,
            pack.PackFolder,
            pack.XmlFileName,
            xml?.SectionName ?? pack.FallbackSection,
            xml?.OptionName ?? pack.FallbackOption,
            choice
        );

    // A YAML plain scalar can't start with some characters or hold ": " / " #"; the XML's names are quoted when they do.
    private static string Quote(string value) =>
        value.Length == 0
        || value.IndexOfAny([':', '#', '\'', '"', '{', '}', '[', ']', ',', '&', '*', '!', '|', '>', '%', '@', '`']) >= 0
        || char.IsWhiteSpace(value[0])
        || char.IsWhiteSpace(value[^1])
            ? "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\""
            : value;

    /// <summary>The lines below <c>name:</c> at the given indent, up to the next line indented as far or less.</summary>
    private static string? Block(string yaml, string name, int indent)
    {
        var lines = yaml.Replace("\r\n", "\n").Split('\n');
        var head = new string(' ', indent) + name + ":";
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].TrimEnd() != head)
                continue;
            var body = new StringBuilder();
            for (var j = i + 1; j < lines.Length; j++)
            {
                var line = lines[j];
                if (line.Trim().Length > 0 && !line.TrimStart().StartsWith('#') && line.Length - line.TrimStart().Length <= indent)
                    break;
                body.Append(line).Append('\n');
            }
            return body.ToString();
        }
        return null;
    }

    private static string? Field(string block, string name, int indent)
    {
        var prefix = new string(' ', indent) + name + ":";
        foreach (var line in block.Split('\n'))
        {
            if (!line.StartsWith(prefix, StringComparison.Ordinal))
                continue;
            var value = line[prefix.Length..];
            var comment = value.IndexOf(" #", StringComparison.Ordinal);
            return (comment >= 0 ? value[..comment] : value).Trim();
        }
        return null;
    }

    [GeneratedRegex(@"(?m)^(  retro-rewind:\r?\n    enabled: )true")]
    private static partial Regex RetroRewindEnabledRegex();

    [GeneratedRegex(@"(?ms)^translation:.*?entry_points:\s*\r?\n\s*-\s*(0x[0-9A-Fa-f]+)")]
    private static partial Regex EntryPointRegex();
}
