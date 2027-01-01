using WheelWizard.CustomDistributions;
using WheelWizard.TrackUpdates;

namespace WheelWizard.Changelog;

/// <summary>A line of a version's entry: a change, or the name of the group that the ones below it belong to ("Online").</summary>
public sealed record ChangelogLine(string Text, bool IsGroup = false);

/// <summary>What one version brought: its name as the game writes it ("Beta 154", "v5.0.1") and a line for each change.</summary>
/// <param name="TrackUpdate">Its number, for an update of the pack's tracks alone, which has no <paramref name="Number"/>.</param>
/// <param name="Date">When a track update of a pack that is out of beta came out; the game shows it at the right edge.</param>
public sealed record ChangelogBeta(
    string Name,
    int? Number,
    IReadOnlyList<ChangelogLine> Changes,
    int? TrackUpdate = null,
    DateOnly? Date = null
);

/// <summary>
/// The pack's <c>Binaries/Changelog.txt</c>: the very list the game's own Changelog shows, read by the same rules. A line with a
/// version's name, then one that begins with "-" for each change, the newest version first; "#" begins a line that isn't shown. In a pack
/// that is out of beta, any other line is the name of a group of changes.
/// </summary>
public static class PackChangelogFile
{
    public const string FileName = "Changelog.txt";

    public static IReadOnlyList<ChangelogBeta> Parse(string text, PackDefinition? pack = null)
    {
        var betas = new List<ChangelogBeta>();
        var changes = new List<ChangelogLine>();
        foreach (var raw in text.Split('\n'))
        {
            var line = string.Concat(raw.Select(letter => char.IsControl(letter) || letter == '\uFEFF' ? ' ' : letter)).Trim();
            if (line.Length == 0 || line[0] == '#')
                continue;
            if (line[0] == '-')
            {
                if (line[1..].Trim() is { Length: > 0 } change)
                    changes.Add(new(change));
                continue;
            }
            var number = pack?.Numbering?.Read(line)?.Number ?? NumberOf(line);
            if (number is null && betas.Count > 0 && pack?.Numbering is not null)
            {
                changes.Add(new(line, IsGroup: true));
                continue;
            }
            changes = [];
            betas.Add(new(line, number, changes));
        }

        return betas;
    }

    /// <summary>
    /// The track updates among the versions, as the game's list has them: each above the one that was the newest when it came out. A pack
    /// that is out of beta leaves out those from before, and has its version and a date in place of "Track Update 5".
    /// </summary>
    public static IReadOnlyList<ChangelogBeta> Merge(IReadOnlyList<ChangelogBeta> betas, TracksText tracks, PackDefinition? pack = null)
    {
        var entries = tracks.Entries.Where(entry => pack?.Numbering is not { } numbering || entry.Number > numbering.FirstTracks).ToList();
        var merged = new List<ChangelogBeta>(betas.Count + entries.Count);
        var next = 0;
        foreach (var beta in betas)
        {
            for (; next < entries.Count && entries[next].Beta >= (beta.Number ?? 0); next++)
                merged.Add(Of(entries[next]));
            merged.Add(beta);
        }

        merged.AddRange(entries.Skip(next).Select(Of));
        return merged;

        ChangelogBeta Of(TracksTextEntry entry) =>
            new(
                pack?.Numbering is { } numbering ? numbering.NameOf(Math.Max(entry.Beta, numbering.First), entry.Number) : entry.Name,
                null,
                [.. entry.Changes.Select(change => new ChangelogLine(change))],
                entry.Number,
                pack?.Numbering is null ? null : entry.Date
            );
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
