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
        // Written by 1.8.0, which knew nothing of DLSS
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

    private void WasBuiltWith(string dlss) =>
        File.WriteAllText(
            BuildJson,
            File.ReadAllText(BuildJson).Replace("\"RetroWfc\": true", $"\"RetroWfc\": true, \"Dlss\": \"{dlss}\"")
        );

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
    public void WithoutDlss_NoBuildIsMadeAgain()
    {
        HasCard();
        Assert.Equal(new(NativeBuildState.Ready, "Built for Beta 160 (RMCJ01)."), _native.GetStatus(Packs.Luminous) with { Info = null });
        Assert.False(_native.NeedsDlssFiles);
    }

    [WindowsFact]
    public void SwitchedOn_TheGameIsBuiltAgain_WhereItMakesADifference()
    {
        _dlss.Set(true);
        Assert.Equal(NativeBuildState.Ready, _native.GetStatus(Packs.Luminous).State); // no RTX card in this computer

        HasCard();
        var status = _native.GetStatus(Packs.Luminous);
        Assert.Equal(NativeBuildState.Outdated, status.State);
        Assert.EndsWith("it is rebuilt before playing: DLSS is switched on.", status.Text);
    }

    [WindowsFact]
    public void BuiltWithDlss_ItStays_AlsoWhenDlssIsSwitchedOff()
    {
        WasBuiltWith(DlssSource.Fingerprint);
        HasCard();
        _dlss.Set(true);
        Assert.Equal((NativeBuildState.Ready, "Built for Beta 160 (RMCJ01, with DLSS)."), StateAndText());

        _dlss.Set(false);
        Assert.Equal((NativeBuildState.Ready, "Built for Beta 160 (RMCJ01)."), StateAndText());

        (NativeBuildState, string) StateAndText() => (_native.GetStatus(Packs.Luminous).State, _native.GetStatus(Packs.Luminous).Text);
    }

    [WindowsFact]
    public void AnotherLaunchersDlss_IsReplaced_OnlyWhileDlssIsOn()
    {
        WasBuiltWith(new string('0', 64));
        HasCard();
        Assert.Equal(NativeBuildState.Ready, _native.GetStatus(Packs.Luminous).State);
        _dlss.Set(true);
        Assert.EndsWith("this launcher version has a newer DLSS.", _native.GetStatus(Packs.Luminous).Text);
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

    [WindowsFact]
    public void ReadOnlySettings_DontStopTheStart_AndStayReadOnly()
    {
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

    [WindowsFact]
    public async Task BuildWithoutDlss_IsMadeFromWiiCompiledsOwnFiles()
    {
        PutWorkspace();
        var own = SourcePatchTests
            .Files.Where(file => file.Value.Before.Length > 0)
            .ToDictionary(file => $"{Workspace}/{file.Key}", file => file.Value.Before);
        own.Add($"{Workspace}/{DlssSourceTests.LibraryList}", DlssSourceTests.Libraries);
        foreach (var (path, content) in own)
            Put(path, content);
        DlssSource.Set(Path.Combine(_root, Workspace), SourcePatchTests.Patch); // the build before this one had DLSS in it
        Assert.All(own, file => Assert.NotEqual(file.Value, File.ReadAllText(Path.Combine(_root, file.Key))));

        Assert.True((await _native.BuildAsync(Packs.Luminous, new())).IsFailure);

        Assert.All(own, file => Assert.Equal(file.Value, File.ReadAllText(Path.Combine(_root, file.Key))));
        Assert.False(File.Exists(Path.Combine(_root, Workspace, "lib/new/made.cpp")));
        Assert.False(File.Exists(Path.Combine(_root, Workspace, DlssSource.ListName)));
    }

    /// <summary>Without the files that DLSS changes.</summary>
    [WindowsTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailedBuild_SaysHowToBuildWithoutDlss_WhenItWasOneWithDlss(bool dlss)
    {
        PutWorkspace();
        _dlss.Set(dlss);

        var result = await _native.BuildAsync(Packs.Luminous, new());

        Assert.True(result.IsFailure);
        Assert.Contains("The native build failed: ", result.Error.Message);
        const string advice =
            "The build with NVIDIA DLSS didn't work. If it fails again, switch DLSS off in Settings > Packs to build without it.";
        Assert.Equal(dlss, result.Error.Message.StartsWith(advice));
        Assert.Equal(dlss, result.Error.Message.Contains("isn't what it was"));
        Assert.False(File.Exists(Path.Combine(_root, Workspace, DlssSource.ListName)));
    }
}
