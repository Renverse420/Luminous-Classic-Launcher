using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using WheelWizard.ApplicationData;
using WheelWizard.CustomDistributions;
using WheelWizard.Dolphin.Paths;
using WheelWizard.Settings;
using WheelWizard.Shared.Downloads;

namespace WheelWizard.Native;

/// <summary>
/// The WiiCompiled release the native builds use: its official Windows setup, whose glued-on payload holds the translator,
/// the compilers, CMake, Ninja, nodtool and the build workspace (no game code, no Retro Rewind). Pinned with its SHA-256:
/// a newer WiiCompiled can change what the steps below rely on, so a new pin comes with a new launcher version.
/// </summary>
public static class NativeToolkitRelease
{
    public const string Owner = "patchzyy";
    public const string Repository = "Wiicompiled";
    public const string Tag = "v0.9.12";
    public const string AssetName = "WiiCompiled-Setup.exe";
    public const long AssetSize = 294006771;
    public const string AssetSha256 = "8ddb2916405d3cf61627f254832abe57ea473ed0b3bcf33f9e9e094446e14311";
    public static string Url => $"https://github.com/{Owner}/{Repository}/releases/download/{Tag}/{AssetName}";
    public static string ProjectUrl => $"https://github.com/{Owner}/{Repository}";

    /// <summary>Tests: a local copy of the setup instead of the download (still checked against the SHA-256).</summary>
    public const string LocalSetupEnvironmentVariable = "LCL_WIICOMPILED_SETUP";
}

public enum NativeBuildState
{
    Unsupported,
    NotBuilt,
    Outdated,
    Ready,
}

/// <summary>What one native build was made from; when any of it changes the build is out of date.</summary>
public sealed record NativeBuildInfo(
    string Tag,
    int PackNumber,
    string PackName,
    string CodeSha256,
    string DolSha256,
    string GameId,
    int Choice,
    string Exe,
    DateTime BuiltUtc,
    int Recipe = 0
);

public sealed record NativeBuildStatus(NativeBuildState State, string Text, NativeBuildInfo? Info = null);

public interface INativeBuildService
{
    /// <summary>Windows on x64: the only system WiiCompiled's Windows setup serves.</summary>
    bool IsSupported { get; }

    string FolderPath { get; }

    NativeBuildStatus GetStatus(PackDefinition pack);

    /// <summary>Downloads and unpacks WiiCompiled once, extracts the disc once, then translates and compiles the pack.</summary>
    Task<OperationResult> BuildAsync(PackDefinition pack, DistributionOperation operation);

    /// <summary>Starts the pack's native build (built and current: see <see cref="GetStatus"/>).</summary>
    OperationResult Launch(PackDefinition pack);

    /// <summary>Deletes what the native builds put on this PC (the tools, the extracted disc, the builds); not saves, not the native NAND.</summary>
    Task<OperationResult> RemoveAllAsync();
}

