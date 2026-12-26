using WheelWizard.TrackUpdates;

namespace WheelWizard.Changelog;

/// <summary>What one beta brought: its name as the game writes it ("Beta 154", "v5 Beta 42") and a line for each change.</summary>
/// <param name="TrackUpdate">Its number, for an update of the pack's tracks alone ("Track Update 4"), which has no <paramref name="Number"/>.</param>
public sealed record ChangelogBeta(string Name, int? Number, IReadOnlyList<string> Changes, int? TrackUpdate = null);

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

    /// <summary>The track updates among the betas, as the game's list has them: each above the beta that was the newest when it came out.</summary>
    public static IReadOnlyList<ChangelogBeta> Merge(IReadOnlyList<ChangelogBeta> betas, TracksText tracks)
    {
        var merged = new List<ChangelogBeta>(betas.Count + tracks.Entries.Count);
        var next = 0;
        foreach (var beta in betas)
        {
            for (; next < tracks.Entries.Count && tracks.Entries[next].Beta >= (beta.Number ?? 0); next++)
                merged.Add(Of(tracks.Entries[next]));
            merged.Add(beta);
        }

        merged.AddRange(tracks.Entries.Skip(next).Select(Of));
        return merged;

        static ChangelogBeta Of(TracksTextEntry entry) => new(entry.Name, null, entry.Changes, entry.Number);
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
