using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace WheelWizard.Native;

/// <summary>One place of a file that a patch changes. The lines have their line ends.</summary>
/// <param name="Start">The number of the first line of <paramref name="Before"/>; without any, the line that <paramref name="After"/> comes behind.</param>
public sealed record SourcePatchHunk(int Start, IReadOnlyList<string> Before, IReadOnlyList<string> After);

/// <summary>What a patch does to one file.</summary>
/// <param name="Path">Where the file is in the source, with <c>/</c> between the folders.</param>
/// <param name="Before">Git's id of the file that the patch was made for, or <see cref="SourcePatch.NoFile"/> when the patch adds the file.</param>
/// <param name="After">Git's id of the file that comes out.</param>
public sealed record SourcePatchFile(string Path, string Before, string After, IReadOnlyList<SourcePatchHunk> Hunks)
{
    public bool IsNew => Before == SourcePatch.NoFile;

    /// <summary>The changed file. Only the very file that the patch was made for is taken, and only the very file that was meant comes out.</summary>
    /// <param name="source">The file with <c>\n</c> as its line ends; empty when the patch adds it.</param>
    public string Apply(string source)
    {
        if (!IsNew && SourcePatch.IdOf(source) != Before)
            throw new InvalidDataException($"The patch was made for another {Path}.");
        var lines = SourcePatch.Lines(source);
        var result = new List<string>();
        var next = 0;
        foreach (var hunk in Hunks)
        {
            var start = hunk.Before.Count == 0 ? hunk.Start : hunk.Start - 1;
            var end = start + hunk.Before.Count;
            if (start < next || end > lines.Count || !lines[start..end].SequenceEqual(hunk.Before))
                throw new InvalidDataException($"The patch doesn't fit {Path} at line {hunk.Start}.");
            result.AddRange(lines[next..start]);
            result.AddRange(hunk.After);
            next = end;
        }
        result.AddRange(lines[next..]);
        var text = string.Concat(result);
        return SourcePatch.IdOf(text) == After ? text : throw new InvalidDataException($"The patch makes another {Path} than it should.");
    }
}

/// <summary>
/// Changes to source code as git writes them down (<c>git diff --full-index --no-renames</c>). Every file comes with git's ids of it before and
/// after, so nothing is changed by guessing. The texts are Latin-1 here: each byte is a character, and what isn't changed stays as it was.
/// </summary>
public static partial class SourcePatch
{
    /// <summary>Git's id where there is no file.</summary>
    public const string NoFile = "0000000000000000000000000000000000000000";

    /// <summary>The files that the patch changes and adds. What stands above the first one is for people.</summary>
    public static IReadOnlyList<SourcePatchFile> Read(string patch)
    {
        var files = FileStartRegex().Split(patch).Skip(1).Select(ReadFile).ToList();
        if (files.Count == 0)
            throw new InvalidDataException("The patch changes nothing.");
        if (files.DistinctBy(file => file.Path, StringComparer.OrdinalIgnoreCase).Count() != files.Count)
            throw new InvalidDataException("The patch changes a file twice.");
        return files;
    }

    private static SourcePatchFile ReadFile(string section)
    {
        // What else git can write there isn't known here: files that are gone, have another name or aren't text
        var head = FileHeadRegex().Match(section);
        if (!head.Success)
            throw new InvalidDataException($"The patch does something unknown: {section.Split('\n')[0]}");
        var path = head.Groups["path"].Value;
        if (path.Split('/').Any(part => part is "" or "." or ".."))
            throw new InvalidDataException($"The patch names a path outside the source: {path}");
        var hunks = HunkStartRegex().Split(section[head.Length..]).Where(hunk => hunk.Length > 0).Select(hunk => ReadHunk(path, hunk));
        var file = new SourcePatchFile(path, head.Groups["before"].Value, head.Groups["after"].Value, hunks.ToList());
        return file.IsNew == head.Groups["new"].Success ? file : throw new InvalidDataException($"The patch contradicts itself at {path}.");
    }

    private static SourcePatchHunk ReadHunk(string path, string hunk)
    {
        var head = HunkHeadRegex().Match(hunk);
        int Number(string name, int otherwise) =>
            head.Groups[name] is { Success: true, Value: var number } ? int.Parse(number, CultureInfo.InvariantCulture) : otherwise;

        var before = new List<string>();
        var after = new List<string>();
        var kind = '\0';
        foreach (var line in Lines(hunk[head.Length..]))
        {
            if (line[0] == '\\' && kind != '\0')
            {
                // "\ No newline at end of file": the line above it has no line end
                if (kind != '+')
                    before[^1] = before[^1].TrimEnd('\n');
                if (kind != '-')
                    after[^1] = after[^1].TrimEnd('\n');
                continue;
            }
            kind = line[0];
            if (kind is not (' ' or '-' or '+'))
                throw new InvalidDataException($"The patch has a line for {path} that is neither old nor new.");
            if (kind != '+')
                before.Add(line[1..]);
            if (kind != '-')
                after.Add(line[1..]);
        }
        return head.Success && before.Count == Number("before", 1) && after.Count == Number("after", 1)
            ? new(Number("start", 0), before, after)
            : throw new InvalidDataException($"The patch is damaged at {path}.");
    }

    /// <summary>A text's lines with their line ends; the last one can be without.</summary>
    public static List<string> Lines(string text)
    {
        var lines = new List<string>();
        for (int start = 0, end; start < text.Length; start = end)
        {
            end = text.IndexOf('\n', start) + 1;
            if (end == 0)
                end = text.Length;
            lines.Add(text[start..end]);
        }
        return lines;
    }

    /// <summary>The id that git gives a file with this content.</summary>
    public static string IdOf(string text)
    {
        var content = Encoding.Latin1.GetBytes(text);
        return Convert.ToHexStringLower(SHA1.HashData([.. Encoding.ASCII.GetBytes($"blob {content.Length}\0"), .. content]));
    }

    [GeneratedRegex("(?m)^(?=diff --git )")]
    private static partial Regex FileStartRegex();

    [GeneratedRegex(
        """
            ^diff --git a/(?<path>[^\s"\\:]+) b/\k<path>\n(?<new>new file mode 100644\n)?index (?<before>[0-9a-f]{40})\.\.(?<after>[0-9a-f]{40})( 100644)?\n(--- (a/\k<path>|/dev/null)\n\+\+\+ b/\k<path>\n)?
            """
    )]
    private static partial Regex FileHeadRegex();

    [GeneratedRegex("(?m)^(?=@@ )")]
    private static partial Regex HunkStartRegex();

    [GeneratedRegex(@"^@@ -(?<start>\d+)(,(?<before>\d+))? \+\d+(,(?<after>\d+))? @@.*\n")]
    private static partial Regex HunkHeadRegex();
}
