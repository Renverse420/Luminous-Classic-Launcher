using System.Text;
using System.Text.RegularExpressions;

namespace WheelWizard.Native;

/// <summary>
/// The Korean disc (RMCK01) for the native version. WiiCompiled has projects for the PAL, NTSC-U and NTSC-J discs only, and its translator,
/// a finished program, knows no fourth release. The launcher ships what the Korean one needs (<c>Resources/Native/Korea</c>): the project,
/// its map of functions, and the table that says where each PAL address lies on this disc. For a Korean build the workspace's runtime,
/// which is compiled here, gets that table and the Korean console's facts in place of the Japanese ones, and the translator is told NTSC-J:
/// that name only picks the column of the table. For every other disc the runtime's own files are put back.
/// </summary>
public static partial class KoreanDisc
{
    public const string ProjectName = "mkwii-ntsc-k";
    public const string GameId = "RMCK01";
    private const string StandsInFor = "RMCJ01";

    private const string TableName = "guest_versions.inc";
    private const string FactsName = "guest_region.h";

    // As in the runtime's kFacts: game id, letter, game code, TV format (NTSC), where the free memory starts, and a new NAND's setting.txt.
    private const string Facts = """{"RMCK01", 'K', 0x524D434Bu, 0u, 0x803871A0u, "KOR", "RVL-001(KOR)", "LKH", "NTSC", "KR"},""";

    public static bool IsKorean(string projectYaml) => NativeProject.GameId(projectYaml) == GameId;

    /// <summary>Puts the Korean project into the workspace, next to WiiCompiled's own.</summary>
    public static void AddProject(string workspace)
    {
        var folder = Path.Combine(workspace, "projects", ProjectName);
        Directory.CreateDirectory(folder);
        foreach (var name in new[] { "recomp.yml", "MAP.txt" })
            WriteIfDifferent(Path.Combine(folder, name == "recomp.yml" ? name + ".original" : name), Resource(name));
        if (!File.Exists(Path.Combine(folder, "recomp.yml")))
            File.WriteAllText(Path.Combine(folder, "recomp.yml"), Resource("recomp.yml"));
    }

    /// <summary>The project file as the translator takes it: under the name of a release it knows.</summary>
    public static string ForTranslator(string yaml) => IsKorean(yaml) ? yaml.Replace(GameId, StandsInFor) : yaml;

    /// <summary>
    /// The translator's list of the game's functions, under the disc's own name again: Retro WFC's login code is made for one disc, and the
    /// translator takes the Korean one's only for a Korean game.
    /// </summary>
    public static void NameManifest(string manifestFile) =>
        File.WriteAllText(manifestFile, File.ReadAllText(manifestFile).Replace($"\"{StandsInFor}\"", $"\"{GameId}\""));

    /// <summary>Makes the workspace's runtime fit the disc: the Korean one, or any other (its own files as shipped).</summary>
    public static void SetRuntime(string workspace, bool korean)
    {
        var folder = Path.Combine(workspace, "runtime", "include", "guest_abi");
        Apply(Path.Combine(folder, TableName), text => WithKoreanTable(text, Resource(TableName)));
        Apply(Path.Combine(folder, FactsName), WithKoreanFacts);

        void Apply(string file, Func<string, string> change)
        {
            var original = file + ".original";
            if (!File.Exists(original))
            {
                if (!korean)
                    return;
                File.Copy(file, original);
            }
            var text = File.ReadAllText(original);
            WriteIfDifferent(file, korean ? change(text) : text);
        }
    }

    /// <summary>The runtime's address table with the Korean ranges in the Japanese column.</summary>
    public static string WithKoreanTable(string table, string korean)
    {
        var kept = JapaneseRowRegex().Replace(table.Replace("\r\n", "\n"), string.Empty);
        if (kept.Length == table.Replace("\r\n", "\n").Length)
            throw new InvalidDataException($"WiiCompiled's {TableName} has no NTSC-J ranges.");
        return kept.TrimEnd('\n') + "\n\n" + korean.Replace("\r\n", "\n").Replace("(NtscK,", "(NtscJ,");
    }

    /// <summary>The runtime's console facts with the Korean ones in the Japanese place.</summary>
    public static string WithKoreanFacts(string header)
    {
        if (JapaneseFactsRegex().Count(header) != 1)
            throw new InvalidDataException($"WiiCompiled's {FactsName} has no NTSC-J facts.");
        return JapaneseFactsRegex().Replace(header, _ => Facts);
    }

    public static string Resource(string name)
    {
        var resource = $"WheelWizard.Native.Korea.{name}";
        using var stream =
            typeof(KoreanDisc).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"{resource} is missing.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd().Replace("\r\n", "\n");
    }

    // An unchanged file keeps its time, so nothing is compiled again for it.
    private static void WriteIfDifferent(string file, string text)
    {
        if (!File.Exists(file) || File.ReadAllText(file) != text)
            File.WriteAllText(file, text);
    }

    [GeneratedRegex(@"(?m)^MKW_REGION_RANGE\(NtscJ,.*\n?")]
    private static partial Regex JapaneseRowRegex();

    [GeneratedRegex(@"\{""RMCJ01"",[^{}\n]*\},")]
    private static partial Regex JapaneseFactsRegex();
}
