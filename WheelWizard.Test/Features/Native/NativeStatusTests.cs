using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Testably.Abstractions;
using WheelWizard.ApplicationData;
using WheelWizard.CustomDistributions;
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
    private readonly IRetroWfcLogin _login = Substitute.For<IRetroWfcLogin>();
    private readonly WhWzSetting<int> _saveChoice = new("LuminousSaveChoice", 1);
    private readonly Func<NativeBuildService> _start;
    private NativeBuildService _native;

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
        settings.LUMINOUS_SAVE_CHOICE.Returns(_saveChoice);
        settings.CLASSIC_SAVE_CHOICE.Returns(new WhWzSetting<int>("ClassicSaveChoice", 1));
        settings.NATIVE_DLSS.Returns(_dlss);
        settings.Get(Arg.Any<Setting<string>>()).Returns(call => call.Arg<Setting<string>>().Value);
        settings.Get(Arg.Any<Setting<int>>()).Returns(call => call.Arg<Setting<int>>().Value);
        settings.Get(Arg.Any<Setting<bool>>()).Returns(call => call.Arg<Setting<bool>>().Value);
        var files = new RealFileSystem();
        var paths = new CustomDistributionPaths(location, files, settings);
        var downloads = Substitute.For<IDownloadService>();
        downloads.DownloadAsync(default!, default!).ReturnsForAnyArgs(new OperationError { Message = "no connection" });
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
        _start = () => new(location, paths, distributions, settings, downloads, _login, _nvidia, _processes, Substitute.For<INativeMiis>());
        _native = _start();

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
        // Written by 1.8.0, which changed nothing in the renderer of the original WiiCompiled
        Put(
            "Native/Luminous/build.json",
            $$"""
            {
              "Tag": "{{OriginalTag}}",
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

    /// <summary>patchzyy's WiiCompiled, which launchers up to 1.11 used.</summary>
    private const string OriginalTag = "v0.9.14";

    /// <summary>By this launcher, with its own WiiCompiled.</summary>
    private void WasBuiltNow() => InBuildJson($"\"Tag\": \"{OriginalTag}\"", $"\"Tag\": \"{NativeToolkitRelease.Tag}\"");

    private void TheLauncherIsStartedAgain() => _native = _start();

    private void InBuildJson(string text, string other)
    {
        var json = File.ReadAllText(BuildJson);
        Assert.Contains(text, json);
        File.WriteAllText(BuildJson, json.Replace(text, other));
    }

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

    /// <summary>What a launcher wrote down that changed the original's renderer: 1.10 and 1.11, 1.9 (DLSS only), and those before.</summary>
    [WindowsTheory]
    [InlineData("\"Renderer\": \"b0aa50\", \"RendererFailed\": \"\"", true)]
    [InlineData("\"Renderer\": \"\", \"RendererFailed\": \"b0aa50\", \"RendererError\": \"The disk is full.\"", false)]
    [InlineData("\"Dlss\": \"b0aa50\"", false)]
    [InlineData("", false)]
    public void EarlierLaunchersBuild_IsMadeAgain_WithThisLaunchersWiiCompiled(string changes, bool hasFrameRates)
    {
        if (changes.Length > 0)
            InBuildJson("\"RetroWfc\": true", $"\"RetroWfc\": true, {changes}");
        Assert.Equal(
            (
                NativeBuildState.Outdated,
                $"Built for Beta 160. Play asks before it builds the pack again: WiiCompiled {NativeToolkitRelease.Tag} is used now."
            ),
            Status()
        );
        Assert.Equal(hasFrameRates ? NativeFrameRate.OfTheGame : null, _native.GetFrameRate(Packs.Luminous));
        PutWorkspace(); // the other pack was built already: nothing to download, nothing to ask
        Assert.Equal(
            $"Built for Beta 160; it is rebuilt before playing: WiiCompiled {NativeToolkitRelease.Tag} is used now.",
            Status().Item2
        );
    }

    /// <summary>
    /// Only something new in the launcher is missing, and this computer can't build it in: the game that is there can still be played. With a new
    /// pack version it can't.
    /// </summary>
    [WindowsFact]
    public async Task WhenOnlyTheLauncherHasSomethingNew_AFailedBuildLeavesTheGamePlayable()
    {
        PutWorkspace();
        _processes.GetProcessIds("LuminousRedux").Returns([1234]);
        Assert.Contains("is running", (await _native.BuildAsync(Packs.Luminous, new())).Error!.Message);
        Assert.Equal(NativeBuildState.Outdated, Status().Item1);
        _processes.GetProcessIds("LuminousRedux").Returns([]);

        Assert.True((await _native.BuildAsync(Packs.Luminous, new())).IsFailure);
        Assert.Equal(
            (NativeBuildState.Ready, "Built for Beta 160 (RMCJ01, without Enhanced Frame Interpolation)." + RebuildHint),
            Status()
        );
        Assert.True(_native.Launch(Packs.Luminous).IsSuccess);
        InBuildJson("\"RetroWfc\": true", "\"RetroWfc\": true, \"Renderer\": \"b0aa50\""); // 1.11's
        Assert.Equal((NativeBuildState.Ready, "Built for Beta 160 (RMCJ01)." + RebuildHint), Status());

        Put("Packs/Luminous/LumReduxBETA/Binaries/Version.txt", "161\nBeta 161");
        Assert.Equal(
            (
                NativeBuildState.Outdated,
                $"Built for Beta 160; it is rebuilt before playing: Beta 161 is installed, WiiCompiled {NativeToolkitRelease.Tag} is used now."
            ),
            Status()
        );
    }

    private const string RebuildHint = " Rebuild builds it in this launcher version's newer way.";

    private bool CanWait => _native.GetStatus(Packs.Luminous).CanWait;

    /// <summary>
    /// Whoever says "Play as it is" isn't asked at every start. Not with a new pack version, and a launcher version with yet another way to build it
    /// asks once more.
    /// </summary>
    [WindowsFact]
    public void ABuildThatWasPutOff_IsReadyFromThenOn()
    {
        Assert.True(CanWait);
        _native.Postpone(Packs.Luminous);
        for (var start = 0; start < 2; start++)
        {
            Assert.Equal(NativeBuildState.Ready, Status().Item1);
            Assert.EndsWith(RebuildHint, Status().Item2);
            TheLauncherIsStartedAgain();
        }

        var thisWay = File.ReadAllText(Postponed);
        File.WriteAllText(Postponed, thisWay.Replace(NativeToolkitRelease.Tag, "v0.9.99-lc9"));
        Assert.Equal((NativeBuildState.Outdated, true), (Status().Item1, CanWait));
        File.WriteAllText(Postponed, "half a fi");
        Assert.Equal((NativeBuildState.Outdated, true), (Status().Item1, CanWait));
        File.WriteAllText(Postponed, thisWay);
        Assert.Equal(NativeBuildState.Ready, Status().Item1);
        Put("Packs/Luminous/LumReduxBETA/Binaries/Version.txt", "161\nBeta 161");
        Assert.Equal((NativeBuildState.Outdated, false), (Status().Item1, CanWait));
    }

    private string Postponed => Path.Combine(_root, "Native", "Luminous", "postponed.txt");

    /// <summary>
    /// A build that had no connection, or was cancelled, says nothing about the next one: it is tried again at the launcher's next start. When the
    /// translator or the compiler can't do it on this computer, trying that at every start would help nobody.
    /// </summary>
    [WindowsTheory]
    [InlineData(NoConnection, "no connection", false)]
    [InlineData(Cancelled, "was cancelled", false)]
    [InlineData(TheTranslatorStops, "stopped with exit code", true)]
    [InlineData(TheTranslatorIsGone, "The native build failed: ", false)] // a virus scanner looks at it, for example
    public async Task ABuildThatFailed_IsPutOffForGood_OnlyWhenThisComputerCantDoIt(string why, string message, bool isForGood)
    {
        if (why != NoConnection)
            PutWorkspace();
        if (why == TheTranslatorStops)
            PutTranslatorThatStops();
        var result = await _native.BuildAsync(Packs.Luminous, new(CancellationToken: new(canceled: why == Cancelled)));
        Assert.Contains(message, result.Error!.Message);
        Assert.Equal(NativeBuildState.Ready, Status().Item1);
        TheLauncherIsStartedAgain();
        Assert.Equal(isForGood ? NativeBuildState.Ready : NativeBuildState.Outdated, Status().Item1);
    }

    /// <summary>A build takes minutes: whoever wants to play now can stop it. Not while the new game takes the old one's place.</summary>
    [WindowsFact]
    public async Task ABuild_CanBeCancelled()
    {
        PutWorkspace();
        PutTranslatorThatStops();
        var reports = new List<DistributionProgress>();
        var progress = Substitute.For<IProgress<DistributionProgress>>();
        progress.Report(Arg.Do<DistributionProgress>(reports.Add));
        await _native.BuildAsync(Packs.Luminous, new(progress));
        Assert.True(reports[0].CanCancel);
        Assert.Contains(reports, report => report.Message?.StartsWith("Translating") == true);
        Assert.DoesNotContain(reports, report => report.CanCancel == false);
    }

    private const string NoConnection = "no connection";
    private const string Cancelled = "cancelled";
    private const string TheTranslatorStops = "the translator stops";
    private const string TheTranslatorIsGone = "the translator is gone";

    /// <summary>
    /// A new login code of Retro WFC: the game is built again, as before. Who doesn't want that, or can't, still plays, and is told. A build that only
    /// failed for that is tried again at the next start: this computer has made one like it before.
    /// </summary>
    [WindowsTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ANewLoginCode_IsAReasonToBuildAgain_ButNotToStopPlaying(bool isOlder)
    {
        if (!isOlder)
            WasBuiltNow();
        PutWorkspace();
        InBuildJson("\"LoginSha256\": \"\"", "\"LoginSha256\": \"aa\"");
        _native.Postpone(Packs.Luminous); // the launcher's newer way, before there was a new code
        async Task PlayWithTheCode(string sha)
        {
            _login.FetchAsync(default!, default!, default).ReturnsForAnyArgs(new RetroWfcLoginCode("payload.bin", sha));
            await _native.CheckLoginCodeAsync(Packs.Luminous);
        }
        await PlayWithTheCode("aa");
        Assert.Equal((NativeBuildState.Ready, false), (Status().Item1, _native.GetStatus(Packs.Luminous).HasOldLogin));

        TheLauncherIsStartedAgain();
        await PlayWithTheCode("bb");
        Assert.Equal((NativeBuildState.Outdated, true, true), (Status().Item1, CanWait, _native.GetStatus(Packs.Luminous).HasOldLogin));
        Assert.Contains("Retro WFC has a new login code", Status().Item2);

        PutTranslatorThatStops();
        Assert.Contains("stopped with exit code", (await _native.BuildAsync(Packs.Luminous, new())).Error!.Message);
        void StaysWithANote()
        {
            Assert.Equal((NativeBuildState.Ready, true), (Status().Item1, _native.GetStatus(Packs.Luminous).HasOldLogin));
            Assert.EndsWith((isOlder ? RebuildHint : "") + " Retro WFC may not let it in until you press Rebuild.", Status().Item2);
        }
        StaysWithANote();

        TheLauncherIsStartedAgain();
        Assert.Equal(NativeBuildState.Ready, Status().Item1); // before Play has asked the server
        await PlayWithTheCode("bb");
        if (isOlder)
            StaysWithANote();
        else
            Assert.Equal((NativeBuildState.Outdated, true), (Status().Item1, CanWait));

        _native.Postpone(Packs.Luminous); // "Play as it is"
        TheLauncherIsStartedAgain();
        await PlayWithTheCode("bb");
        StaysWithANote();
        TheLauncherIsStartedAgain();
        await PlayWithTheCode("cc");
        Assert.Equal(NativeBuildState.Outdated, Status().Item1);
    }

    /// <summary>A player deleted the game's settings, or the launcher was closed right after the first build: Play makes them again.</summary>
    /// <summary>
    /// The number of the save choice is built into the program. An update of the pack can drop the choice (Beta 175 did): the
    /// next build has the one that is left, and isn't built again and again for it.
    /// </summary>
    [WindowsFact]
    public void ASaveChoiceThatIsGone_IsAReasonToBuildAgain_Once()
    {
        void PutXml(params string[] choices) =>
            Put(
                "Packs/Luminous/Riivolution/LuminousReduxBETA.xml",
                $"""<wiidisc><options><section name="A"><option name="B">{string.Concat(choices.Select(choice => $"<choice name='{choice}'/>"))}</option></section></options></wiidisc>"""
            );
        WasBuiltNow();
        _saveChoice.Set(2, skipSave: true);
        InBuildJson("\"Choice\": 1", "\"Choice\": 2");
        PutXml("On", "On+OptSave");
        Assert.Equal(NativeBuildState.Ready, Status().Item1);

        PutXml("On");
        Assert.Equal(NativeBuildState.Outdated, Status().Item1);
        Assert.Contains("another save folder is chosen", Status().Item2);

        InBuildJson("\"Choice\": 2", "\"Choice\": 1"); // as the next build writes it
        Assert.Equal(NativeBuildState.Ready, Status().Item1);
    }

    [WindowsFact]
    public void WithoutUserData_TheGameStarts()
    {
        WasBuiltNow();
        Directory.Delete(Path.Combine(_root, "Native", "Luminous", "UserData"), recursive: true);
        Assert.True(_native.Launch(Packs.Luminous).IsSuccess);
        Assert.Contains("dvd_root", File.ReadAllText(Config));
    }

    /// <summary>The launcher was closed, or the computer went off, while a new build took this one's place.</summary>
    [WindowsFact]
    public void AnInterruptedSwap_IsUndone()
    {
        WasBuiltNow();
        var before = Status();
        var (native, waiting) = (
            Path.Combine(_root, "Native", "Luminous"),
            Path.Combine(_root, "Native", "Luminous.old-20261229120000000")
        );
        Directory.CreateDirectory(waiting);
        foreach (var name in new[] { "build.json", "LuminousRedux.exe" })
            File.Move(Path.Combine(native, name), Path.Combine(waiting, name));
        Put("Native/Luminous/LuminousRedux.exe", "half of the new one");
        TheLauncherIsStartedAgain();
        Assert.Equal((NativeBuildState.Ready, before.Item2), Status());
        Assert.Equal("the program", File.ReadAllText(Path.Combine(native, "LuminousRedux.exe")));
        Assert.False(Directory.Exists(waiting));
        Assert.True(File.Exists(Config));
    }

    /// <summary>A release's file that was replaced under the same tag is another WiiCompiled.</summary>
    [WindowsFact]
    public void WiiCompiled_IsThere_WhenItCameFromThePinnedDownload()
    {
        Assert.Equal(NativeToolkitRelease.Windows.Megabytes, _native.DownloadMegabytes);
        Put(Marker, $"{NativeToolkitRelease.Tag}\n{new string('0', 64)}\n");
        Assert.Equal(NativeToolkitRelease.Windows.Megabytes, _native.DownloadMegabytes);
        PutWorkspace();
        Assert.Equal(0, _native.DownloadMegabytes);
    }

    [WindowsFact]
    public void AnotherWayToBuildIt_WithTheSameWiiCompiled_IsReplaced()
    {
        WasBuiltNow();
        PutWorkspace();
        InBuildJson("\"Recipe\": 3", "\"Recipe\": 2");
        Assert.Equal(NativeBuildState.Outdated, Status().Item1);
        Assert.EndsWith("rebuilt before playing: this launcher version builds it in a newer way.", Status().Item2);
    }

    /// <summary>What was in the way may be gone the second time. There is no translator here, so that doesn't help.</summary>
    [WindowsFact]
    public async Task ABuildThatFails_IsTriedOnceMore()
    {
        PutWorkspace();
        var result = await _native.BuildAsync(Packs.Luminous, new());
        Assert.StartsWith("The native build failed: ", result.Error!.Message);
        await _login.ReceivedWithAnyArgs(2).FetchAsync(default!, default!, default);
        Assert.Equal("the program", File.ReadAllText(Path.Combine(_root, "Native", "Luminous", "LuminousRedux.exe")));
    }

    [WindowsFact]
    public void DlssSwitch_NeedsNoNewBuild()
    {
        WasBuiltNow();
        Assert.Equal((NativeBuildState.Ready, "Built for Beta 160 (RMCJ01)."), Status());
        HasCard();
        _dlss.Set(true);
        Assert.Equal((NativeBuildState.Ready, "Built for Beta 160 (RMCJ01, with DLSS)."), Status());
        _dlss.Set(false);
        Assert.Equal((NativeBuildState.Ready, "Built for Beta 160 (RMCJ01)."), Status());
    }

    /// <summary>Launcher 1.8's build has the original's renderer: the game wouldn't know what to do with NVIDIA's files.</summary>
    [WindowsFact]
    public void BuildWithoutDlss_IsNotToldAboutIt()
    {
        HasFiles();
        _dlss.Set(true);
        Assert.True(_native.Launch(Packs.Luminous).IsSuccess);
        Assert.DoesNotContain("dlss", File.ReadAllText(Config));
    }

    /// <summary>The setting is the game's own, so it is read from and written into the game's file, and nothing else in there changes.</summary>
    [WindowsFact]
    public void FrameRate_IsTheGamesOwnSetting()
    {
        WasBuiltNow();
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
        WasBuiltNow();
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
        InBuildJson("\"RetroWfc\": true", "\"RetroWfc\": true, \"Dlss\": \"b0aa50\"");
        HasFiles();
        _dlss.Set(true);
        Assert.True(_native.Launch(Packs.Luminous).IsSuccess);
        Assert.Contains("dlss_root", File.ReadAllText(Config));
    }

    [WindowsFact]
    public void ReadOnlySettings_DontStopTheStart_AndStayReadOnly()
    {
        WasBuiltNow();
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

    private const string Toolkit = $"Native/WiiCompiled/{NativeToolkitRelease.Tag}/Toolkit";
    private const string Workspace = $"Native/WiiCompiled/{NativeToolkitRelease.Tag}/BuildWorkspace";
    private const string Marker = $"Native/WiiCompiled/{NativeToolkitRelease.Tag}/complete.txt";

    /// <summary>A program that can't do anything with a translator's arguments.</summary>
    private void PutTranslatorThatStops() =>
        File.Copy(
            Path.Combine(Environment.SystemDirectory, "where.exe"),
            Put($"{Toolkit}/Translator/Translator.Cli.exe", ""),
            overwrite: true
        );

    /// <summary>WiiCompiled as far as a build needs it to come to the disc, which is none.</summary>
    private void PutWorkspace()
    {
        Put(Marker, $"{NativeToolkitRelease.Tag}\n{NativeToolkitRelease.Windows.Sha256}\n");
        Put($"{Workspace}/projects/mkwii-ntsc-j/recomp.yml", NativeTests.JapaneseProject);
    }
}
