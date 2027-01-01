using System.Globalization;

namespace WheelWizard.TrackUpdates;

/// <summary>What one track update brought.</summary>
/// <param name="Beta">The number of the newest version at that time: its place among them in the changelog.</param>
/// <param name="Date">When it came out.</param>
public sealed record TracksTextEntry(int Number, string Name, int Beta, IReadOnlyList<string> Changes, DateOnly? Date = null);

/// <summary>
/// A pack's <c>Binaries/Tracks.txt</c>: which track update its tracks are, and what every one of them brought, the newest first. A pack
/// without one has the tracks its beta came with.
/// </summary>
public sealed record TracksText(int Number, IReadOnlyList<TracksTextEntry> Entries)
{
    public const string FileName = "Tracks.txt";

    public static readonly TracksText None = new(0, []);

    public static TracksText Parse(string text)
    {
        var lines = text.Split('\n').Select(line => line.TrimEnd('\r', ' ')).ToList();
        if (!int.TryParse(lines[0].Split(' ')[0], NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            return None;
        var entries = new List<TracksTextEntry>();
        for (var i = 1; i + 1 < lines.Count; i++)
        {
            // "#159 2026-12-26", then its name, then its changes
            if (
                !lines[i].StartsWith('#')
                || !int.TryParse(lines[i][1..].Split(' ')[0], NumberStyles.None, CultureInfo.InvariantCulture, out var beta)
            )
                continue;
            var name = lines[i + 1];
            _ = int.TryParse(name.Split(' ')[^1], NumberStyles.None, CultureInfo.InvariantCulture, out var its);
            var changes = lines
                .Skip(i + 2)
                .TakeWhile(line => line.StartsWith("- ", StringComparison.Ordinal))
                .Select(line => line[2..])
                .ToList();
            DateOnly? date = DateOnly.TryParseExact(
                lines[i].Split(' ')[^1],
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var day
            )
                ? day
                : null;
            entries.Add(new(its, name, beta, changes, date));
        }

        return new(number, entries);
    }
}
