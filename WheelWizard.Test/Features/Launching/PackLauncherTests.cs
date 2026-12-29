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

    /// <summary>A game that stays as it was built though Retro WFC has a new login code: whoever goes online with it knows why that fails.</summary>
    [Fact]
    public async Task AGameWithAnOldLoginCode_StartsWithANote()
    {
        _native.GetStatus(default!).ReturnsForAnyArgs(new NativeBuildStatus(NativeBuildState.Ready, "", HasOldLogin: true));
        Assert.True((await _launcher.Launch()).IsSuccess);
        _presentation.Received(1).Warn("Retro WFC may not let this build of Luminous Redux in. Settings > Packs, Rebuild makes a new one.");
        _native.Received(1).Launch(Packs.Luminous);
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

    /// <summary>Play builds what is out of date, and asks nothing: the first download was agreed to when the native version was chosen.</summary>
    [Theory]
    [InlineData(false, 295)]
    [InlineData(true, 0)]
    public async Task WhatIsOutOfDate_IsBuiltFirst(bool canWait, int megabytes)
    {
        _native
            .GetStatus(default!)
            .ReturnsForAnyArgs(
                new NativeBuildStatus(NativeBuildState.Outdated, "", CanWait: canWait),
                new NativeBuildStatus(NativeBuildState.Ready, "")
            );
        _native.DownloadMegabytes.Returns(megabytes);
        _native.BuildAsync(default!, default!).ReturnsForAnyArgs(Ok());

        Assert.True((await _launcher.Launch()).IsSuccess);

        await _native.Received(1).BuildAsync(Packs.Luminous, Arg.Any<DistributionOperation>());
        _native.Received(1).Launch(Packs.Luminous);
        _presentation.DidNotReceiveWithAnyArgs().Warn(default!);
        await _presentation.DidNotReceiveWithAnyArgs().AskAsync(default!, default!, default!, default!);
    }

    /// <summary>Only the launcher's WiiCompiled is newer: the player says whether to download it now, and can play without it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADownloadThatIsNotNeededToPlay_IsAskedFor(bool isWanted)
    {
        _native
            .GetStatus(default!)
            .ReturnsForAnyArgs(
                new NativeBuildStatus(NativeBuildState.Outdated, "", CanWait: true),
                new NativeBuildStatus(NativeBuildState.Ready, "")
            );
        _native.DownloadMegabytes.Returns(295);
        _native.BuildAsync(default!, default!).ReturnsForAnyArgs(Ok());
        _presentation.AskAsync(default!, default!, default!, default!).ReturnsForAnyArgs(isWanted);

        Assert.True((await _launcher.Launch()).IsSuccess);

        await _presentation
            .Received(1)
            .AskAsync(Arg.Any<string>(), Arg.Is<string>(text => text.Contains("295 MB")), Arg.Any<string>(), Arg.Any<string>());
        await _native.Received(isWanted ? 1 : 0).BuildAsync(Packs.Luminous, Arg.Any<DistributionOperation>());
        _native.Received(isWanted ? 0 : 1).Postpone(Packs.Luminous);
        _native.Received(1).Launch(Packs.Luminous);
    }

    /// <summary>The question was closed, with Esc for example: that is no answer. Nothing starts, nothing is built, and the next Play asks again.</summary>
    [Fact]
    public async Task AQuestionThatIsClosed_IsNoAnswer()
    {
        _native.GetStatus(default!).ReturnsForAnyArgs(new NativeBuildStatus(NativeBuildState.Outdated, "", CanWait: true));
        _native.DownloadMegabytes.Returns(295);
        _presentation.AskAsync(default!, default!, default!, default!).ReturnsForAnyArgs((bool?)null);

        Assert.True((await _launcher.Launch()).IsSuccess);

        await _native.DidNotReceiveWithAnyArgs().BuildAsync(default!, default!);
        _native.DidNotReceiveWithAnyArgs().Postpone(default!);
        _native.DidNotReceiveWithAnyArgs().Launch(default!);
    }

    /// <summary>Who plays online has to know what "Play as it is" means then.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheQuestion_SaysWhenRetroWfcHasANewLoginCode(bool hasOldLogin)
    {
        _native
            .GetStatus(default!)
            .ReturnsForAnyArgs(new NativeBuildStatus(NativeBuildState.Outdated, "", CanWait: true, HasOldLogin: hasOldLogin));
        _native.DownloadMegabytes.Returns(295);
        await _launcher.Launch();
        await _presentation
            .Received(1)
            .AskAsync(
                Arg.Any<string>(),
                Arg.Is<string>(text => text.Contains("Retro WFC has a new login code") == hasOldLogin),
                Arg.Any<string>(),
                Arg.Any<string>()
            );
    }

    /// <summary>Cancel starts nothing. When the game that is there can still be played, a note says that the next Play does that.</summary>
    [Theory]
    [InlineData(NativeBuildState.Ready, 1)]
    [InlineData(NativeBuildState.Outdated, 0)]
    public async Task ACancelledBuild_StartsNothing(NativeBuildState afterwards, int notes)
    {
        _native
            .GetStatus(default!)
            .ReturnsForAnyArgs(new NativeBuildStatus(NativeBuildState.Outdated, ""), new NativeBuildStatus(afterwards, ""));
        _native.BuildAsync(default!, default!).ReturnsForAnyArgs(Fail("The native build was cancelled."));
        // As the progress window does it: a cancelled job ends without an error
        _presentation
            .RunAsync(Arg.Any<string>(), Arg.Any<Func<DistributionOperation, Task<OperationResult>>>())
            .Returns(async call =>
            {
                await call.Arg<Func<DistributionOperation, Task<OperationResult>>>()(new(CancellationToken: new(canceled: true)));
                return Ok();
            });

        Assert.True((await _launcher.Launch()).IsSuccess);

        _native.DidNotReceiveWithAnyArgs().Launch(default!);
        _presentation
            .Received(notes)
            .Warn("Nothing new was built. Play starts Luminous Redux as it was built before, until the launcher is closed.");
    }

    /// <summary>A build that failed is no reason not to play, as long as the game that is there still goes with the pack.</summary>
    [Theory]
    [InlineData(NativeBuildState.Ready, 1, false)]
    [InlineData(NativeBuildState.Ready, 1, true)]
    [InlineData(NativeBuildState.Outdated, 0, false)]
    [InlineData(NativeBuildState.NotBuilt, 0, false)]
    public async Task WhenTheBuildFails_TheGameThatIsThereStarts_IfItCan(NativeBuildState afterwards, int starts, bool hasOldLogin)
    {
        _native
            .GetStatus(default!)
            .ReturnsForAnyArgs(
                new NativeBuildStatus(NativeBuildState.Outdated, ""),
                new NativeBuildStatus(afterwards, "", HasOldLogin: hasOldLogin)
            );
        _native.BuildAsync(default!, default!).ReturnsForAnyArgs(Fail("The disk is full.\n\nMore of it"));

        Assert.Equal(starts == 1, (await _launcher.Launch()).IsSuccess);

        _native.Received(starts).Launch(Packs.Luminous);
        _presentation
            .Received(starts)
            .Warn(
                "Luminous Redux starts as it was built before: building it again failed. The disk is full."
                    + (hasOldLogin ? " Retro WFC may not let it in." : "")
            );
    }
}
