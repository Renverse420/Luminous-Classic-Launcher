using System.Xml.Linq;
using WheelWizard.Models.Enums;
using WheelWizard.WiiManagement.GameLicense;

namespace WheelWizard.CustomDistributions;

/// <summary>A choice of the pack's main option: which patches it turns on and where its save goes.</summary>
/// <param name="Number">Riivolution's number for it: 1 is the first choice (0 would be "off").</param>
/// <param name="SaveExternal">The choice's <c>&lt;savegame external&gt;</c>, e.g. <c>/riivolution/save/RetroWFC_NoVR/{$__gameid}{$__region}</c>.</param>
public sealed record PackSaveChoice(int Number, string Name, string? SaveExternal);

/// <summary>What the launcher needs from a pack's Riivolution XML.</summary>
public sealed record PackXmlInfo(string SectionName, string OptionName, IReadOnlyList<PackSaveChoice> Choices)
{
    public PackSaveChoice Choice(int number) => Choices.FirstOrDefault(choice => choice.Number == number) ?? Choices[0];

    /// <summary>
    /// The folder (relative to the pack's root, '/'-separated) the given choice keeps one region's save in, the way
    /// Dolphin and Riivolution expand it: <c>{$__gameid}</c> is RMC, <c>{$__region}</c> the disc's letter.
    /// </summary>
    public static string? ExpandSavePath(string? external, MarioKartWiiEnums.Regions region)
    {
        if (string.IsNullOrWhiteSpace(external) || region == MarioKartWiiEnums.Regions.None)
            return null;
        var gameId = GameRegion.GetGameId(region);
        return external
            .Replace("{$__gameid}", gameId[..3], StringComparison.Ordinal)
            .Replace("{$__region}", gameId[3..], StringComparison.Ordinal)
            .Trim('/');
    }
}

public static class PackXml
{
    /// <summary>Reads the section, the main option and its choices; <see langword="null"/> when the file is not a pack's XML.</summary>
    public static PackXmlInfo? Parse(string xml)
    {
        XDocument document;
        try
        {
            document = XDocument.Parse(xml);
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }

        var root = document.Root;
        if (root is null || root.Name.LocalName != "wiidisc")
            return null;

        var savePaths = root.Elements("patch")
            .Where(patch => patch.Attribute("id") is not null)
            .Select(patch => (Id: patch.Attribute("id")!.Value, Save: patch.Element("savegame")?.Attribute("external")?.Value))
            .Where(patch => patch.Save is not null)
            .GroupBy(patch => patch.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().Save!, StringComparer.Ordinal);

        foreach (var section in root.Element("options")?.Elements("section") ?? [])
        {
            foreach (var option in section.Elements("option"))
            {
                var choices = option
                    .Elements("choice")
                    .Select(
                        (choice, index) =>
                            new PackSaveChoice(
                                index + 1,
                                choice.Attribute("name")?.Value ?? $"Choice {index + 1}",
                                choice
                                    .Elements("patch")
                                    .Select(patch => patch.Attribute("id")?.Value)
                                    .Select(id => id is not null && savePaths.TryGetValue(id, out var save) ? save : null)
                                    .FirstOrDefault(save => save is not null)
                            )
                    )
                    .ToList();
                if (choices.Count == 0)
                    continue;
                return new(section.Attribute("name")?.Value ?? string.Empty, option.Attribute("name")?.Value ?? string.Empty, choices);
            }
        }

        return null;
    }
}

public sealed record PackVersion(int Number, string Name);

public static class PackVersionFile
{
    /// <summary>
    /// The pack's <c>Binaries/Version.txt</c>: the beta's number on the first line, its name ("Beta 142") on the second.
    /// </summary>
    public static PackVersion? Parse(string text)
    {
        var lines = text.Replace("\r", string.Empty).Split('\n', StringSplitOptions.TrimEntries);
        if (lines.Length == 0 || !int.TryParse(lines[0], out var number) || number < 0)
            return null;
        var name = lines.Length > 1 && !string.IsNullOrWhiteSpace(lines[1]) ? lines[1] : $"Beta {number}";
        return new(number, name);
    }
}
