using System.Security.Cryptography;
using System.Text;

namespace WheelWizard.Native;

/// <summary>
/// What the launcher changes in the source of WiiCompiled's renderer (<c>Resources/Native/renderer.patch</c>, which says whose work it is): frame
/// rates above 60 at the screen's own pace, and NVIDIA DLSS on Windows. The changes are in WiiCompiled's runtime and in aurora, the part that draws.
/// Its setup for Windows has aurora ready-made, without them; there aurora is compiled along with the game. The workspace is changed before a build,
/// and put back for a game as WiiCompiled made it. A list in it says what is changed, and each file as it was stays beside the changed one, so a
/// launcher version with other changes puts back what this one did.
/// </summary>
public static class RendererPatch
{
    /// <summary>
    /// The list of the changed files, in the workspace. The name is from launcher 1.9, whose changes were only for DLSS: its list is found here, and
    /// this one there.
    /// </summary>
    public const string ListName = "dlss-files.txt";

    private const string PatchName = "WheelWizard.Native.renderer.patch";
    private const string Libraries = "Dependencies/native_prebuilt/native_prebuilt.cmake";

    /// <summary>
    /// The setup's two ready-made libraries that are aurora, and what the patch calls them in the game's own build (aurora-main/lib/CMakeLists.txt).
    /// The ready-made ones may not stay on the linker's list: if a function were missing in ours, it would take the old one without a word, and
    /// that one knows nothing of how the patch changed the data they share.
    /// </summary>
    private static readonly IReadOnlyList<(string Before, string After)> LibraryChanges =
    [
        ("\"@PKG@/lib/libaurora_gx.a\"", "\"lcl_aurora_gx\""),
        ("\"@PKG@/lib/libaurora_core.a\"", "\"lcl_aurora_core\""),
    ];

    private const string OwnAurora =
        "\n# Luminous & Classic Launcher (RendererPatch.cs): aurora with the launcher's changes, compiled with the game\n"
        + "add_subdirectory(\"${MKW_NP_AURORA_DIR}/lib\" \"${CMAKE_BINARY_DIR}/lcl_aurora\" EXCLUDE_FROM_ALL)\n";

    private static readonly Lazy<string> OwnFingerprint = new(() => FingerprintOf(ReadPatch()));

    /// <summary>Stands for everything that is changed in the renderer: when a launcher version changes something else, the game is built again.</summary>
    public static string Fingerprint => OwnFingerprint.Value;

