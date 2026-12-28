using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using WheelWizard.ApplicationData;
using WheelWizard.CustomDistributions;
using WheelWizard.Dolphin.Paths;
using WheelWizard.Settings;
using WheelWizard.Shared.Downloads;
using WheelWizard.Shared.Processes;

namespace WheelWizard.Native;

public enum NativeBuildState
{
    Unsupported,
    NotBuilt,
    Outdated,
    Ready,
}

/// <summary>What one native build was made from; when any of it changes the build is out of date.</summary>
/// <param name="LoginSha256">Retro WFC's login code at the time of the build; empty when the server couldn't be reached.</param>
/// <param name="RetroWfc">Whether that code is built in; false too when the translator couldn't take it.</param>
/// <param name="Renderer">The launcher's changes to the renderer that are in it (<see cref="RendererPatch.Fingerprint"/>); empty when it is WiiCompiled's own.</param>
/// <param name="RendererFailed">Those that couldn't be built in on this computer, so that it has WiiCompiled's own; empty when that wasn't so.</param>
/// <param name="RendererFailures">How many builds in a row had to do without them.</param>
/// <param name="RendererError">What went wrong the last time.</param>
/// <param name="Dlss">Written by launcher 1.9 only, for a build with NVIDIA DLSS; now <paramref name="Renderer"/> says so.</param>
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
    int Recipe = 0,
    string LoginSha256 = "",
    bool RetroWfc = false,
    string Renderer = "",
    string RendererFailed = "",
    int RendererFailures = 0,
    string RendererError = "",
    string Dlss = ""
);

public sealed record NativeBuildStatus(NativeBuildState State, string Text, NativeBuildInfo? Info = null);

/// <summary>The frame rates that aren't just a number, as the game's Config.toml has them.</summary>
public static class NativeFrameRate
{
    /// <summary>The game's own 60 pictures a second.</summary>
    public const uint OfTheGame = 0;

    /// <summary>As many as the screen shows.</summary>
    public const uint OfTheScreen = 1;
}

public interface INativeBuildService
{
    /// <summary>Windows (x64) and macOS: the systems with a <see cref="NativeToolchain"/>.</summary>
    bool IsSupported { get; }

    /// <summary>The first build's download, in MB; 0 when WiiCompiled is there already.</summary>
    int DownloadMegabytes { get; }

    string FolderPath { get; }

    /// <summary>The Wii's own storage as the native versions have it, for both packs: their settings, ratings and Miis.</summary>
    string NandFolderPath { get; }

    NativeBuildStatus GetStatus(PackDefinition pack);

    /// <summary>
    /// Downloads and unpacks WiiCompiled once, extracts the disc once, then translates and compiles the pack. When that doesn't work with the
    /// launcher's own changes to the renderer (<see cref="RendererPatch"/>), the game is built without them; its status says so, and why.
    /// </summary>
    /// <param name="tryAgain">Whether to try those changes again where they have failed in several builds.</param>
    Task<OperationResult> BuildAsync(PackDefinition pack, DistributionOperation operation, bool tryAgain = false);

    /// <summary>
    /// Asks Retro WFC, before Play, whether its login code is still the one built in; if not, <see cref="GetStatus"/> says so from then on.
    /// Without an answer within a few seconds nothing changes: the game starts as it is.
    /// </summary>
    Task CheckLoginCodeAsync(PackDefinition pack);

    /// <summary>Starts the pack's native build (built and current: see <see cref="GetStatus"/>).</summary>
    OperationResult Launch(PackDefinition pack);

    /// <summary>Deletes what the native builds put on this computer (the tools, the extracted disc, the builds); not saves, not the native NAND.</summary>
    Task<OperationResult> RemoveAllAsync();

    /// <summary>
    /// How many pictures a second the pack's native version shows (<see cref="NativeFrameRate"/>, or a number picked in the game); null when it
    /// isn't built, or has WiiCompiled's own renderer.
    /// </summary>
    uint? GetFrameRate(PackDefinition pack);

    /// <summary>Sets it for the game's next start.</summary>
    OperationResult SetFrameRate(PackDefinition pack, uint rate);

    /// <summary>Whether NVIDIA DLSS is something for this computer: its native version can have it, and it has an NVIDIA RTX card.</summary>
    bool CanUseDlss { get; }

    /// <summary>Whether DLSS is switched on, for both packs. Never where the native version can't have it.</summary>
    bool UsesDlss { get; }

    /// <summary>Whether NVIDIA's own files for DLSS are here. The game plays without them too, but then without DLSS.</summary>
    bool HasDlssFiles { get; }

