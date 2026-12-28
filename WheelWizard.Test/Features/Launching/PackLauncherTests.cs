using WheelWizard.CustomDistributions;
using WheelWizard.Launching;
using WheelWizard.Mods;
using WheelWizard.Native;
using WheelWizard.Settings;
using WheelWizard.Settings.Types;
using WheelWizard.Shared;
using WheelWizard.Test.Features.TrackUpdates;

namespace WheelWizard.Test.Features.Launching;

public class PackLauncherTests
{
    private readonly INativeBuildService _native = Substitute.For<INativeBuildService>();
    private readonly IDistributionOperationPresentation _presentation = Substitute.For<IDistributionOperationPresentation>();
    private readonly PackLauncher _launcher;

    // Play starts a finished native version
    public PackLauncherTests()
    {
        var settings = Substitute.For<ISettingsManager>();
        settings.Get(Arg.Any<Setting<string>>()).Returns(NativePlay.Native);
        var mods = Substitute.For<IModLaunch>();
        mods.PrepareAsync(default!).ReturnsForAnyArgs(Ok());
        _native.IsSupported.Returns(true);
        _native.GetStatus(default!).ReturnsForAnyArgs(new NativeBuildStatus(NativeBuildState.Ready, ""));
        _native.Launch(default!).ReturnsForAnyArgs(Ok());
        // A progress window that only lets the work run
        _presentation
            .RunAsync(Arg.Any<string>(), Arg.Any<Func<DistributionOperation, Task<OperationResult>>>())
            .Returns(call => call.Arg<Func<DistributionOperation, Task<OperationResult>>>()(new()));
        _launcher = new(
            Packs.Luminous,
            Substitute.For<IPackLaunchService>(),
            Substitute.For<ICustomDistributionSingletonService>(),
            _presentation,
            _native,
            mods,
            NoTrackUpdates.Make(),
            settings
        );
    }

    [Fact]
    public async Task NativePlay_WithNothingMissing_ShowsNoWindow()
    {
        Assert.True((await _launcher.Launch()).IsSuccess);
        _native.Received(1).Launch(Packs.Luminous);
        Assert.Empty(_presentation.ReceivedCalls());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NvidiasMissingFiles_ComeFirst_AndTheGameStartsWithoutThemToo(bool isOnline)
    {
        _native.NeedsDlssFiles.Returns(true);
        _native.GetDlssFilesAsync(default!).ReturnsForAnyArgs(isOnline ? Ok() : Fail("Download interrupted."));

        Assert.True((await _launcher.Launch()).IsSuccess);

        Received.InOrder(() =>
        {
            _native.GetDlssFilesAsync(Arg.Any<DistributionOperation>());
            _native.Launch(Packs.Luminous);
        });
        _presentation.Received(isOnline ? 0 : 1).Warn("The game starts without DLSS. Download interrupted.");
    }

    /// <summary>Play builds what is out of date. It doesn't lose time with what hasn't worked before, and a player hears what is missing then.</summary>
    [Theory]
    [InlineData("", 0)]
    [InlineData("the changes", 1)]
    public async Task BuildWithoutTheNewRenderer_StartsToo_AndSaysSo(string failed, int notes)
    {
        var info = new NativeBuildInfo("", 1, "", "", "", "", 1, "", default, RendererFailed: failed);
        _native
            .GetStatus(default!)
            .ReturnsForAnyArgs(
                new NativeBuildStatus(NativeBuildState.Outdated, ""),
                new NativeBuildStatus(NativeBuildState.Ready, "", info)
            );
        _native.BuildAsync(default!, default!).ReturnsForAnyArgs(Ok());

        Assert.True((await _launcher.Launch()).IsSuccess);

        await _native.Received(1).BuildAsync(Packs.Luminous, Arg.Any<DistributionOperation>(), tryAgain: false);
        _native.Received(1).Launch(Packs.Luminous);
        _presentation
            .Received(notes)
            .Warn(Arg.Is<string>(note => note.Contains("without Enhanced Frame Interpolation") && note.Contains("Rebuild")));
    }

    /// <summary>A build that failed is no reason not to play, as long as the game that is there still goes with the pack.</summary>
    [Theory]
    [InlineData(NativeBuildState.Ready, 1)]
    [InlineData(NativeBuildState.Outdated, 0)]
    [InlineData(NativeBuildState.NotBuilt, 0)]
    public async Task WhenTheBuildFails_TheGameThatIsThereStarts_IfItCan(NativeBuildState afterwards, int starts)
    {
        _native
            .GetStatus(default!)
            .ReturnsForAnyArgs(new NativeBuildStatus(NativeBuildState.Outdated, ""), new NativeBuildStatus(afterwards, ""));
        _native.BuildAsync(default!, default!).ReturnsForAnyArgs(Fail("The disk is full.\n\nMore of it"));

        Assert.Equal(starts == 1, (await _launcher.Launch()).IsSuccess);

        _native.Received(starts).Launch(Packs.Luminous);
        _presentation.Received(starts).Warn("Luminous Redux starts as it was built before: building it again failed. The disk is full.");
    }
}
