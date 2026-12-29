using Microsoft.Extensions.Logging.Abstractions;
using Testably.Abstractions;
using WheelWizard.ApplicationData;
using WheelWizard.CustomDistributions;
using WheelWizard.Native;
using WheelWizard.Native.Presentation;
using WheelWizard.Settings;
using WheelWizard.Settings.Types;
using WheelWizard.Shared;
using WheelWizard.Shared.Downloads;
using WheelWizard.Test.Features.TrackUpdates;

namespace WheelWizard.Test.Features.Native;

/// <summary>What the buttons for the native version do, without a window.</summary>
public sealed class NativePresentationTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("lcl-native-buttons-").FullName;
    private readonly INativeBuildService _native = Substitute.For<INativeBuildService>();
    private readonly IDistributionOperationPresentation _operations = Substitute.For<IDistributionOperationPresentation>();
    private readonly WhWzSetting<string> _playWith = new("LuminousPlayWith", NativePlay.Dolphin);
    private readonly NativePresentation _presentation;

    public NativePresentationTests()
    {
        var settings = Substitute.For<ISettingsManager>();
        settings.LUMINOUS_PLAY_WITH.Returns(_playWith);
        settings.Get(Arg.Any<Setting<string>>()).Returns(call => call.Arg<Setting<string>>().Value);
        settings.Set(Arg.Any<Setting<string>>(), Arg.Any<string>()).Returns(call => call.Arg<Setting<string>>().Set(call.Arg<string>()));
        settings.LUMINOUS_SAVE_CHOICE.Returns(new WhWzSetting<int>("LuminousSaveChoice", 1));
        settings.ACTIVE_PACK.Returns(new WhWzSetting<string>("ActivePack", "luminous"));
        var location = Substitute.For<IApplicationDataLocation>();
        location.DirectoryPath.Returns(_root);
        var binaries = Path.Combine(_root, "Packs", "Luminous", "LumReduxBETA", "Binaries");
        Directory.CreateDirectory(binaries);
        File.WriteAllText(Path.Combine(binaries, "Version.txt"), "169\nBeta 169");
        Directory.CreateDirectory(Path.Combine(_root, "Packs", "Luminous", "Riivolution"));
        File.WriteAllText(Path.Combine(_root, "Packs", "Luminous", "Riivolution", "LuminousReduxBETA.xml"), "<wiidisc/>");
        var files = new RealFileSystem();
        var distributions = new CustomDistributionSingletonService(
            files,
            NullLoggerFactory.Instance,
            settings,
            Substitute.For<IDownloadService>(),
            new CustomDistributionPaths(location, files, settings),
            Substitute.For<IPackReleaseService>(),
            NoTrackUpdates.Make()
        );
        _native.IsSupported.Returns(true);
        // As the progress window does it: whoever cancels isn't told that it failed
        _operations
            .RunAsync(default(string)!, default!)
            .ReturnsForAnyArgs(async call =>
            {
                var result = await call.Arg<Func<DistributionOperation, Task<OperationResult>>>()(new());
                return result.IsFailure ? Ok() : result;
            });
        _presentation = new(_native, settings, _operations, distributions);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Is(NativeBuildState state, bool canWait = false) =>
        _native.GetStatus(Packs.Luminous).Returns(new NativeBuildStatus(state, "", CanWait: canWait));

    /// <summary>Rebuild, then Cancel: the game of before is still there, but nothing was built that could be offered.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Build_IsTrue_OnlyForAFinishedBuild(bool isFinished)
    {
        Is(NativeBuildState.Ready);
        _native.BuildAsync(default!, default!).ReturnsForAnyArgs(isFinished ? Ok() : Fail("The native build was cancelled."));
        Assert.Equal(isFinished, await _presentation.BuildAsync(Packs.Luminous));
    }

    /// <summary>Rebuild with a download asks first. Closing that question is no "Build".</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(null)]
    public async Task Rebuild_AsksBeforeADownload(bool? answer)
    {
        Is(NativeBuildState.Outdated, canWait: true);
        _native.DownloadMegabytes.Returns(295);
        _native.BuildAsync(default!, default!).ReturnsForAnyArgs(Ok());
        _operations.AskAsync(default!, default!, default!, default!).ReturnsForAnyArgs(answer);
        Assert.Equal(answer == true, await _presentation.BuildAsync(Packs.Luminous));
        await _native.ReceivedWithAnyArgs(answer == true ? 1 : 0).BuildAsync(default!, default!);
    }

    /// <summary>Home's Dolphin | Native switch: a build that still plays is enough. Play asks whether it should be made again.</summary>
    [Theory]
    [InlineData(NativeBuildState.Ready, false, 0)]
    [InlineData(NativeBuildState.Outdated, true, 0)]
    [InlineData(NativeBuildState.Outdated, false, 1)]
    [InlineData(NativeBuildState.NotBuilt, false, 1)]
    public async Task ChoosingNative_BuildsOnlyWhatDoesNotPlay(NativeBuildState state, bool canWait, int builds)
    {
        Is(state, canWait);
        _native.BuildAsync(default!, default!).ReturnsForAnyArgs(Ok());
        Assert.True(await _presentation.ChooseNativeAsync(Packs.Luminous));
        await _native.ReceivedWithAnyArgs(builds).BuildAsync(default!, default!);
        Assert.Equal(NativePlay.Native, _playWith.Value);
    }

    [Fact]
    public async Task ChoosingNative_WithoutAFinishedBuild_StaysWithDolphin()
    {
        Is(NativeBuildState.NotBuilt);
        _native.BuildAsync(default!, default!).ReturnsForAnyArgs(Fail("The native build was cancelled."));
        Assert.False(await _presentation.ChooseNativeAsync(Packs.Luminous));
        Assert.Equal(NativePlay.Dolphin, _playWith.Value);
    }
}
