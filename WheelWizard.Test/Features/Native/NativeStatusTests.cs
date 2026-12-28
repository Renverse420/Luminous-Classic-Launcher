using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Testably.Abstractions;
using WheelWizard.ApplicationData;
using WheelWizard.CustomDistributions;
using WheelWizard.Dolphin.Paths;
using WheelWizard.Native;
using WheelWizard.Settings;
using WheelWizard.Settings.Types;
using WheelWizard.Shared;
using WheelWizard.Shared.Downloads;
using WheelWizard.Shared.Processes;
using WheelWizard.Test.Features.TrackUpdates;
using WheelWizard.Test.Shared;

namespace WheelWizard.Test.Features.Native;

/// <summary>The native version's service itself, in a folder where Luminous Redux was built by launcher 1.8.0. Only Windows can have DLSS.</summary>
public sealed class NativeStatusTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("lcl-native-").FullName;
    private readonly WhWzSetting<bool> _dlss = new("NativeDlss", false);
    private readonly INvidiaDlss _nvidia = Substitute.For<INvidiaDlss>();
    private readonly IProcessLauncher _processes = Substitute.For<IProcessLauncher>();
    private readonly NativeBuildService _native;

    private string DlssFolder => Path.Combine(_root, "Native", "DLSS");
    private string BuildJson => Path.Combine(_root, "Native", "Luminous", "build.json");
    private string Config => Path.Combine(_root, "Native", "Luminous", "UserData", "Config.toml");

    public NativeStatusTests()
    {
        var location = Substitute.For<IApplicationDataLocation>();
        location.DirectoryPath.Returns(_root);
        var game = Put("game.wbfs", "a disc");
        var settings = Substitute.For<ISettingsManager>();
        settings.GAME_LOCATION.Returns(new WhWzSetting<string>("GameLocation", game));
        settings.ACTIVE_PACK.Returns(new WhWzSetting<string>("ActivePack", "luminous"));
        settings.LUMINOUS_SAVE_CHOICE.Returns(new WhWzSetting<int>("LuminousSaveChoice", 1));
        settings.CLASSIC_SAVE_CHOICE.Returns(new WhWzSetting<int>("ClassicSaveChoice", 1));
        settings.NATIVE_DLSS.Returns(_dlss);
        settings.Get(Arg.Any<Setting<string>>()).Returns(call => call.Arg<Setting<string>>().Value);
        settings.Get(Arg.Any<Setting<int>>()).Returns(call => call.Arg<Setting<int>>().Value);
        settings.Get(Arg.Any<Setting<bool>>()).Returns(call => call.Arg<Setting<bool>>().Value);
        var files = new RealFileSystem();
        var paths = new CustomDistributionPaths(location, files, settings);
        var downloads = Substitute.For<IDownloadService>();
        var distributions = new CustomDistributionSingletonService(
            files,
            NullLoggerFactory.Instance,
            settings,
            downloads,
            paths,
            Substitute.For<IPackReleaseService>(),
            NoTrackUpdates.Make()
        );
        _nvidia.Find(default!).ReturnsForAnyArgs((string?)null);
        _processes.GetProcessIds(default!).ReturnsForAnyArgs([]);
        _native = new(
            location,
            paths,
            distributions,
            settings,
            downloads,
            Substitute.For<IDolphinPaths>(),
            Substitute.For<IRetroWfcLogin>(),
            _nvidia,
            _processes
        );

        Put("Packs/Luminous/Riivolution/LuminousReduxBETA.xml", "<wiidisc/>");
        Put("Packs/Luminous/LumReduxBETA/Binaries/Version.txt", "160\nBeta 160");
        Put("Packs/Luminous/LumReduxBETA/Binaries/CodeR.pul", "code");
        Put("Native/Luminous/LuminousRedux.exe", "the program");
        Put("Native/Luminous/UserData/Config.toml", "[video]\nwindow_width = 1280\n");
        // As NTSC-J's main.dol in NativeTests' project file
        Put("Native/Disc/data/sys/main.dol", "main");
        Put("Native/Disc/data/files/rel/StaticR.rel", "rel");
        var disc = new
        {
            GamePath = game,
            Size = new FileInfo(game).Length,
            LastWriteUtc = File.GetLastWriteTimeUtc(game),
            DataPath = Path.Combine(_root, "Native", "Disc", "data"),
            DolSha256 = NativeProject.DolSha256(NativeTests.JapaneseProject),
        };
        Put("Native/Disc/disc.json", JsonSerializer.Serialize(disc));
        // Written by 1.8.0, which changed nothing in the renderer
        Put(
            "Native/Luminous/build.json",
            $$"""
            {
              "Tag": "{{NativeToolkitRelease.Tag}}",
              "PackNumber": 160,
              "PackName": "Beta 160",
              "CodeSha256": "5694d08a2e53ffcae0c3103e5ad6f6076abd960eb1f8a56577040bc1028f702b",
              "DolSha256": "{{disc.DolSha256}}",
              "GameId": "RMCJ01",
              "Choice": 1,
              "Exe": "LuminousRedux.exe",
              "BuiltUtc": "2026-12-26T09:00:00Z",
              "Recipe": 3,
              "LoginSha256": "",
              "RetroWfc": true
            }
            """
        );
    }

    public void Dispose()
    {
        // A temporary folder with other than plain letters gets links for the build (WindowsNativeToolchain.SafePath)
        var links = new DirectoryInfo(Path.Combine(Environment.GetEnvironmentVariable("ProgramData") ?? _root, "LuminousClassicLauncher"));
        if (links.Exists)
            foreach (var link in links.GetDirectories().Where(link => link.LinkTarget?.StartsWith(_root) == true))
                link.Delete();
        Directory.Delete(_root, recursive: true);
    }

    private string Put(string path, string content)
    {
        var file = Path.Combine([_root, .. path.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
        return file;
    }

    private void WasBuiltWith(string renderer, string failed = "") =>
        File.WriteAllText(
            BuildJson,
            File.ReadAllText(BuildJson)
                .Replace("\"RetroWfc\": true", $"\"RetroWfc\": true, \"Renderer\": \"{renderer}\", \"RendererFailed\": \"{failed}\"")
        );

    private (NativeBuildState, string) Status() => (_native.GetStatus(Packs.Luminous).State, _native.GetStatus(Packs.Luminous).Text);

    private void HasCard() => _nvidia.HasCard.Returns(true);

    /// <summary>NVIDIA's files are there.</summary>
    private void HasFiles() => _nvidia.Find(DlssFolder).Returns(Path.Combine(DlssFolder, "310.9.16"));

    /// <summary>On every system: only Windows can have it, whatever the settings say.</summary>
    [Fact]
    public void SwitchedOn_OnlyWindowsHasDlss()
    {
        _dlss.Set(true);
        HasCard();
        var has = NativeToolchain.ForThisSystem() is WindowsNativeToolchain;
        Assert.Equal((has, has, has), (_native.CanUseDlss, _native.UsesDlss, _native.NeedsDlssFiles));
    }

    [WindowsFact]
    public void EarlierLaunchersBuild_IsMadeAgain_ForTheFrameRate()
    {
        Assert.Equal(
            (NativeBuildState.Outdated, "Built for Beta 160; it is rebuilt before playing: Enhanced Frame Interpolation is new."),
            Status()
        );
        Assert.Null(_native.GetFrameRate(Packs.Luminous));

        // 1.9 wrote down what it changed for DLSS under another name
        File.WriteAllText(
            BuildJson,
            File.ReadAllText(BuildJson).Replace("\"RetroWfc\": true", $"\"RetroWfc\": true, \"Dlss\": \"{new string('0', 64)}\"")
        );
        Assert.EndsWith("Enhanced Frame Interpolation is new.", Status().Item2);
    }

    /// <summary>
    /// Only something new in the launcher is missing, and this computer can't build it in: the game that is there can still be played. With a new
    /// pack version it can't.
    /// </summary>
    [WindowsFact]
    public async Task WhenOnlyTheLauncherHasSomethingNew_AFailedBuildLeavesTheGamePlayable()
    {
        PutWorkspace();
        var cancelled = new CancellationToken(canceled: true);
        Assert.True((await _native.BuildAsync(Packs.Luminous, new(CancellationToken: cancelled))).IsFailure);
        Assert.Equal(NativeBuildState.Outdated, Status().Item1);

        _processes.GetProcessIds("LuminousRedux").Returns([1234]);
        Assert.Contains("is running", (await _native.BuildAsync(Packs.Luminous, new())).Error!.Message);
        Assert.Equal(NativeBuildState.Outdated, Status().Item1);
        _processes.GetProcessIds("LuminousRedux").Returns([]);

        Assert.True((await _native.BuildAsync(Packs.Luminous, new())).IsFailure);
        Assert.Equal((NativeBuildState.Ready, "Built for Beta 160 (RMCJ01, without Enhanced Frame Interpolation)."), Status());
        Assert.True(_native.Launch(Packs.Luminous).IsSuccess);

        Put("Packs/Luminous/LumReduxBETA/Binaries/Version.txt", "161\nBeta 161");
        Assert.Equal(
            (
                NativeBuildState.Outdated,
                "Built for Beta 160; it is rebuilt before playing: Beta 161 is installed, Enhanced Frame Interpolation is new."
            ),
            Status()
        );
    }

    [WindowsFact]
    public void AnotherLaunchersChanges_AreReplaced()
    {
        WasBuiltWith(new string('0', 64));
        Assert.Equal(NativeBuildState.Outdated, Status().Item1);
        Assert.EndsWith("this launcher version draws it in a newer way.", Status().Item2);
    }

    [WindowsFact]
    public void DlssSwitch_NeedsNoNewBuild()
    {
        WasBuiltWith(RendererPatch.Fingerprint);
        Assert.Equal((NativeBuildState.Ready, "Built for Beta 160 (RMCJ01)."), Status());
        HasCard();
        _dlss.Set(true);
        Assert.Equal((NativeBuildState.Ready, "Built for Beta 160 (RMCJ01, with DLSS)."), Status());
        _dlss.Set(false);
        Assert.Equal((NativeBuildState.Ready, "Built for Beta 160 (RMCJ01)."), Status());
    }

    /// <summary>The changes couldn't be built in on this computer: it plays with WiiCompiled's own renderer, until there are other changes.</summary>
    [WindowsFact]
    public void BuildWithoutTheChanges_Stays_AndSaysSo()
    {
        WasBuiltWith("", failed: RendererPatch.Fingerprint);
        Assert.Equal((NativeBuildState.Ready, "Built for Beta 160 (RMCJ01, without Enhanced Frame Interpolation)."), Status());
        Assert.NotNull(NativePlay.NoteAfterBuild(Packs.Luminous, _native.GetStatus(Packs.Luminous)));
        Assert.Null(_native.GetFrameRate(Packs.Luminous));
        _dlss.Set(true);
        Assert.Equal((NativeBuildState.Ready, "Built for Beta 160 (RMCJ01, without Enhanced Frame Interpolation and DLSS)."), Status());
        File.WriteAllText(
            BuildJson,
            File.ReadAllText(BuildJson).Replace("\"RendererFailed\"", "\"RendererError\": \"The disk is full.\", \"RendererFailed\"")
        );
        Assert.EndsWith("Enhanced Frame Interpolation and DLSS). Building with them failed: The disk is full.", Status().Item2);

        // The game wouldn't know what to do with that
        HasFiles();
        Assert.True(_native.Launch(Packs.Luminous).IsSuccess);
        Assert.DoesNotContain("dlss", File.ReadAllText(Config));

        File.WriteAllText(BuildJson, File.ReadAllText(BuildJson).Replace(RendererPatch.Fingerprint, new string('0', 64)));
        Assert.EndsWith("Enhanced Frame Interpolation is new.", Status().Item2);
    }

    /// <summary>The setting is the game's own, so it is read from and written into the game's file, and nothing else in there changes.</summary>
    [WindowsFact]
    public void FrameRate_IsTheGamesOwnSetting()
    {
        WasBuiltWith(RendererPatch.Fingerprint);
        Assert.Equal(NativeFrameRate.OfTheGame, _native.GetFrameRate(Packs.Luminous));

        File.SetAttributes(Config, FileAttributes.ReadOnly);
        Assert.True(_native.SetFrameRate(Packs.Luminous, NativeFrameRate.OfTheScreen).IsSuccess);
        Assert.True(new FileInfo(Config).IsReadOnly);
        File.SetAttributes(Config, FileAttributes.Normal);
        Assert.Equal("[video]\nframe_interpolation_fps = 1\nwindow_width = 1280\n", File.ReadAllText(Config));
        Assert.Equal(NativeFrameRate.OfTheScreen, _native.GetFrameRate(Packs.Luminous));

        File.WriteAllText(Config, "[video]\nframe_interpolation_fps = 144 # mine\n");
        Assert.Equal(144u, _native.GetFrameRate(Packs.Luminous));

        // Nothing that the launcher could add to without breaking the file
        File.WriteAllText(Config, "video.vsync = true\n");
        Assert.True(_native.SetFrameRate(Packs.Luminous, 0).IsFailure);
        Assert.Equal("video.vsync = true\n", File.ReadAllText(Config));

        File.Delete(Config);
        Assert.Null(_native.GetFrameRate(Packs.Luminous));
        Assert.True(_native.SetFrameRate(Packs.Luminous, 0).IsFailure);
        Assert.Null(_native.GetFrameRate(Packs.Classic)); // not built
    }

    [WindowsFact]
    public async Task MissingFiles_AreAskedForAtPlay_ButNotAgainRightAfterAFailure()
    {
        Assert.False(_native.NeedsDlssFiles);
        _dlss.Set(true);
        Assert.False(_native.NeedsDlssFiles); // no RTX card
        HasCard();
        Assert.True(_native.NeedsDlssFiles);

        _nvidia.DownloadAsync(default!, default!, default!).ReturnsForAnyArgs(Fail("no connection"), Ok());
        Assert.True((await _native.GetDlssFilesAsync(new())).IsFailure);
        await _nvidia.Received(1).DownloadAsync(DlssFolder, Path.Combine(_root, "Native", "Downloads"), Arg.Any<DistributionOperation>());
        Assert.False(_native.NeedsDlssFiles);

        Assert.True((await _native.GetDlssFilesAsync(new())).IsSuccess);
        Assert.True(_native.NeedsDlssFiles); // deleted again meanwhile
        HasFiles();
        Assert.False(_native.NeedsDlssFiles);
    }

    [WindowsFact]
    public void Start_TellsTheGameWhereNvidiasFilesAre()
    {
        WasBuiltWith(RendererPatch.Fingerprint);
        Assert.True(_native.Launch(Packs.Luminous).IsSuccess);
        Assert.DoesNotContain("dlss", File.ReadAllText(Config));

        HasFiles();
        Assert.True(_native.Launch(Packs.Luminous).IsSuccess);
        Assert.DoesNotContain("dlss", File.ReadAllText(Config)); // there, but switched off

        _dlss.Set(true);
        Assert.True(_native.Launch(Packs.Luminous).IsSuccess);
        Assert.Contains($"dlss_root = {JsonSerializer.Serialize($"{DlssFolder.Replace('\\', '/')}/310.9.16")}\n", File.ReadAllText(Config));
        Assert.Contains("[video]\ndlss = \"quality\"\nwindow_width = 1280\n", File.ReadAllText(Config));
        _processes.Received(3).Start(Arg.Is<ProcessStartInfo>(start => start.FileName.EndsWith("LuminousRedux.exe")));

        // Off in the game, and off in the launcher
        File.WriteAllText(Config, File.ReadAllText(Config).Replace("\"quality\"", "\"off\""));
        Assert.True(_native.Launch(Packs.Luminous).IsSuccess);
        Assert.Contains("dlss = \"off\"\n", File.ReadAllText(Config));
        _dlss.Set(false);
        Assert.True(_native.Launch(Packs.Luminous).IsSuccess);
        Assert.DoesNotContain("dlss_root", File.ReadAllText(Config));
        Assert.Contains("dlss = \"off\"\n", File.ReadAllText(Config));
    }

    /// <summary>It starts when it can't be built again.</summary>
    [WindowsFact]
    public void BuildOfLauncher19_KeepsItsDlss()
    {
        File.WriteAllText(BuildJson, File.ReadAllText(BuildJson).Replace("\"RetroWfc\": true", "\"RetroWfc\": true, \"Dlss\": \"b0aa50\""));
        HasFiles();
        _dlss.Set(true);
        Assert.True(_native.Launch(Packs.Luminous).IsSuccess);
        Assert.Contains("dlss_root", File.ReadAllText(Config));
    }

    [WindowsFact]
    public void ReadOnlySettings_DontStopTheStart_AndStayReadOnly()
    {
        WasBuiltWith(RendererPatch.Fingerprint);
        File.SetAttributes(Config, FileAttributes.ReadOnly);
        HasFiles();
        _dlss.Set(true);
        Assert.True(_native.Launch(Packs.Luminous).IsSuccess);
        Assert.Contains("dlss_root", File.ReadAllText(Config));
        Assert.True(new FileInfo(Config).IsReadOnly);
        File.SetAttributes(Config, FileAttributes.Normal);
    }

    [WindowsFact]
    public async Task SwitchingOff_DeletesNvidiasFiles_ButNotUnderARunningGame()
    {
        var file = Put("Native/DLSS/310.9.16/nvngx_dlss.dll", "NVIDIA's");
        _processes.GetProcessIds("CTGPClassic").Returns([1234]);
        var refused = await _native.RemoveDlssFilesAsync();
        Assert.Contains("CTGP Classic is running", refused.Error!.Message);
        Assert.True(File.Exists(file));

        _processes.GetProcessIds("CTGPClassic").Returns([]);
        Assert.True((await _native.RemoveDlssFilesAsync()).IsSuccess);
        Assert.False(Directory.Exists(DlssFolder));
        Assert.True(File.Exists(BuildJson));
        Assert.True((await _native.RemoveDlssFilesAsync()).IsSuccess); // nothing there
    }

    [WindowsFact]
    public async Task DeletingTheNativeVersions_TakesNvidiasFilesToo()
    {
        Put("Native/DLSS/310.9.16/nvngx_dlss.dll", "NVIDIA's");
        Put("Native/NAND/setting.txt", "the player's");
        Assert.True((await _native.RemoveAllAsync()).IsSuccess);
        Assert.Equal(["NAND"], Directory.GetFileSystemEntries(Path.Combine(_root, "Native")).Select(Path.GetFileName));
    }

    private const string Workspace = $"Native/WiiCompiled/{NativeToolkitRelease.Tag}/BuildWorkspace";

    /// <summary>WiiCompiled as far as a build needs it to come to the disc, which is none.</summary>
    private void PutWorkspace()
    {
        Put($"Native/WiiCompiled/{NativeToolkitRelease.Tag}/complete.txt", "");
        Put($"{Workspace}/projects/mkwii-ntsc-j/recomp.yml", NativeTests.JapaneseProject);
        Put($"{Workspace}/runtime/src/discord_presence.cpp", DiscordThreadTests.Source);
    }

    /// <summary>
    /// The launcher's changes don't fit these files, so they can't be built in: the game is made from WiiCompiled's own files, also where the
    /// build before this one had changed them. There is no translator here, so that doesn't work either.
    /// </summary>
    [WindowsFact]
    public async Task WhenTheChangesDontWork_TheBuildIsMadeFromWiiCompiledsOwnFiles()
    {
        PutWorkspace();
        var own = SourcePatchTests
            .Files.Where(file => file.Value.Before.Length > 0)
            .ToDictionary(file => $"{Workspace}/{file.Key}", file => file.Value.Before);
        own.Add($"{Workspace}/{RendererPatchTests.LibraryList}", RendererPatchTests.Libraries);
        foreach (var (path, content) in own)
            Put(path, content);
        RendererPatch.Set(Path.Combine(_root, Workspace), SourcePatchTests.Patch);
        Assert.All(own, file => Assert.NotEqual(file.Value, File.ReadAllText(Path.Combine(_root, file.Key))));

        var result = await _native.BuildAsync(Packs.Luminous, new());

        // The reason is the build without them, not the changes: nobody has to do anything about those
        Assert.StartsWith("The native build failed: ", result.Error!.Message);
        Assert.DoesNotContain("isn't what it was", result.Error.Message);
        Assert.All(own, file => Assert.Equal(file.Value, File.ReadAllText(Path.Combine(_root, file.Key))));
        Assert.False(File.Exists(Path.Combine(_root, Workspace, "lib/new/made.cpp")));
        Assert.False(File.Exists(Path.Combine(_root, Workspace, RendererPatch.ListName)));
    }
}