    /// <summary>
    /// Whether Play should get those files first: DLSS is on, but they are gone, or this launcher version uses newer ones. After a try that
    /// didn't work, not for the next ten minutes.
    /// </summary>
    bool NeedsDlssFiles { get; }

    /// <summary>Downloads what is missing of NVIDIA's files.</summary>
    Task<OperationResult> GetDlssFilesAsync(DistributionOperation operation);

    /// <summary>Deletes NVIDIA's files. The builds stay as they are.</summary>
    Task<OperationResult> RemoveDlssFilesAsync();
}

/// <summary>
/// Builds a pack into a native Windows or Mac program with WiiCompiled, as WiiCompiled's own setup does for the plain game: on this computer,
/// from the player's disc and the installed pack. What differs between the systems is in <see cref="NativeToolchain"/>. Layout of
/// <c>&lt;data&gt;/Native</c>: <c>WiiCompiled/&lt;tag&gt;</c> (tools + workspace), <c>Disc</c> (the disc's data partition), <c>Build/&lt;pack&gt;</c>
/// (CMake/Ninja), <c>&lt;Pack&gt;</c> (the program, its libraries, <c>UserData</c> with Config.toml, logs and shader cache), <c>NAND</c>
/// (shared by both packs' programs), <c>DLSS/&lt;version&gt;</c> (NVIDIA's files, when a player wants them) and <c>Logs</c> (the build steps'
/// output). Saves go where the pack's XML sends them, the pack's own <c>riivolution/save</c>: the same files Dolphin uses.
/// </summary>
public sealed partial class NativeBuildService(
    IApplicationDataLocation applicationData,
    ICustomDistributionPaths paths,
    ICustomDistributionSingletonService distributions,
    ISettingsManager settings,
    IDownloadService downloads,
    IDolphinPaths dolphinPaths,
    IRetroWfcLogin retroWfcLogin,
    INvidiaDlss nvidiaDlss,
    IProcessLauncher processes
) : INativeBuildService
{
    /// <summary>
    /// Raised when a launcher version builds the same pack differently, so that older builds are made again.
    /// 1: every function behind a pointer is translated (<see cref="KamekCode"/>; before, the main menu ended the program), the Retro WFC
    /// login's hook is left out (the game shows its own connection error; before, going online ended the program), and so are the pack's
    /// writes into the game's instructions (before, the Deflicker setting ended the program at the next race).
    /// 2: Retro WFC's login code is built in (<see cref="RetroWfcLogin"/>), and the pack's instructions stay exactly as they are: the runtime
    /// allows those writes instead (<see cref="PackWrites"/>).
    /// 3: the game never waits for Discord (<see cref="DiscordThread"/>; before, it stood still for a second at every loading screen when Discord
    /// didn't answer).
    /// What is changed in the renderer doesn't count here: <see cref="RendererPatch.Fingerprint"/> stands for that.
    /// </summary>
    private const int Recipe = 3;

    /// <summary>
    /// In so many builds in a row the changes to the renderer have to fail before they aren't tried any more. Once can be a full disk, a virus
    /// scanner that has a file open, or a lost connection.
    /// </summary>
    private const int EnoughFailures = 3;

    private static readonly TimeSpan LoginCheckTime = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan LoginDownloadTime = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan LoginCheckEvery = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan DlssRetryEvery = TimeSpan.FromMinutes(10);

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    // The steps' programs: a compiler that went on after the launcher was closed would have the files open that the next build has to change
    private static readonly HelperProcesses Tools = new();

    // By game id: Retro WFC's login code as last seen, and when it was asked for
    private readonly ConcurrentDictionary<string, string> _loginNow = new();
    private readonly ConcurrentDictionary<string, DateTime> _loginChecked = new();

    // The packs whose build only lacks what is new in the launcher, and that couldn't be built again since it was started
    private readonly ConcurrentDictionary<PackId, bool> _staysAsBuilt = new();

    private const string FrameRateKey = "frame_interpolation_fps";

    private DateTime _dlssFailed;

    private readonly NativeToolchain? _toolchain = NativeToolchain.ForThisSystem();

    private NativeToolchain Toolchain => _toolchain ?? throw new PlatformNotSupportedException(Unsupported);

    private const string Unsupported = "The native version is for Windows (x64) and macOS only.";

    public bool IsSupported => _toolchain != null;

    public int DownloadMegabytes => _toolchain is null || Directory.Exists(ToolkitRoot) ? 0 : _toolchain.Package.Megabytes;

    public string FolderPath => Path.Combine(applicationData.DirectoryPath, "Native");

    private string ToolkitRoot => Path.Combine(FolderPath, "WiiCompiled", NativeToolkitRelease.Tag);
    private string ToolkitDir => Path.Combine(ToolkitRoot, Toolchain.ToolkitFolder);
    private string WorkspaceDir => Path.Combine(ToolkitRoot, Toolchain.WorkspaceFolder);
    private string DiscDir => Path.Combine(FolderPath, "Disc");
    public string NandFolderPath => Path.Combine(FolderPath, "NAND");
    private string LogsDir => Path.Combine(FolderPath, "Logs");
    private string LoginDir => Path.Combine(FolderPath, "RetroWfc");
    private string DlssDir => Path.Combine(FolderPath, "DLSS");

    private string BuildDir(PackDefinition pack) => Path.Combine(FolderPath, "Build", pack.Key);

    private string BuildPath(PackDefinition pack) => Toolchain.SafePath(BuildDir(pack), "build").Replace('\\', '/');

    public string ProductDir(PackDefinition pack) => Path.Combine(FolderPath, pack.Id == PackId.Classic ? "Classic" : "Luminous");

    private string BuildInfoPath(PackDefinition pack) => Path.Combine(ProductDir(pack), "build.json");

    private string ConfigPath(PackDefinition pack) => Path.Combine(ProductDir(pack), "UserData", "Config.toml");

    // ---------------------------------------------------------------- status

    public NativeBuildStatus GetStatus(PackDefinition pack)
    {
        if (!IsSupported)
            return new(NativeBuildState.Unsupported, Unsupported);
        var info = ReadBuildInfo(pack);
        if (info is null || !Path.Exists(Path.Combine(ProductDir(pack), info.Exe)))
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
        if (_loginNow.TryGetValue(info.GameId, out var login) && login != info.LoginSha256)
            reasons.Add(info.LoginSha256.Length == 0 ? "Retro WFC can be reached now" : "Retro WFC has a new login code");
        // When only this is missing and the computer can't build at the moment, the game that is there still goes with the pack
        if (
            info.Renderer != RendererPatch.Fingerprint
            && info.RendererFailed != RendererPatch.Fingerprint
            && (reasons.Count > 0 || !_staysAsBuilt.ContainsKey(pack.Id))
        )
            reasons.Add(
                info.Renderer.Length == 0 ? "Enhanced Frame Interpolation is new" : "this launcher version draws it in a newer way"
            );
        var parts = info.GameId + (info.RetroWfc ? "" : ", without Retro WFC");
        if (info.Renderer.Length == 0)
            parts += UsesDlss ? ", without Enhanced Frame Interpolation and DLSS" : ", without Enhanced Frame Interpolation";
        else if (UsesDlss)
            parts += ", with DLSS";
        var failure = info.RendererError.Length == 0 ? "" : $" Building with them failed: {info.RendererError}";
        return reasons.Count == 0
            ? new(NativeBuildState.Ready, $"Built for {info.PackName} ({parts}).{failure}", info)
            : new(
                NativeBuildState.Outdated,
                $"Built for {info.PackName}; it is rebuilt before playing: {string.Join(", ", reasons)}.",
                info
            );
    }

    public async Task CheckLoginCodeAsync(PackDefinition pack)
    {
        if (!IsSupported || ReadBuildInfo(pack) is not { } info || info.Recipe != Recipe)
            return; // it is built again anyway, with the code of that moment
        if (_loginChecked.TryGetValue(info.GameId, out var last) && DateTime.UtcNow - last < LoginCheckEvery)
            return;
        _loginChecked[info.GameId] = DateTime.UtcNow;
        if (await retroWfcLogin.FetchAsync(info.GameId, LoginDir, LoginCheckTime) is { } code)
            _loginNow[info.GameId] = code.Sha256;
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
        if (exe is null || !Path.Exists(exe))
            return Fail($"The native version of {pack.Title} isn't built.");
        if (IsRunning(pack))
            return Fail($"The native version of {pack.Title} is already running.");
        CopyMiis(dolphinPaths.WiiFolderPath, NandFolderPath);
        try
        {
            // The folders may have moved since the build.
            if (ReadDiscInfo() is { } disc)
                WriteConfig(pack, disc, info!);
            processes.Start(Toolchain.StartOf(exe));
            return Ok();
        }
        catch (Exception ex)
        {
            return new OperationError { Message = $"The native version of {pack.Title} could not start: {ex.Message}", Exception = ex };
        }
    }

    private bool IsRunning(PackDefinition pack) =>
        processes.GetProcessIds(NativeToolchain.ProcessName(Toolchain.ProgramName(pack))).Count > 0;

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

    // ---------------------------------------------------------------- frame rate

    public uint? GetFrameRate(PackDefinition pack)
    {
        if (!IsSupported || ReadBuildInfo(pack) is not { Renderer.Length: > 0 } || !File.Exists(ConfigPath(pack)))
            return null;
        try
        {
            var written = NativeConfig.Read(File.ReadAllText(ConfigPath(pack)), "video", FrameRateKey);
            return uint.TryParse(written, NumberStyles.None, CultureInfo.InvariantCulture, out var rate) ? rate : NativeFrameRate.OfTheGame;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null; // the game is saving its settings right now
        }
    }

    public OperationResult SetFrameRate(PackDefinition pack, uint rate)
    {
        try
        {
            var text = NativeConfig.Write(
                File.ReadAllText(ConfigPath(pack)),
                "video",
                FrameRateKey,
                rate.ToString(CultureInfo.InvariantCulture)
            );
            if (text is null)
                return Fail($"{ConfigPath(pack)} was changed by hand. Set Enhanced Frame Interpolation in the game (F10) or in that file.");
            WriteConfigFile(ConfigPath(pack), text);
            return Ok();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new OperationError { Message = $"Enhanced Frame Interpolation could not be changed: {ex.Message}", Exception = ex };
        }
    }

    // ---------------------------------------------------------------- DLSS

    public bool CanUseDlss => _toolchain is { TakesDlss: true } && nvidiaDlss.HasCard;

    public bool UsesDlss => _toolchain is { TakesDlss: true } && settings.Get(settings.NATIVE_DLSS);

    public bool HasDlssFiles => nvidiaDlss.Find(DlssDir) != null;

    public bool NeedsDlssFiles => UsesDlss && CanUseDlss && !HasDlssFiles && DateTime.UtcNow - _dlssFailed >= DlssRetryEvery;

    public async Task<OperationResult> GetDlssFilesAsync(DistributionOperation operation)
    {
        if (!await Gate.WaitAsync(0))
            return Fail("A native build is running.");
        try
        {
            var result = await nvidiaDlss.DownloadAsync(DlssDir, Path.Combine(FolderPath, "Downloads"), operation);
            _dlssFailed = result.IsFailure ? DateTime.UtcNow : default;
            return result;
        }
        finally
        {
            Gate.Release();
        }
    }

    public async Task<OperationResult> RemoveDlssFilesAsync()
    {
        if (!await Gate.WaitAsync(0))
            return Fail("A native build is running.");
        try
        {
            if (Packs.All.FirstOrDefault(IsRunning) is { } running)
                return Fail($"The native version of {running.Title} is running and may use DLSS. Close it, then switch DLSS off.");
            await Task.Run(() => DeleteDirectory(DlssDir));
            return Ok();
        }
        catch (Exception ex)
        {
            return new OperationError { Message = $"NVIDIA's DLSS files could not be deleted: {ex.Message}", Exception = ex };
        }
        finally
        {
            Gate.Release();
        }
    }

    // ---------------------------------------------------------------- build

    public async Task<OperationResult> BuildAsync(PackDefinition pack, DistributionOperation operation, bool tryAgain = false)
    {
        if (!IsSupported)
            return Fail(Unsupported);
        if (!await Gate.WaitAsync(0))
            return Fail("A native build is already running.");
        try
        {
            if (IsRunning(pack))
                return Fail($"The native version of {pack.Title} is running. Close it, then build again.");
            var result = await BuildNowAsync(pack, operation, tryAgain);
            if (result.IsSuccess)
                _staysAsBuilt.TryRemove(pack.Id, out _);
            else if (!operation.CancellationToken.IsCancellationRequested)
                _staysAsBuilt[pack.Id] = true;
            return result;
        }
        finally
        {
            Gate.Release();
        }
    }

    private async Task<OperationResult> BuildNowAsync(PackDefinition pack, DistributionOperation operation, bool tryAgain)
    {
        try
        {
            var installed = distributions.Get(pack).InstalledVersion;
            if (installed is null || !File.Exists(CodePath(pack)))
                return Fail($"Install {pack.Title} first.");
            var game = settings.Get<string>(settings.GAME_LOCATION);
            if (string.IsNullOrWhiteSpace(game) || !File.Exists(game))
                return Fail("The game file set in the launcher's settings wasn't found.");
            operation.Report(new(Message: "Checking this computer's compiler", Percent: 0));
            var computer = await Toolchain.CheckComputerAsync();
            if (computer.IsFailure)
                return computer;
            Directory.CreateDirectory(LogsDir);

            var toolkit = await EnsureToolkitAsync(operation);
            if (toolkit.IsFailure)
                return toolkit;
            var disc = await EnsureDiscAsync(game, operation);
            if (disc.IsFailure)
                return disc.Error;
            return await Task.Run(() => MakeAsync(pack, installed, disc.Value, operation, tryAgain), operation.CancellationToken);
        }
        catch (OperationCanceledException)
        {
            return Fail("The native build was cancelled.");
        }
        catch (Exception ex)
        {
            return Failed(ex);
        }
    }

    private static OperationError Failed(Exception ex) => new() { Message = $"The native build failed: {ex.Message}", Exception = ex };

    /// <summary>
    /// The game with the launcher's changes to the renderer. When they can't be built in on this computer it is made as WiiCompiled made it: what
    /// they are for must not cost anybody the game. The next builds try them again, but not for ever: on a computer that never can they would only
    /// cost time (<see cref="EnoughFailures"/>).
    /// </summary>
    private async Task<OperationResult> MakeAsync(
        PackDefinition pack,
        PackVersion installed,
        DiscInfo disc,
        DistributionOperation operation,
        bool tryAgain
    )
    {
        var before = ReadBuildInfo(pack);
        var (failures, error) =
            before?.RendererFailed == RendererPatch.Fingerprint ? (before.RendererFailures, before.RendererError) : (0, "");
        if (tryAgain || failures < EnoughFailures)
        {
            // Once more right away: what is compiled already stays, so that takes little time, and what was in the way may be gone
            var changed = await WithChangesAsync();
            if (changed.IsFailure)
                changed = await WithChangesAsync();
            if (changed.IsSuccess)
                return await PutInPlaceAsync(pack, disc, changed.Value, operation);
            // The program's last lines come behind an empty one; they are in its log, too
            (failures, error) = (failures + 1, changed.Error.Message.Split('\n')[0].Trim());
        }
        var original = await TranslateAndCompileAsync(pack, installed, disc, operation, isChanged: false);
        return original.IsSuccess
            ? await PutInPlaceAsync(pack, disc, original.Value with { RendererFailures = failures, RendererError = error }, operation)
            : original.Error;

        async Task<OperationResult<NativeBuildInfo>> WithChangesAsync()
        {
            OperationResult<NativeBuildInfo> result;
            try
            {
                result = await TranslateAndCompileAsync(pack, installed, disc, operation, isChanged: true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                result = Failed(ex);
            }
            operation.CancellationToken.ThrowIfCancellationRequested();
            return result;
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

        var package = Toolchain.Package;
        var setup = Environment.GetEnvironmentVariable(NativeToolkitRelease.LocalSetupEnvironmentVariable);
        var downloaded = false;
        var earlier = Path.Combine(FolderPath, "Downloads", package.AssetName);
        // A download an earlier, failed build left behind is used again when it is the right file
        if (
            (string.IsNullOrWhiteSpace(setup) || !File.Exists(setup))
            && File.Exists(earlier)
            && new FileInfo(earlier).Length == package.Size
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
                package.Url,
                Path.Combine(downloadFolder, package.AssetName),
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
        if (!string.Equals(sha, package.Sha256, StringComparison.OrdinalIgnoreCase))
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
                Toolchain.Unpack(
                    setup!,
                    staging,
                    percent => operation.Report(new(Message: "Unpacking WiiCompiled", Percent: percent)),
                    operation.CancellationToken
                ),
            operation.CancellationToken
        );
        Directory.Move(staging, ToolkitRoot);
        File.WriteAllText(marker, $"{NativeToolkitRelease.Tag}\n{package.Sha256}\n");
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

    private void WriteConfig(PackDefinition pack, DiscInfo disc, NativeBuildInfo info)
    {
        var config = ConfigPath(pack);
        var existing = File.Exists(config) ? File.ReadAllText(config) : null;
        var hasDlss = info.Renderer.Length > 0 || info.Dlss.Length > 0;
        var dlss = UsesDlss && hasDlss ? nvidiaDlss.Find(DlssDir) : null;
        var text = NativeConfig.ForStart(existing, disc.DataPath, NandFolderPath, paths.GetPackFolderPath(pack), dlss);
        if (text != existing)
            WriteConfigFile(config, text);
    }

    // Somebody may keep the game from changing their settings with a read-only file. It stays one, but the folders have to be right
    private static void WriteConfigFile(string config, string text)
    {
        var file = new FileInfo(config);
        var isReadOnly = file is { Exists: true, IsReadOnly: true };
        if (isReadOnly)
            file.IsReadOnly = false;
        File.WriteAllText(config, text);
        if (isReadOnly)
            file.IsReadOnly = true;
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
            Toolchain.Nodtool(ToolkitDir),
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

    /// <summary>Makes the program, in the pack's build folder, and says what it is made from.</summary>
    /// <param name="isChanged">With the launcher's changes to the renderer, or without.</param>
    private async Task<OperationResult<NativeBuildInfo>> TranslateAndCompileAsync(
        PackDefinition pack,
        PackVersion installed,
        DiscInfo disc,
        DistributionOperation operation,
        bool isChanged
    )
    {
        // The output of a build without the changes doesn't take the place of what went wrong with them
        string LogOf(string step) => isChanged ? step : step + "-original";
        var token = operation.CancellationToken;
        var ws = Toolchain.SafePath(WorkspaceDir, "workspace");
        var tk = Toolchain.SafePath(ToolkitDir, "toolkit");
        var translator = Toolchain.Translator(tk);
        var threads = Environment.ProcessorCount.ToString();

        // 1. The disc's code, and the project made for it
        operation.Report(new(Message: "Preparing the translation", Percent: 5));
        Directory.CreateDirectory(Path.Combine(ws, "Assets"));
        CopyIfDifferent(Path.Combine(disc.DataPath, "sys", "main.dol"), Path.Combine(ws, "Assets", "main.dol"));
        CopyIfDifferent(Path.Combine(disc.DataPath, "files", "rel", "StaticR.rel"), Path.Combine(ws, "Assets", "StaticR.rel"));
        KoreanDisc.AddProject(ws);
        var projects = Directory
            .GetDirectories(Path.Combine(ws, "projects"))
            .Select(dir => (Name: Path.GetFileName(dir), Yaml: ReadOriginalProject(dir)))
            .Where(project => project.Yaml != null)
            .Select(project => (project.Name, Yaml: project.Yaml!))
            .ToList();
        var projectName = NativeProject.FindProjectForDol(projects, disc.DolSha256);
        if (projectName is null)
            return Fail(
                "The native version can't be made from this disc: it takes unmodified PAL, NTSC-U, NTSC-J and NTSC-K discs of Mario Kart Wii. "
                    + "Pick such a game file in the launcher's settings to build the native version."
            );
        var original = projects.First(project => project.Name == projectName).Yaml;
        var projectFile = Path.Combine(ws, "projects", projectName, "recomp.yml");
        KoreanDisc.SetRuntime(ws, KoreanDisc.IsKorean(original));
        DiscordThread.Use(ws);
        // For DLSS, too, whether it is switched on or not: the game takes it when NVIDIA's files are there
        RendererPatch.Set(ws, isChanged, Toolchain.HasReadyMadeRenderer);
        var region = NativeProject.Region(original) ?? throw new InvalidDataException("The project file names no region.");
        var entry = NativeProject.EntryPoint(original) ?? throw new InvalidDataException("The project file names no entry point.");
        var loginHook = NativeProject.LoginHook(original) ?? throw new InvalidDataException("The project file names no login hook.");
        var gameInstructions = GameInstructions.Of(
            File.ReadAllBytes(Path.Combine(ws, "Assets", "main.dol")),
            File.ReadAllBytes(Path.Combine(ws, "Assets", "StaticR.rel")),
            NativeProject.StaticRAddress(original) ?? throw new InvalidDataException("The project file names no address for StaticR.rel.")
        );

        var gameId = NativeProject.GameId(original) ?? throw new InvalidDataException("The project file names no game.");
        var codeSha = Sha256OfFile(CodePath(pack))!;

        // Retro WFC's login code: the server's of now, the one kept from an earlier build when the server doesn't answer, or none (the game then shows
        // its own connection error on Retro WFC, and Play builds again once the server answers)
        var login = await retroWfcLogin.FetchAsync(gameId, LoginDir, LoginDownloadTime, token) ?? retroWfcLogin.Kept(gameId, LoginDir);
        if (login != null)
            _loginNow[gameId] = login.Sha256;

        // Every installed pack's code is in the project: the base translation must know every address a pack patches.
        void WriteProject(bool withLogin)
        {
            var profiles = new List<NativeProfile>();
            var writes = new SortedSet<uint>();
            foreach (var other in Packs.All)
            {
                if (distributions.Get(other).InstalledVersion is null || !File.Exists(CodePath(other)))
                    continue;
                var packDir = Path.Combine(ws, "PulsarPacks", other.Key);
                Directory.CreateDirectory(Path.Combine(packDir, other.PackFolder));
                var regionIndex = "PEJK".IndexOf(region[0]);
                var code = File.ReadAllBytes(CodePath(other));
                writes.UnionWith(KamekCode.WritesTo(code, regionIndex, gameInstructions));
                // With the login code the translator takes the pack's own hook out by itself
                if (!withLogin)
                    code = KamekCode.WithoutPatch(code, regionIndex, loginHook);
                WriteIfDifferent(Path.Combine(packDir, "CodeR.pul"), KamekCode.WithFunctionStarts(code));
                profiles.Add(NativeProject.ProfileOf(other, paths.ReadXml(other), paths.GetSaveChoice(other)));
            }
            File.WriteAllText(projectFile, KoreanDisc.ForTranslator(NativeProject.WithPackProfiles(original, profiles, withLogin)));
            PackWrites.Allow(ws, writes);
            LoginCodePort.Set(ws, gameId, withLogin);
        }

        // 2. Translation (seconds each)
        (string Message, int Percent, string Log, string[] Arguments)[] Steps(RetroWfcLoginCode? loginCode) =>
            [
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
                        .. loginCode is null ? Array.Empty<string>() : ["--retro-wfc-payload", loginCode.File],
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
            ];
        async Task<OperationResult> TranslateAsync(RetroWfcLoginCode? loginCode)
        {
            WriteProject(loginCode != null);
            foreach (var step in Steps(loginCode))
            {
                operation.Report(new(Message: step.Message, Percent: step.Percent));
                var run = await RunAsync(translator, step.Arguments, ws, LogOf(step.Log), token, tk);
                if (run.IsFailure)
                    return run;
                if (step.Log == "base-manifest" && KoreanDisc.IsKorean(original))
                    KoreanDisc.NameManifest(Path.Combine(ws, "build", "base", "mkwii_base_manifest.json"));
            }
            return Ok();
        }

        var hasLogin = login != null;
        var translated = await TranslateAsync(login);
        if (translated.IsFailure && hasLogin)
        {
            // A login code this translator can't take: everything but Retro WFC must go on working
            hasLogin = false;
            translated = await TranslateAsync(null);
        }
        if (translated.IsFailure)
            return translated.Error;

        // 3. The program's icon and the window's title: the product source names the mod product; it is compiled here, never the shipped runtime.
        var product = Path.Combine(ws, "runtime", "src", "product", "retro_rewind_product.cpp");
        if (!File.Exists(product + ".original"))
            File.Copy(product, product + ".original");
        var titled = File.ReadAllText(product + ".original").Replace("\"Retro Rewind\",", JsonSerializer.Serialize(pack.Title) + ",");
        if (File.ReadAllText(product) != titled)
            File.WriteAllText(product, titled);
        Toolchain.SetIcon(pack, ws);

        // 4. Configure and compile
        var build = BuildDir(pack);
        Directory.CreateDirectory(build);
        string Fwd(string path) => path.Replace('\\', '/');
        var buildPath = BuildPath(pack);
        var compilerVersion = Path.Combine(build, "compiler.txt");
        if (
            !IsBuiltWith(Path.Combine(build, "CMakeCache.txt"), Toolchain.Compiler(tk))
            || File.Exists(compilerVersion) && File.ReadAllText(compilerVersion) != Toolchain.CompilerVersion
            || MadeAt(build) is { } before && !before.Equals(buildPath, StringComparison.OrdinalIgnoreCase)
        )
            DeleteDirectory(build);
        Directory.CreateDirectory(build);
        File.WriteAllText(compilerVersion, Toolchain.CompilerVersion);
        File.WriteAllText(Path.Combine(build, BuildPlaceFile), buildPath);
        var processors = Environment.ProcessorCount;
        var jobs = Toolchain.TranslatedCompileJobs(processors, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024d * 1024 * 1024));
        string[] configure =
        [
            "-S",
            Fwd(Path.Combine(ws, "runtime")),
            "-B",
            buildPath,
            "-G",
            "Ninja",
            .. Toolchain.ConfigureArguments(tk, ws),
            $"-DMKW_TRANSLATED_SHARD_MANIFEST={Fwd(Path.Combine(ws, "generated", $"build_shards_{pack.Key}", "shards.cmake"))}",
            $"-DMKW_TRANSLATED_COMPILE_JOBS={jobs}",
            $"-DMKW_X86_CPU_PROFILE={(System.Runtime.Intrinsics.X86.Avx2.IsSupported ? "v3" : "v2")}",
            "-DMKW_BUILD_PLATFORM_TESTS=OFF",
        ];
        var cmake = Toolchain.CMake(tk);
        operation.Report(new(Message: "Preparing the compile", Percent: 36));
        var configured = await RunAsync(cmake, configure, ws, LogOf($"configure-{pack.Key}"), token, tk);
        if (configured.IsFailure)
            return configured.Error;
        operation.Report(new(Message: $"Compiling {pack.Title} for this {NativePlay.Computer} (a minute or more)", Percent: 40));
        var compiled = await RunAsync(
            cmake,
            ["--build", buildPath, "--target", "RetroRewind", "--parallel", processors.ToString()],
            ws,
            LogOf($"compile-{pack.Key}"),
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
            return compiled.Error;

        return new NativeBuildInfo(
            NativeToolkitRelease.Tag,
            installed.Number,
            installed.Name,
            codeSha,
            disc.DolSha256,
            gameId,
            paths.GetSaveChoice(pack),
            Toolchain.ProgramName(pack),
            DateTime.UtcNow,
            Recipe,
            login?.Sha256 ?? "",
            hasLogin,
            Renderer: isChanged ? RendererPatch.Fingerprint : "",
            RendererFailed: isChanged ? "" : RendererPatch.Fingerprint
        );
    }

    /// <summary>5. The program's folder: everything but its UserData (settings, shader cache, logs) is replaced.</summary>
    private async Task<OperationResult> PutInPlaceAsync(
        PackDefinition pack,
        DiscInfo disc,
        NativeBuildInfo info,
        DistributionOperation operation
    )
    {
        var ws = Toolchain.SafePath(WorkspaceDir, "workspace");
        var tk = Toolchain.SafePath(ToolkitDir, "toolkit");
        operation.Report(new(Message: "Putting the program in place", Percent: 96));
        var target = ProductDir(pack);
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(target))
            File.Delete(file);
        foreach (var dir in Directory.GetDirectories(target).Where(dir => Path.GetFileName(dir) != "UserData"))
            DeleteDirectory(dir);
        var placed = await Toolchain.PutInPlaceAsync(
            pack,
            tk,
            ws,
            BuildPath(pack),
            target,
            (program, arguments, log) => RunAsync(program, arguments, ws, log, operation.CancellationToken, tk)
        );
        if (placed.IsFailure)
            return placed;
        File.WriteAllText(Path.Combine(target, "portable.txt"), "portable\n");
        Directory.CreateDirectory(Path.Combine(target, "UserData"));
        Directory.CreateDirectory(NandFolderPath);
        WriteConfig(pack, disc, info);
        File.WriteAllText(BuildInfoPath(pack), JsonSerializer.Serialize(info, JsonOptions));
        operation.Report(new(Message: "Done", Percent: 100));
        return Ok();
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
            Toolchain.SetEnvironment(start.Environment, toolkit);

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
        Tools.Add(process);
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

    public const string BuildPlaceFile = "folder.txt";

    /// <summary>
    /// The path a build folder was made at, or null when it doesn't say. CMake goes on only there: after the launcher's folder was moved (the
    /// portable mode, another drive) the build starts from nothing.
    /// </summary>
    public static string? MadeAt(string build)
    {
        var place = Path.Combine(build, BuildPlaceFile);
        if (File.Exists(place))
            return File.ReadAllText(place);
        // Up to launcher 1.4.0 only CMake wrote it down
        const string line = "CMAKE_CACHEFILE_DIR:INTERNAL=";
        var cache = Path.Combine(build, "CMakeCache.txt");
        return File.Exists(cache)
            ? File.ReadLines(cache).FirstOrDefault(text => text.StartsWith(line, StringComparison.Ordinal))?[line.Length..].Trim()
            : null;
    }

    private static void WriteIfDifferent(string target, byte[] content)
    {
        if (!File.Exists(target) || !File.ReadAllBytes(target).AsSpan().SequenceEqual(content))
            File.WriteAllBytes(target, content);
    }

    /// <summary>Deletes a folder; links inside it are removed as links, never followed.</summary>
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
        if (!OperatingSystem.IsWindows())
        {
            info.Delete(recursive: true); // doesn't follow links; a Mac app is full of them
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
}
