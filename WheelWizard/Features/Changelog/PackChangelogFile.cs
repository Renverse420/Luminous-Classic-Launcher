namespace WheelWizard.Changelog;

/// <summary>What one beta brought: its name as the game writes it ("Beta 154", "v5 Beta 42") and a line for each change.</summary>
public sealed record ChangelogBeta(string Name, int? Number, IReadOnlyList<string> Changes);

/// <summary>
/// The pack's <c>Binaries/Changelog.txt</c>: the very list the game's own Changelog shows, read by the same rules. A line with a beta's
/// name, then one that begins with "-" for each change, the newest beta first; "#" begins a line that isn't shown.
/// </summary>
public static class PackChangelogFile
{
    public const string FileName = "Changelog.txt";

    public static IReadOnlyList<ChangelogBeta> Parse(string text)
    {
        var betas = new List<ChangelogBeta>();
        var changes = new List<string>();
        foreach (var raw in text.Split('\n'))
        {
            var line = string.Concat(raw.Select(letter => char.IsControl(letter) || letter == '\uFEFF' ? ' ' : letter)).Trim();
            if (line.Length == 0 || line[0] == '#')
                continue;
            if (line[0] != '-')
            {
                changes = [];
                betas.Add(new(line, NumberOf(line), changes));
            }
            else if (line[1..].Trim() is { Length: > 0 } change)
                changes.Add(change);
        }

        return betas;
    }

    /// <summary>The number at the end of a beta's name.</summary>
    private static int? NumberOf(string name)
    {
        var start = name.Length;
        while (start > 0 && char.IsAsciiDigit(name[start - 1]))
            start--;
        return int.TryParse(name.AsSpan(start), out var number) ? number : null;
    }
}
