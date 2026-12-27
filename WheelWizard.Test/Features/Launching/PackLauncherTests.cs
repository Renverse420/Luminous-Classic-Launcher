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
}