/// <summary>
/// Builds a pack into a native Windows program with WiiCompiled, as WiiCompiled's own setup does for the plain game:
/// on this PC, from the player's disc and the installed pack. Layout of <c>&lt;data&gt;/Native</c>:
/// <c>WiiCompiled/&lt;tag&gt;</c> (Toolkit + BuildWorkspace), <c>Disc</c> (the disc's data partition), <c>Build/&lt;pack&gt;</c>
/// (CMake/Ninja), <c>&lt;Pack&gt;</c> (the program, its DLLs, <c>UserData</c> with Config.toml, logs and shader cache), <c>NAND</c>
/// (shared by both packs' programs) and <c>Logs</c> (the build steps' output). Saves go where the pack's XML sends them, the
/// pack's own <c>riivolution/save</c>: the same files Dolphin uses.
/// </summary>
public sealed partial class NativeBuildService(
    IApplicationDataLocation applicationData,
    ICustomDistributionPaths paths,
    ICustomDistributionSingletonService distributions,
    ISettingsManager settings,
    IDownloadService downloads,
    IDolphinPaths dolphinPaths
) : INativeBuildService
{
    /// <summary>
    /// Raised when a launcher version builds the same pack differently, so that older builds are made again.
    /// 1: every function behind a pointer is translated (<see cref="KamekCode"/>; before, the main menu ended the program), the Retro WFC
    /// login's hook is left out (the game shows its own connection error; before, going online ended the program), and so are the pack's
    /// writes into the game's instructions (before, the Deflicker setting ended the program at the next race).
    /// </summary>
    private const int Recipe = 1;

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public bool IsSupported => OperatingSystem.IsWindows() && RuntimeInformation.OSArchitecture == Architecture.X64;

    public string FolderPath => Path.Combine(applicationData.DirectoryPath, "Native");

    private string ToolkitRoot => Path.Combine(FolderPath, "WiiCompiled", NativeToolkitRelease.Tag);
    private string ToolkitDir => Path.Combine(ToolkitRoot, "Toolkit");
    private string WorkspaceDir => Path.Combine(ToolkitRoot, "BuildWorkspace");
    private string DiscDir => Path.Combine(FolderPath, "Disc");
    private string NandDir => Path.Combine(FolderPath, "NAND");
    private string LogsDir => Path.Combine(FolderPath, "Logs");

    private string BuildDir(PackDefinition pack) => Path.Combine(FolderPath, "Build", pack.Key);

    public string ProductDir(PackDefinition pack) => Path.Combine(FolderPath, pack.Id == PackId.Classic ? "Classic" : "Luminous");

    private static string ExeName(PackDefinition pack) => (pack.Id == PackId.Classic ? "CTGPClassic" : "LuminousRedux") + ".exe";

    private string BuildInfoPath(PackDefinition pack) => Path.Combine(ProductDir(pack), "build.json");

    // ---------------------------------------------------------------- status

    public NativeBuildStatus GetStatus(PackDefinition pack)
    {
        if (!IsSupported)
            return new(NativeBuildState.Unsupported, "The native PC version is for Windows (x64) only.");
        var info = ReadBuildInfo(pack);
        if (info is null || !File.Exists(Path.Combine(ProductDir(pack), info.Exe)))
            return new(NativeBuildState.NotBuilt, "Not built yet.");
        var installed = distributions.Get(pack).InstalledVersion;
        if (installed is null)
            return new(NativeBuildState.Outdated, $"Built for {info.PackName}, but {pack.Title} isn't installed now.", info);
        var reasons = new List<string>();
        if (installed.Number != info.PackNumber)
            reasons.Add($"{installed.Name} is installed");
        else if (Sha256OfFile(CodePath(pack)) is { } code && !code.Equals(info.CodeSha256, StringComparison.OrdinalIgnoreCase))
            reasons.Add("the pack's code changed");
        if (paths.GetSaveChoice(pack) != info.Choice)
            reasons.Add("another save folder is chosen");
        if (info.Tag != NativeToolkitRelease.Tag)
            reasons.Add($"WiiCompiled {NativeToolkitRelease.Tag} is used now");
        else if (info.Recipe != Recipe)
            reasons.Add("this launcher version builds it with fixes");
        if (
            ReadDiscInfo() is not { } disc
            || !disc.Matches(settings.Get<string>(settings.GAME_LOCATION))
            || disc.DolSha256 != info.DolSha256
        )
            reasons.Add("the game file changed");
        return reasons.Count == 0
            ? new(NativeBuildState.Ready, $"Built for {info.PackName} ({info.GameId}).", info)
            : new(
                NativeBuildState.Outdated,
                $"Built for {info.PackName}; it is rebuilt before playing: {string.Join(", ", reasons)}.",
                info
            );
    }

    private NativeBuildInfo? ReadBuildInfo(PackDefinition pack)
    {
        try
        {
            return File.Exists(BuildInfoPath(pack))
                ? JsonSerializer.Deserialize<NativeBuildInfo>(File.ReadAllText(BuildInfoPath(pack)), JsonOptions)
                : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private string CodePath(PackDefinition pack) => Path.Combine(paths.GetPackFolderPath(pack), "Binaries", "CodeR.pul");

    // ---------------------------------------------------------------- launch

    public OperationResult Launch(PackDefinition pack)
    {
        var info = ReadBuildInfo(pack);
        var exe = info is null ? null : Path.Combine(ProductDir(pack), info.Exe);
        if (exe is null || !File.Exists(exe))
            return Fail($"The native version of {pack.Title} isn't built.");
        if (Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)).Length > 0)
            return Fail($"The native version of {pack.Title} is already running.");
        CopyMiis(dolphinPaths.WiiFolderPath, NandDir);
        try
        {
            // The folders may have moved since the build.
            if (ReadDiscInfo() is { } disc)
                WriteConfig(pack, disc);
            using var process = Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = ProductDir(pack), UseShellExecute = false });
            return Ok();
        }
        catch (Exception ex)
        {
            return new OperationError { Message = $"The native version of {pack.Title} could not start: {ex.Message}", Exception = ex };
        }
    }

    /// <summary>
    /// The native programs have a NAND of their own and no Mii Channel, so they get Dolphin's Miis at every start: without them the
    /// license screen has none of the player's. A copy only: Dolphin's file is never written.
    /// </summary>
    public static void CopyMiis(string dolphinWiiFolder, string nand)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(dolphinWiiFolder))
                return;
            var miis = Path.Combine("shared2", "menu", "FaceLib", "RFL_DB.dat");
            var source = Path.Combine(dolphinWiiFolder, miis);
            var target = Path.Combine(nand, miis);
            if (!File.Exists(source))
                return;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            CopyIfDifferent(source, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Dolphin may be writing the file right now; the game starts with the Miis it had
        }
    }

    public async Task<OperationResult> RemoveAllAsync()
    {
        if (!await Gate.WaitAsync(0))
            return Fail("A native build is running.");
        try
        {
            // The NAND stays: the packs' settings and VR earned in the native programs are in it
            if (Directory.Exists(FolderPath))
                await Task.Run(() =>
                {
                    foreach (var dir in Directory.GetDirectories(FolderPath).Where(dir => Path.GetFileName(dir) != "NAND"))
                        DeleteDirectory(dir);
                    foreach (var file in Directory.GetFiles(FolderPath))
                        File.Delete(file);
                });
            return Ok();
        }
        catch (Exception ex)
        {
            return new OperationError { Message = $"Not everything could be deleted: {ex.Message}", Exception = ex };
        }
        finally
        {
            Gate.Release();
        }
    }

    // ---------------------------------------------------------------- build

    public async Task<OperationResult> BuildAsync(PackDefinition pack, DistributionOperation operation)
    {
        if (!IsSupported)
            return Fail("The native PC version is for Windows (x64) only.");
        if (!await Gate.WaitAsync(0))
            return Fail("A native build is already running.");
        try
        {
            var installed = distributions.Get(pack).InstalledVersion;
            if (installed is null || !File.Exists(CodePath(pack)))
                return Fail($"Install {pack.Title} first.");
            var game = settings.Get<string>(settings.GAME_LOCATION);
            if (string.IsNullOrWhiteSpace(game) || !File.Exists(game))
                return Fail("The game file set in the launcher's settings wasn't found.");
            Directory.CreateDirectory(LogsDir);

            var toolkit = await EnsureToolkitAsync(operation);
            if (toolkit.IsFailure)
                return toolkit;
            var disc = await EnsureDiscAsync(game, operation);
            if (disc.IsFailure)
                return disc.Error;
            return await Task.Run(() => TranslateAndCompileAsync(pack, installed, disc.Value, operation), operation.CancellationToken);
        }
        catch (OperationCanceledException)
        {
            return Fail("The native build was cancelled.");
        }
        catch (Exception ex)
        {
            return new OperationError { Message = $"The native build failed: {ex.Message}", Exception = ex };
        }
        finally
        {
            Gate.Release();
        }
    }

    private async Task<OperationResult> EnsureToolkitAsync(DistributionOperation operation)
    {
        var marker = Path.Combine(ToolkitRoot, "complete.txt");
        if (File.Exists(marker))
            return Ok();

        // Other versions' folders and builds go: a build dir configured with another toolkit can't be reused.
        var versions = Path.Combine(FolderPath, "WiiCompiled");
        if (Directory.Exists(versions))
            foreach (var old in Directory.GetDirectories(versions))
                DeleteDirectory(old);
        if (Directory.Exists(Path.Combine(FolderPath, "Build")))
            DeleteDirectory(Path.Combine(FolderPath, "Build"));

        var setup = Environment.GetEnvironmentVariable(NativeToolkitRelease.LocalSetupEnvironmentVariable);
        var downloaded = false;
        var earlier = Path.Combine(FolderPath, "Downloads", NativeToolkitRelease.AssetName);
        // A download an earlier, failed build left behind is used again when it is the right file
        if (
            (string.IsNullOrWhiteSpace(setup) || !File.Exists(setup))
            && File.Exists(earlier)
            && new FileInfo(earlier).Length == NativeToolkitRelease.AssetSize
        )
        {
            setup = earlier;
            downloaded = true;
        }
        if (string.IsNullOrWhiteSpace(setup) || !File.Exists(setup))
        {
            operation.Report(new(Message: $"Downloading WiiCompiled {NativeToolkitRelease.Tag} (by patchzyy, GPL-3.0)", Percent: 0));
            var downloadFolder = Path.Combine(FolderPath, "Downloads");
            Directory.CreateDirectory(downloadFolder);
            var result = await downloads.DownloadDistributionAsync(
                NativeToolkitRelease.Url,
                Path.Combine(downloadFolder, NativeToolkitRelease.AssetName),
                operation,
                useExactPath: true
            );
            if (result.IsFailure)
                return result.Error;
            setup = result.Value;
            downloaded = true;
        }

        operation.Report(new(Message: "Checking the WiiCompiled download", Percent: 0));
        var sha = await Task.Run(() => Sha256OfFile(setup!), operation.CancellationToken);
        if (!string.Equals(sha, NativeToolkitRelease.AssetSha256, StringComparison.OrdinalIgnoreCase))
        {
            if (downloaded)
                File.Delete(setup!);
            return Fail($"The WiiCompiled download isn't the file this launcher was made for (SHA-256 {sha}).");
        }

        var staging = ToolkitRoot + ".unpacking";
        if (Directory.Exists(staging))
            DeleteDirectory(staging);
        await Task.Run(
            () =>
            {
                using var zip = AppendedZip.Open(new FileStream(setup!, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16));
                var wanted = zip
                    .Entries.Where(entry => entry.FullName.StartsWith("Toolkit/") || entry.FullName.StartsWith("BuildWorkspace/"))
                    .ToList();
                var root = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;
                for (var i = 0; i < wanted.Count; i++)
                {
                    operation.CancellationToken.ThrowIfCancellationRequested();
                    var entry = wanted[i];
                    var target = Path.GetFullPath(Path.Combine(staging, entry.FullName));
                    if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException($"The payload names a path outside its folder: {entry.FullName}");
                    if (entry.FullName.EndsWith('/'))
                    {
                        Directory.CreateDirectory(target);
                        continue;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    entry.ExtractToFile(target, overwrite: true);
                    if (i % 200 == 0)
                        operation.Report(
                            new(Message: $"Unpacking WiiCompiled ({i:n0} of {wanted.Count:n0} files)", Percent: i * 100 / wanted.Count)
                        );
                }
            },
            operation.CancellationToken
        );
        Directory.Move(staging, ToolkitRoot);
        File.WriteAllText(marker, $"{NativeToolkitRelease.Tag}\n{NativeToolkitRelease.AssetSha256}\n");
        if (downloaded)
            File.Delete(setup!);
        return Ok();
    }

    private sealed record DiscInfo(string GamePath, long Size, DateTime LastWriteUtc, string DataPath, string DolSha256)
    {
        // By its name and not its folder: the game file of a portable launcher moves with it, and drive letters change.
        public bool Matches(string? gamePath) =>
            !string.IsNullOrWhiteSpace(gamePath)
            && string.Equals(Path.GetFileName(gamePath), Path.GetFileName(GamePath), StringComparison.OrdinalIgnoreCase)
            && File.Exists(gamePath)
            && new FileInfo(gamePath).Length == Size
            && new FileInfo(gamePath).LastWriteTimeUtc == LastWriteUtc;
    }

    private DiscInfo? ReadDiscInfo()
    {
        var file = Path.Combine(DiscDir, "disc.json");
        try
        {
            var disc = File.Exists(file) ? JsonSerializer.Deserialize<DiscInfo>(File.ReadAllText(file), JsonOptions) : null;
            return disc is null ? null : disc with { DataPath = MovedDataPath(disc.DataPath, DiscDir) };
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// The disc's files after the launcher's data folder was moved: they are always in <paramref name="discFolder"/>, at the
    /// same place inside it as before.
    /// </summary>
    public static string MovedDataPath(string dataPath, string discFolder)
    {
        var folderName = Path.DirectorySeparatorChar + Path.GetFileName(discFolder) + Path.DirectorySeparatorChar;
        var inside = dataPath.LastIndexOf(folderName, StringComparison.OrdinalIgnoreCase);
        return inside < 0 ? dataPath : Path.Combine(discFolder, dataPath[(inside + folderName.Length)..]);
    }

    private void WriteConfig(PackDefinition pack, DiscInfo disc)
    {
        var config = Path.Combine(ProductDir(pack), "UserData", "Config.toml");
        var existing = File.Exists(config) ? File.ReadAllText(config) : null;
        var text = ConfigToml(existing, disc.DataPath, NandDir, paths.GetPackFolderPath(pack));
        if (text != existing)
            File.WriteAllText(config, text);
    }

    private async Task<OperationResult<DiscInfo>> EnsureDiscAsync(string game, DistributionOperation operation)
    {
        if (ReadDiscInfo() is { } known && known.Matches(game) && File.Exists(Path.Combine(known.DataPath, "sys", "main.dol")))
            return known;

        operation.Report(new(Message: "Extracting the game's files from your disc image (once; about a minute)", Percent: 0));
        if (Directory.Exists(DiscDir))
            DeleteDirectory(DiscDir);
        var output = Path.Combine(DiscDir, "data");
        var run = await RunAsync(
            Path.Combine(ToolkitDir, "nodtool.exe"),
            ["extract", "-q", Path.GetFullPath(game), output],
            FolderPath,
            "nodtool-extract",
            operation.CancellationToken
        );
        if (run.IsFailure)
            return run.Error;
        var dol = Directory.EnumerateFiles(output, "main.dol", SearchOption.AllDirectories).FirstOrDefault();
        if (dol is null)
            return Fail("The disc image has no main.dol: is it a Mario Kart Wii disc?");
        var data = Path.GetDirectoryName(Path.GetDirectoryName(dol)!)!;
        var info = new FileInfo(game);
        var disc = new DiscInfo(Path.GetFullPath(game), info.Length, info.LastWriteTimeUtc, data, Sha256OfFile(dol)!);
        File.WriteAllText(Path.Combine(DiscDir, "disc.json"), JsonSerializer.Serialize(disc, JsonOptions));
        return disc;
    }

    private async Task<OperationResult> TranslateAndCompileAsync(
        PackDefinition pack,
        PackVersion installed,
        DiscInfo disc,
        DistributionOperation operation
    )
    {
        var token = operation.CancellationToken;
        var ws = SafePath(WorkspaceDir, "workspace");
        var tk = SafePath(ToolkitDir, "toolkit");
        var translator = Path.Combine(tk, "Translator", "Translator.Cli.exe");
        var threads = Environment.ProcessorCount.ToString();

        // 1. The disc's code, and the project made for it
        operation.Report(new(Message: "Preparing the translation", Percent: 5));
        Directory.CreateDirectory(Path.Combine(ws, "Assets"));
        CopyIfDifferent(Path.Combine(disc.DataPath, "sys", "main.dol"), Path.Combine(ws, "Assets", "main.dol"));
        CopyIfDifferent(Path.Combine(disc.DataPath, "files", "rel", "StaticR.rel"), Path.Combine(ws, "Assets", "StaticR.rel"));
        var projects = Directory
            .GetDirectories(Path.Combine(ws, "projects"))
            .Select(dir => (Name: Path.GetFileName(dir), Yaml: ReadOriginalProject(dir)))
            .Where(project => project.Yaml != null)
            .Select(project => (project.Name, Yaml: project.Yaml!))
            .ToList();
        var projectName = NativeProject.FindProjectForDol(projects, disc.DolSha256);
        if (projectName is null)
            return Fail(
                "WiiCompiled can't use this disc: it takes unmodified PAL, NTSC-U and NTSC-J discs of Mario Kart Wii (not the Korean one). "
                    + "Pick such a game file in the launcher's settings to build the native version."
            );
        var original = projects.First(project => project.Name == projectName).Yaml;
        var projectFile = Path.Combine(ws, "projects", projectName, "recomp.yml");
        var region = NativeProject.Region(original) ?? throw new InvalidDataException("The project file names no region.");
        var entry = NativeProject.EntryPoint(original) ?? throw new InvalidDataException("The project file names no entry point.");
        var loginHook = NativeProject.LoginHook(original) ?? throw new InvalidDataException("The project file names no login hook.");
        var gameInstructions = GameInstructions.Of(
            File.ReadAllBytes(Path.Combine(ws, "Assets", "main.dol")),
            File.ReadAllBytes(Path.Combine(ws, "Assets", "StaticR.rel")),
            NativeProject.StaticRAddress(original) ?? throw new InvalidDataException("The project file names no address for StaticR.rel.")
        );

        // Every installed pack's code is in the project: the base translation must know every address a pack patches.
        var profiles = new List<NativeProfile>();
        foreach (var other in Packs.All)
        {
            if (distributions.Get(other).InstalledVersion is null || !File.Exists(CodePath(other)))
                continue;
            var packDir = Path.Combine(ws, "PulsarPacks", other.Key);
            Directory.CreateDirectory(Path.Combine(packDir, other.PackFolder));
            var regionIndex = "PEJK".IndexOf(region[0]);
            var code = KamekCode.WithoutPatch(File.ReadAllBytes(CodePath(other)), regionIndex, loginHook);
            code = KamekCode.WithoutWritesTo(code, regionIndex, gameInstructions);
            WriteIfDifferent(Path.Combine(packDir, "CodeR.pul"), KamekCode.WithFunctionStarts(code));
            profiles.Add(NativeProject.ProfileOf(other, paths.ReadXml(other), paths.GetSaveChoice(other)));
        }
        File.WriteAllText(projectFile, NativeProject.WithPackProfiles(original, profiles));
        var codeSha = Sha256OfFile(CodePath(pack))!;

        // 2. Translation (seconds each)
        var steps = new (string Message, int Percent, string Log, string[] Arguments)[]
        {
            (
                "Translating the game's code",
                10,
                "translate-base",
                [
                    "translate-recursive",
                    entry,
                    "--project",
                    projectFile,
                    "--outdir",
                    "generated/functions",
                    "--output-metadata",
                    "generated/base_translation_output.json",
                    "--production-source-bundle",
                    "generated/base_translation_sources.bin",
                    "--no-function-files",
                    "--prune-stale",
                    "--threads",
                    threads,
                ]
            ),
            (
                "Translating the game's code",
                20,
                "base-manifest",
                [
                    "emit-base-manifest",
                    "--project",
                    projectFile,
                    "--out",
                    "build/base",
                    "--functions-dir",
                    "generated/functions",
                    "--translation-output-metadata",
                    "generated/base_translation_output.json",
                    "--region",
                    region,
                ]
            ),
            ("Translating the game's data", 23, "data-init", ["generate-data-init", "--project", projectFile]),
            (
                $"Translating {pack.Title}'s code",
                26,
                $"translate-{pack.Key}",
                [
                    "translate-mod",
                    "--project",
                    projectFile,
                    "--profile",
                    pack.Key,
                    "--base-manifest",
                    "build/base/mkwii_base_manifest.json",
                    "--base-translation-output-metadata",
                    "generated/base_translation_output.json",
                    "--code-pul",
                    $"PulsarPacks/{pack.Key}/CodeR.pul",
                    "--mod-root",
                    $"PulsarPacks/{pack.Key}/{pack.PackFolder}",
                    "--mod-name",
                    pack.Title,
                    "--region",
                    region,
                    "--out",
                    $"build/mods/{pack.Key}_full_cpp",
                    "--emit-cpp",
                    "--threads",
                    threads,
                ]
            ),
            (
                "Preparing the compile",
                32,
                $"shards-{pack.Key}",
                [
                    "emit-build-shards",
                    "--project",
                    projectFile,
                    "--base-metadata",
                    "generated/base_translation_output.json",
                    "--base-functions-dir",
                    "generated/functions",
                    "--native-source-dir",
                    "runtime/src",
                    "--out",
                    $"generated/build_shards_{pack.Key}",
                    "--resolved-profile",
                    $"build/mods/{pack.Key}_full_cpp/resolved_dispatch_profile.json",
                    "--retro-cpp-dir",
                    $"build/mods/{pack.Key}_full_cpp/cpp",
                ]
            ),
        };
        foreach (var step in steps)
        {
            operation.Report(new(Message: step.Message, Percent: step.Percent));
            var run = await RunAsync(translator, step.Arguments, ws, step.Log, token, tk);
            if (run.IsFailure)
                return run;
        }

        // 3. The window's title: the product source names the mod product; it is compiled here, never the shipped runtime.
        var product = Path.Combine(ws, "runtime", "src", "product", "retro_rewind_product.cpp");
        if (!File.Exists(product + ".original"))
            File.Copy(product, product + ".original");
        var titled = File.ReadAllText(product + ".original").Replace("\"Retro Rewind\",", JsonSerializer.Serialize(pack.Title) + ",");
        if (File.ReadAllText(product) != titled)
            File.WriteAllText(product, titled);

        // 4. Configure and compile with the bundled toolchain and the shipped precompiled libraries
        var build = BuildDir(pack);
        var bin = Path.Combine(tk, "llvm-mingw", "bin");
        var deps = Path.Combine(ws, "Dependencies");
        string Fwd(string path) => path.Replace('\\', '/');
        if (!IsBuiltWith(Path.Combine(build, "CMakeCache.txt"), Fwd(Path.Combine(bin, "x86_64-w64-mingw32-clang++.exe"))))
            DeleteDirectory(build);
        Directory.CreateDirectory(build);
        var configure = new List<string>
        {
            "-S",
            Fwd(Path.Combine(ws, "runtime")),
            "-B",
            Fwd(SafePath(build, "build")),
            "-G",
            "Ninja",
            $"-DCMAKE_MAKE_PROGRAM={Fwd(Path.Combine(tk, "Ninja", "ninja.exe"))}",
            $"-DCMAKE_C_COMPILER={Fwd(Path.Combine(bin, "x86_64-w64-mingw32-clang.exe"))}",
            $"-DCMAKE_CXX_COMPILER={Fwd(Path.Combine(bin, "x86_64-w64-mingw32-clang++.exe"))}",
            $"-DCMAKE_RC_COMPILER={Fwd(Path.Combine(bin, "x86_64-w64-mingw32-windres.exe"))}",
        };
        configure.AddRange(File.ReadAllLines(Path.Combine(ws, "native-configure-flags.txt")).Where(line => line.Trim().Length > 0));
        if (File.Exists(Path.Combine(deps, "cppwinrt", "winrt", "base.h")))
            configure.Add($"-DMKW_CPPWINRT_INCLUDE_DIR={Fwd(Path.Combine(deps, "cppwinrt"))}");
        foreach (var dependency in Directory.GetDirectories(deps).Where(dir => Path.GetFileName(dir) != "native_prebuilt"))
            configure.Add($"-DFETCHCONTENT_SOURCE_DIR_{Path.GetFileName(dependency).ToUpperInvariant()}={Fwd(dependency)}");
        var prebuilt = Path.Combine(deps, "native_prebuilt");
        configure.Add(
            File.Exists(Path.Combine(prebuilt, "provenance.json"))
                ? $"-DMKW_NATIVE_PREBUILT_DIR={Fwd(prebuilt)}"
                : "-DMKW_NATIVE_PREBUILT_DIR="
        );
        configure.Add($"-DMKW_TRANSLATED_SHARD_MANIFEST={Fwd(Path.Combine(ws, "generated", $"build_shards_{pack.Key}", "shards.cmake"))}");
        configure.Add($"-DMKW_TRANSLATED_COMPILE_JOBS={TranslatedCompileJobs()}");
        configure.Add($"-DMKW_X86_CPU_PROFILE={(System.Runtime.Intrinsics.X86.Avx2.IsSupported ? "v3" : "v2")}");
        configure.Add("-DMKW_BUILD_PLATFORM_TESTS=OFF");
        var cmake = Path.Combine(tk, "CMake", "bin", "cmake.exe");
        operation.Report(new(Message: "Preparing the compile", Percent: 36));
        var configured = await RunAsync(cmake, configure, ws, $"configure-{pack.Key}", token, tk);
        if (configured.IsFailure)
            return configured;
        operation.Report(new(Message: $"Compiling {pack.Title} for this PC (about a minute)", Percent: 40));
        var compiled = await RunAsync(
            cmake,
            ["--build", Fwd(SafePath(build, "build")), "--target", "RetroRewind", "--parallel", Environment.ProcessorCount.ToString()],
            ws,
            $"compile-{pack.Key}",
            token,
            tk,
            line =>
            {
                // Ninja: "[123/1079] Building ..."
                var match = NinjaProgressRegex().Match(line);
                if (
                    match.Success
                    && int.TryParse(match.Groups[1].Value, out var done)
                    && int.TryParse(match.Groups[2].Value, out var total)
                    && total > 0
                )
                    operation.Report(new(Percent: 40 + done * 55 / total));
            }
        );
        if (compiled.IsFailure)
            return compiled;

        // 5. The program's folder: everything but its UserData (settings, shader cache, logs) is replaced
        operation.Report(new(Message: "Putting the program in place", Percent: 96));
        var target = ProductDir(pack);
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(target))
            File.Delete(file);
        foreach (var dir in Directory.GetDirectories(target).Where(dir => Path.GetFileName(dir) != "UserData"))
            DeleteDirectory(dir);
        var exe = ExeName(pack);
        File.Copy(Path.Combine(build, "RetroRewind.exe"), Path.Combine(target, exe));
        foreach (
            var name in new[]
            {
                "dxcompiler.dll",
                "dxil.dll",
                "libc++.dll",
                "libpng16.dll",
                "libunwind.dll",
                "libz.dll",
                "libzlib1.dll",
                "SDL3.dll",
                "sqlite3.dll",
                "webgpu_dawn.dll",
                "z.dll",
                "noshaders.zip",
                "dsp_coef.bin",
                "initial_pipeline_cache.db",
            }
        )
            if (File.Exists(Path.Combine(build, name)))
                File.Copy(Path.Combine(build, name), Path.Combine(target, name), overwrite: true);
        if (Directory.Exists(Path.Combine(ToolkitDir, "Redist")))
            foreach (var dll in Directory.GetFiles(Path.Combine(ToolkitDir, "Redist"), "*.dll"))
                File.Copy(dll, Path.Combine(target, Path.GetFileName(dll)), overwrite: true);
        foreach (var name in new[] { "config", "wii_bootstrap" })
            if (Directory.Exists(Path.Combine(build, name)))
                CopyDirectory(Path.Combine(build, name), Path.Combine(target, name));
        File.WriteAllText(Path.Combine(target, "portable.txt"), "portable\n");
        Directory.CreateDirectory(Path.Combine(target, "UserData"));
        Directory.CreateDirectory(NandDir);
        WriteConfig(pack, disc);

        var info = new NativeBuildInfo(
            NativeToolkitRelease.Tag,
            installed.Number,
            installed.Name,
            codeSha,
            disc.DolSha256,
            NativeProject.GameId(original) ?? projectName,
            paths.GetSaveChoice(pack),
            exe,
            DateTime.UtcNow,
            Recipe
        );
        File.WriteAllText(BuildInfoPath(pack), JsonSerializer.Serialize(info, JsonOptions));
        operation.Report(new(Message: "Done", Percent: 100));
        return Ok();
    }

    /// <summary>
    /// WiiCompiled's own Config.toml for the program, with its <c>[paths]</c> set: the disc's files, the shared native NAND, and
    /// the pack's folder as the overlay root (the XML is found next to it, and its save line sends saves into the pack's
    /// riivolution/save). Everything else the program saved there (graphics, controls) stays.
    /// </summary>
    public static string ConfigToml(string? existing, string dvdRoot, string nandRoot, string packFolder)
    {
        static string TomlString(string path) => JsonSerializer.Serialize(path.Replace('\\', '/'));
        string[] ours =
        [
            $"dvd_root = {TomlString(dvdRoot)}",
            $"nand_root = {TomlString(nandRoot)}",
            $"overlay_roots = [{TomlString(packFolder)}]",
        ];
        var lines = (existing ?? string.Empty).Replace("\r\n", "\n").TrimEnd('\n').Split('\n').ToList();
        if (lines is [""])
            lines.Clear();
        var header = lines.FindIndex(line => line.Trim() == "[paths]");
        if (header < 0)
        {
            var section = new List<string> { "[paths]" };
            section.AddRange(ours);
            if (lines.Count > 0)
                section.Add(string.Empty);
            lines.InsertRange(0, section);
            return string.Join('\n', lines) + "\n";
        }
        var end = lines.FindIndex(header + 1, line => line.TrimStart().StartsWith('['));
        if (end < 0)
            end = lines.Count;
        for (var i = end - 1; i > header; i--)
        {
            var key = lines[i].Split('=', 2)[0].Trim();
            if (key is "dvd_root" or "nand_root" or "overlay_roots")
                lines.RemoveAt(i);
        }
        lines.InsertRange(header + 1, ours);
        return string.Join('\n', lines) + "\n";
    }

    private static string? ReadOriginalProject(string dir)
    {
        var file = Path.Combine(dir, "recomp.yml");
        if (!File.Exists(file))
            return null;
        if (!File.Exists(file + ".original"))
            File.Copy(file, file + ".original");
        return File.ReadAllText(file + ".original");
    }

    private static int TranslatedCompileJobs()
    {
        // WiiCompiled's rule: a translated TU peaks around 0.26 GB in clang; 0.5 GiB each after a 2 GiB reserve.
        var memoryGiB = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024d * 1024 * 1024);
        return Math.Max(1, Math.Min(Environment.ProcessorCount, (int)Math.Floor((memoryGiB - 2) / 0.5)));
    }

    // ---------------------------------------------------------------- processes

    private async Task<OperationResult> RunAsync(
        string exe,
        IEnumerable<string> arguments,
        string workingDirectory,
        string logName,
        CancellationToken token,
        string? toolkit = null,
        Action<string>? onLine = null
    )
    {
        var log = Path.Combine(LogsDir, logName + ".log");
        Directory.CreateDirectory(LogsDir);
        var start = new ProcessStartInfo(exe)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        if (toolkit != null)
        {
            // Only the bundled toolchain is visible, as in WiiCompiled's own build (no other compiler's headers or linker).
            var system = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            start.Environment["PATH"] = string.Join(
                ';',
                Path.Combine(toolkit, "llvm-mingw", "bin"),
                Path.Combine(toolkit, "CMake", "bin"),
                Path.Combine(toolkit, "Ninja"),
                Path.Combine(system, "System32"),
                system
            );
            start.Environment.Remove("DOTNET_ROOT");
        }

        using var writer = new StreamWriter(log, append: false, new UTF8Encoding(false)) { AutoFlush = true };
        var writeLock = new object();
        var tail = new Queue<string>();
        void Line(string? line)
        {
            if (line == null)
                return;
            lock (writeLock)
            {
                writer.WriteLine(line);
                tail.Enqueue(line);
                if (tail.Count > 12)
                    tail.Dequeue();
            }
            onLine?.Invoke(line);
        }

        writer.WriteLine($"> {exe} {string.Join(' ', start.ArgumentList)}");
        using var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, e) => Line(e.Data);
        process.ErrorDataReceived += (_, e) => Line(e.Data);
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await process.WaitForExitAsync(token);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException) { }
            throw;
        }
        process.WaitForExit(); // the output handlers' last lines
        if (process.ExitCode == 0)
            return Ok();
        string lastLines;
        lock (writeLock)
            lastLines = string.Join('\n', tail);
        return new OperationError
        {
            Message =
                $"{Path.GetFileNameWithoutExtension(exe)} stopped with exit code {process.ExitCode} ({logName}). Its output is in {log}.\n\n{lastLines}",
        };
    }

    // ---------------------------------------------------------------- files

    /// <summary>
    /// A path the native build can pass through CMake, Ninja response files and clang: plain letters, digits, spaces and
    /// <c>. _ - \ :</c>. Anything else gets a junction under ProgramData (WiiCompiled's own rule).
    /// </summary>
    private static string SafePath(string path, string kind)
    {
        var full = Path.GetFullPath(path).TrimEnd('\\');
        if (SafePathRegex().IsMatch(full))
            return full;
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(full.ToLowerInvariant())))[..16];
        foreach (var basePath in new[] { Environment.GetEnvironmentVariable("ProgramData"), Environment.GetEnvironmentVariable("PUBLIC") })
        {
            if (string.IsNullOrWhiteSpace(basePath) || !SafePathRegex().IsMatch(basePath))
                continue;
            var link = Path.Combine(basePath, "LuminousClassicLauncher", $"{kind}-{hash}");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(link)!);
                if (!Directory.Exists(link))
                {
                    using var mklink = Process.Start(
                        new ProcessStartInfo("cmd.exe")
                        {
                            ArgumentList = { "/c", "mklink", "/J", link, full },
                            CreateNoWindow = true,
                            UseShellExecute = false,
                        }
                    )!;
                    mklink.WaitForExit();
                }
                var info = new DirectoryInfo(link);
                if (
                    info.LinkTarget is { } linkTarget
                    && string.Equals(Path.GetFullPath(linkTarget).TrimEnd('\\'), full, StringComparison.OrdinalIgnoreCase)
                )
                    return link;
            }
            catch (Exception) { }
        }
        throw new IOException($"The folder {full} has characters the native build can't pass on, and no plain link to it could be made.");
    }

    private static string? Sha256OfFile(string file)
    {
        if (!File.Exists(file))
            return null;
        using var stream = File.OpenRead(file);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private static void CopyIfDifferent(string source, string target)
    {
        if (
            File.Exists(target)
            && new FileInfo(target).Length == new FileInfo(source).Length
            && Sha256OfFile(target) == Sha256OfFile(source)
        )
            return;
        File.Copy(source, target, overwrite: true);
    }

    /// <summary>
    /// Whether a build folder can be used again. CMake fails in one made with a compiler at another place: the launcher's data folder was moved,
    /// or WiiCompiled has a new version.
    /// </summary>
    public static bool IsBuiltWith(string cmakeCache, string compiler) =>
        !File.Exists(cmakeCache)
        || File.ReadLines(cmakeCache)
            .Any(line =>
                line.StartsWith("CMAKE_CXX_COMPILER:", StringComparison.Ordinal)
                && line.EndsWith("=" + compiler, StringComparison.OrdinalIgnoreCase)
            );

    private static void WriteIfDifferent(string target, byte[] content)
    {
        if (!File.Exists(target) || !File.ReadAllBytes(target).AsSpan().SequenceEqual(content))
            File.WriteAllBytes(target, content);
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
        foreach (var dir in Directory.GetDirectories(source))
            CopyDirectory(dir, Path.Combine(target, Path.GetFileName(dir)));
    }

    /// <summary>Deletes a folder; junctions inside it are removed as links, never followed.</summary>
    private static void DeleteDirectory(string path)
    {
        var info = new DirectoryInfo(path);
        if (!info.Exists)
            return;
        if (info.LinkTarget != null)
        {
            info.Delete();
            return;
        }
        foreach (var dir in info.GetDirectories())
            DeleteDirectory(dir.FullName);
        foreach (var file in info.GetFiles())
        {
            file.Attributes = FileAttributes.Normal;
            file.Delete();
        }
        info.Delete();
    }

    [GeneratedRegex(@"^\[(\d+)/(\d+)\]")]
    private static partial Regex NinjaProgressRegex();

    [GeneratedRegex(@"^[A-Za-z0-9 ._\\:-]+$")]
    private static partial Regex SafePathRegex();
}