    public static string FingerprintOf(string patch)
    {
        // Each file's name and git's ids of it, before and after: other words above the changes don't make another game
        var files = SourcePatch
            .Lines(patch)
            .Where(line => line.StartsWith("diff --git ", StringComparison.Ordinal) || line.StartsWith("index ", StringComparison.Ordinal));
        var changes = string.Concat(LibraryChanges.Select(change => change.After)) + OwnAurora + string.Concat(files);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(changes)));
    }

    /// <summary>The changes this launcher ships.</summary>
    public static string ReadPatch()
    {
        using var stream =
            typeof(RendererPatch).Assembly.GetManifestResourceStream(PatchName)
            ?? throw new InvalidOperationException($"{PatchName} is missing.");
        using var reader = new StreamReader(stream, Encoding.Latin1);
        return reader.ReadToEnd().Replace("\r\n", "\n");
    }

    /// <summary>Puts the changes into the workspace, or takes them out again.</summary>
    /// <param name="isReadyMade">Whether the setup has aurora ready-made (<see cref="NativeToolchain.HasReadyMadeRenderer"/>).</param>
    public static void Set(string workspace, bool wanted, bool isReadyMade) => Set(workspace, wanted ? ReadPatch() : null, isReadyMade);

    /// <param name="patch">Null when the workspace has to be as WiiCompiled ships it.</param>
    public static void Set(string workspace, string? patch, bool isReadyMade = true)
    {
        var list = Path.Combine(workspace, ListName);
        var before = ReadList(list);
        // Worked out in full first: if WiiCompiled isn't the one this was made for, nothing is touched
        var changed = patch is null ? [] : Changed(workspace, SourcePatch.Read(patch), before, isReadyMade);
        if (before.Count == 0 && changed.Count == 0)
            return;

        // The list comes before the changes, so whatever is interrupted here is put back the next time
        WriteList(list, before.Select(file => (file.Key, file.Value)).Concat(changed.Select(file => (file.Path, file.Before))));
        foreach (var (path, id) in before.Where(file => changed.All(other => other.Path != file.Key)))
            PutBack(workspace, path, id);
        foreach (var (path, id, text) in changed)
        {
            var file = PathOf(workspace, path);
            if (id == SourcePatch.NoFile)
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            else if (File.Exists(file) && File.ReadAllBytes(file) is var shipped && SourcePatch.IdOf(TextOf(shipped)) == id)
                Write(file + ".original", shipped);
            WriteIfDifferent(file, Encoding.Latin1.GetBytes(text));
        }
        if (changed.Count == 0)
            File.Delete(list);
        else
            WriteList(list, changed.Select(file => (file.Path, file.Before)));
    }

    /// <summary>What each file becomes, with git's id of it as WiiCompiled ships it.</summary>
    private static List<(string Path, string Before, string Text)> Changed(
        string workspace,
        IReadOnlyList<SourcePatchFile> patch,
        Dictionary<string, string> before,
        bool isReadyMade
    )
    {
        var changed = new List<(string Path, string Before, string Text)>();
        foreach (var file in patch)
        {
            if (file.IsNew && !before.ContainsKey(file.Path) && File.Exists(PathOf(workspace, file.Path)))
                throw NotWhatItWas(file.Path);
            changed.Add((file.Path, file.Before, file.Apply(file.IsNew ? "" : TextOf(Original(workspace, file.Path, file.Before)))));
        }
        if (!isReadyMade)
            return changed;
        var libraries = TextOf(Original(workspace, Libraries, before.GetValueOrDefault(Libraries)));
        changed.Add((Libraries, SourcePatch.IdOf(libraries), WithOwnAurora(libraries)));
        return changed;
    }

    /// <summary>The setup's list of its ready-made libraries, with aurora from the game's own build.</summary>
    public static string WithOwnAurora(string libraries)
    {
        if (LibraryChanges.Any(change => libraries.Split(change.Before).Length != 2))
            throw NotWhatItWas(Libraries);
        return LibraryChanges.Aggregate(libraries, (text, change) => text.Replace(change.Before, change.After)).TrimEnd('\n')
            + "\n"
            + OwnAurora;
    }

    /// <summary>A file as WiiCompiled ships it: the one kept beside it, or the file itself as long as nothing has changed it.</summary>
    /// <param name="id">Git's id of it, when it is known.</param>
    private static byte[] Original(string workspace, string path, string? id)
    {
        var file = PathOf(workspace, path);
        return new[] { file + ".original", file }
                .Where(File.Exists)
                .Select(File.ReadAllBytes)
                .FirstOrDefault(content => id is null || SourcePatch.IdOf(TextOf(content)) == id) ?? throw NotWhatItWas(path);
    }

    private static InvalidDataException NotWhatItWas(string path) =>
        new(
            $"WiiCompiled's {path} isn't what it was. If it stays like this, delete the native versions in Settings > Packs and build again."
        );

    private static void PutBack(string workspace, string path, string id)
    {
        var file = PathOf(workspace, path);
        if (id == SourcePatch.NoFile)
        {
            if (File.Exists(file))
                File.Delete(file);
            return;
        }
        // Written and not moved: with its old time, what was compiled from the changed file would count as newer and stay in the game
        WriteIfDifferent(file, Original(workspace, path, id));
        File.Delete(file + ".original");
    }

    /// <summary>The files that are changed now, each with git's id of it as WiiCompiled ships it.</summary>
    private static Dictionary<string, string> ReadList(string list) =>
        File.Exists(list)
            ? File.ReadLines(list)
                .Select(line => line.Split(' ', 2))
                .Where(line => line.Length == 2)
                .ToDictionary(line => line[1], line => line[0])
            : [];

    private static void WriteList(string list, IEnumerable<(string Path, string Before)> files)
    {
        var lines = files.DistinctBy(file => file.Path).Select(file => $"{file.Before} {file.Path}\n");
        Write(list + ".new", Encoding.UTF8.GetBytes(string.Concat(lines)));
        File.Move(list + ".new", list, overwrite: true);
    }

    private static string PathOf(string workspace, string path) => Path.Combine([workspace, .. path.Split('/')]);

    // The setup's files have Windows' line ends, git's ids and the patch go by Unix'
    private static string TextOf(byte[] content) => Encoding.Latin1.GetString(content).Replace("\r\n", "\n");

    // An unchanged file keeps its time, so nothing is compiled again for it
    private static void WriteIfDifferent(string file, byte[] content)
    {
        if (!File.Exists(file) || !File.ReadAllBytes(file).AsSpan().SequenceEqual(content))
            Write(file, content);
    }

    // On the disk before the next step counts on it: after a power cut the file could be empty otherwise, and that step done
    private static void Write(string file, byte[] content)
    {
        using var stream = File.Create(file);
        stream.Write(content);
        stream.Flush(flushToDisk: true);
    }
}
