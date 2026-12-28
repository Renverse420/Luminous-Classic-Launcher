using System.Globalization;
using System.Text.Json;

namespace WheelWizard.Native;

/// <summary>
/// A native version's Config.toml. It is WiiCompiled's own file: the game keeps its settings there, and people write in it, too. The launcher only
/// sets the folders and what it has a switch for.
/// </summary>
public static class NativeConfig
{
    /// <summary>
    /// The file for the game's start, with its <c>[paths]</c> set: the disc's files, the shared native NAND, and the pack's folder as the overlay
    /// root (the XML is found next to it, and its save line sends saves into the pack's riivolution/save). Everything else the program saved there
    /// (graphics, controls) stays.
    /// </summary>
    /// <param name="dlssRoot">
    /// The folder with NVIDIA's files when DLSS is used. The game starts with DLSS off, so the first time its mode is picked here; what the player
    /// picks in the game afterwards is never changed.
    /// </param>
    public static string ForStart(string? existing, string dvdRoot, string nandRoot, string packFolder, string? dlssRoot = null)
    {
        static string TomlString(string path) => JsonSerializer.Serialize(path.Replace('\\', '/'));
        // "Quality" draws fewer pixels than the window has. A player who had set the game's resolution high gets them all, which is "DLAA"
        static string FirstDlssMode(IEnumerable<string> video) =>
            video.Any(line =>
                KeyOf(line) == "resolution_multiplier"
                && double.TryParse(ValueOf(line), NumberStyles.Float, CultureInfo.InvariantCulture, out var times)
                && times >= 4
            )
                ? "dlaa"
                : "quality";
        string[] ours =
        [
            $"dvd_root = {TomlString(dvdRoot)}",
            $"nand_root = {TomlString(nandRoot)}",
            $"overlay_roots = [{TomlString(packFolder)}]",
            .. dlssRoot is null ? Array.Empty<string>() : [$"dlss_root = {TomlString(dlssRoot)}"],
        ];
        var lines = LinesOf(existing);

        var (header, end) = Section(lines, "paths");
        if (header < 0)
        {
            var section = new List<string> { "[paths]" };
            section.AddRange(ours);
            if (lines.Count > 0)
                section.Add(string.Empty);
            lines.InsertRange(0, section);
        }
        else
        {
            for (var i = end - 1; i > header; i--)
                if (KeyOf(lines[i]) is "dvd_root" or "nand_root" or "overlay_roots" or "dlss_root")
                    lines.RemoveAt(i);
            lines.InsertRange(header + 1, ours);
        }

        if (dlssRoot is not null)
        {
            (header, end) = Section(lines, "video");
            var video = header < 0 ? [] : lines[header..end];
            if (video.All(line => KeyOf(line) != "dlss"))
                Set(lines, "video", "dlss", $"\"{FirstDlssMode(video)}\"");
        }
        return TextOf(lines);
    }

    /// <summary>What is set there, as it is written in the file; null when nothing is.</summary>
    public static string? Read(string? text, string section, string key)
    {
        var lines = LinesOf(text);
        var (header, end) = Section(lines, section);
        return header < 0 ? null : lines[header..end].Where(line => KeyOf(line) == key).Select(ValueOf).FirstOrDefault();
    }

    /// <summary>The file with that value; null when somebody has written the section in a way that nothing can be added to here.</summary>
    /// <param name="value">As it has to be written in the file: a text in its quotes.</param>
    public static string? Write(string? text, string section, string key, string value)
    {
        var lines = LinesOf(text);
        return Set(lines, section, key, value) ? TextOf(lines) : null;
    }

    private static bool Set(List<string> lines, string section, string key, string value)
    {
        var (header, end) = Section(lines, section);
        if (header < 0)
        {
            // Not next to "video.vsync = true": with the section made twice the game can't read any of the file
            if (lines.Any(line => KeyOf(line).Split('.')[0].Trim() == section))
                return false;
            if (lines.Count > 0)
                lines.Add(string.Empty);
            lines.AddRange([$"[{section}]", $"{key} = {value}"]);
            return true;
        }
        var at = lines.FindIndex(header, end - header, line => KeyOf(line) == key);
        if (at < 0)
            lines.Insert(header + 1, $"{key} = {value}");
        else
            lines[at] = $"{key} = {value}{CommentOf(lines[at])}";
        return true;
    }

    private static List<string> LinesOf(string? text)
    {
        var lines = (text ?? string.Empty).Replace("\r\n", "\n").TrimEnd('\n').Split('\n').ToList();
        return lines is [""] ? [] : lines;
    }

    private static string TextOf(List<string> lines) => string.Join('\n', lines) + "\n";

    /// <summary>The section's first line, or -1, and the one behind its last.</summary>
    private static (int Header, int End) Section(List<string> lines, string name)
    {
        var header = lines.FindIndex(line => IsHeaderOf(line, name));
        var end = header < 0 ? -1 : lines.FindIndex(header + 1, line => line.TrimStart().StartsWith('['));
        return (header, end < 0 ? lines.Count : end);
    }

    // Also as a person may write them, though the game never does: [ video ] # mine, "dlss" = "off"
    private static bool IsHeaderOf(string line, string section) =>
        line.Split('#')[0].Trim() is ['[', .. var name, ']'] && name.Trim(' ', '"', '\'') == section;

    private static string KeyOf(string line) => line.Split('=', 2)[0].Trim().Trim('"', '\'');

    private static string ValueOf(string line) => line.Split('=', 2)[^1].Split('#')[0].Trim();

    // What somebody has written behind the value, with the space before it
    private static string CommentOf(string line)
    {
        var value = line.Split('=', 2)[^1];
        return value.Contains('#') ? value[value.Split('#')[0].TrimEnd().Length..] : string.Empty;
    }
}
