using System.IO.Abstractions;
using Microsoft.Extensions.Logging;
using Testably.Abstractions;
using WheelWizard.CustomDistributions;
using WheelWizard.Launching;
using WheelWizard.Localization;
using WheelWizard.Models.Enums;
using WheelWizard.Settings;
using WheelWizard.Shared;
using WheelWizard.Shared.Calendar;
using WheelWizard.Shared.Downloads;
using WheelWizard.Shared.MessageTranslations;
using WheelWizard.TrackUpdates;
using WheelWizard.Views.Shell.ViewModels;

namespace WheelWizard.Test.Views.Shell.ViewModels;

public class HomeViewModelTests
{
    [Fact]
    public async Task OlderStatusResponse_CannotOverwriteNewerState()
    {
        using var fixture = new Fixture();
        var older = new TaskCompletionSource<WheelWizardStatus>();
        var newer = new TaskCompletionSource<WheelWizardStatus>();
        fixture.Launcher.GetCurrentStatus().Returns(older.Task, newer.Task);
        var first = fixture.Model.RefreshAsync();
        var second = fixture.Model.RefreshAsync();
        newer.SetResult(WheelWizardStatus.Ready);
        await second;
        older.SetResult(WheelWizardStatus.NotInstalled);
        await first;

        Assert.Equal(WheelWizardStatus.Ready, fixture.Model.Status);
        Assert.True(fixture.Model.CanExecuteMain);
    }

    [Fact]
    public async Task OverlappingClicks_StartOneOperation_AndRestoreInteraction()
    {
        using var fixture = new Fixture();
        fixture.Launcher.GetCurrentStatus().Returns(WheelWizardStatus.NotInstalled);
        var install = new TaskCompletionSource<OperationResult>();
        fixture.Launcher.Install().Returns(install.Task);
        await fixture.Model.RefreshAsync();

        var first = fixture.Model.ExecuteMainAsync();
        await fixture.Model.ExecuteMainAsync();
        Assert.True(fixture.Model.IsBusy);
        Assert.False(fixture.Model.CanExecuteMain);
        fixture.Presentation.Received(1).SetCloseGuarded(true);
        install.SetResult(Ok());
        await first;

        await fixture.Launcher.Received(1).Install();
        fixture.Presentation.Received(1).SetCloseGuarded(false);
        Assert.False(fixture.Model.IsBusy);
        Assert.True(fixture.Model.IsInteractable);
    }

    [Fact]
    public async Task ThrowingUpdate_RestoresNavigationAndShowsError()
    {
        using var fixture = new Fixture();
        fixture.Launcher.GetCurrentStatus().Returns(WheelWizardStatus.OutOfDate);
        fixture.Launcher.Update().Returns(Task.FromException<OperationResult>(new IOException("disk full")));
        await fixture.Model.RefreshAsync();

        await fixture.Model.ExecuteMainAsync();

        fixture.Presentation.Received(1).ShowError(Arg.Is<OperationError>(error => error.Exception is IOException));
        fixture.Presentation.Received(1).SetCloseGuarded(false);
        Assert.True(fixture.Model.CanExecuteMain);
    }

    [Fact]
    public async Task FailedPackUpdate_ShowsAPlainError()
    {
        using var fixture = new Fixture();
        fixture.Launcher.GetCurrentStatus().Returns(WheelWizardStatus.OutOfDate);
        fixture.Launcher.Update().Returns((OperationResult)Fail("setup failed"));
        await fixture.Model.RefreshAsync();

        await fixture.Model.ExecuteMainAsync();

        fixture.Presentation.Received(1).ShowError(Arg.Any<OperationError>());
    }

    [Theory]
    [InlineData(WheelWizardStatus.Ready)]
    [InlineData(WheelWizardStatus.NoServerButInstalled)]
    public async Task PlayAndOfflinePlay_UseLauncherAndRefreshAfterCompletion(WheelWizardStatus status)
    {
        using var fixture = new Fixture();
        fixture.Launcher.GetCurrentStatus().Returns(status);
        fixture.Launcher.Launch().Returns(Ok());
        await fixture.Model.RefreshAsync();
        var actionStarted = false;
        fixture.Model.MainActionStarted += (_, _) => actionStarted = true;

        await fixture.Model.ExecuteMainAsync();

        Assert.True(actionStarted);
        await fixture.Launcher.Received(1).Launch();
        await fixture.Launcher.Received(2).GetCurrentStatus();
    }

    [Fact]
    public async Task IncompleteConfiguration_NavigatesToSettingsWithoutLaunching()
    {
        using var fixture = new Fixture();
        fixture.Launcher.GetCurrentStatus().Returns(WheelWizardStatus.ConfigNotFinished);
        await fixture.Model.RefreshAsync();

        await fixture.Model.ExecuteMainAsync();

        fixture.Presentation.Received(1).OpenSettings();
        await fixture.Launcher.DidNotReceive().Launch();
    }

    [Fact]
    public async Task ABrokenSetup_ExplainsWhatIsMissing_AndHidesOnceFixed()
    {
        using var fixture = new Fixture();
        fixture.Launcher.GetCurrentStatus().Returns(WheelWizardStatus.ConfigNotFinished);
        fixture
            .Settings.ValidateCorePathSettings()
            .Returns(
                Ok(
                    new SettingsValidationReport(
                        [
                            new(SettingsValidationCode.InvalidUserFolderPath, "UserFolderPath", ""),
                            new(SettingsValidationCode.InvalidGameLocation, "GameLocation", ""),
                        ]
                    )
                )
            );

        await fixture.Model.RefreshAsync();

        Assert.True(fixture.Model.IsRepairVisible);
        Assert.Equal(TranslationFunctions.t("onboarding.repair_user_folder"), fixture.Model.RepairMessage);

        fixture.Launcher.GetCurrentStatus().Returns(WheelWizardStatus.Ready);
        await fixture.Model.RefreshAsync();

        Assert.False(fixture.Model.IsRepairVisible);
    }

    [Fact]
    public async Task DisposedModel_IgnoresPendingStatusResponse()
    {
        using var fixture = new Fixture();
        var pending = new TaskCompletionSource<WheelWizardStatus>();
        fixture.Launcher.GetCurrentStatus().Returns(pending.Task);
        var refresh = fixture.Model.RefreshAsync();
        fixture.Model.Dispose();
        pending.SetResult(WheelWizardStatus.Ready);

        await refresh;

        Assert.Equal(WheelWizardStatus.Loading, fixture.Model.Status);
        Assert.False(fixture.Model.CanExecuteMain);
    }

    private static TrackUpdate Tracks(int number) =>
        new()
        {
            Number = number,
            Oldest = 0,
            OldestBeta = 159,
            Files = [],
        };

    [Fact]
    public async Task NewTracks_OfferAnUpdate_AndPlayAfterIt()
    {
        using var fixture = new Fixture();
        var update = Tracks(1);
        fixture.Launcher.FindNewTracks().Returns(update, null as TrackUpdate);
        fixture.Launcher.UpdateTracks(update).Returns(Ok());

        await fixture.Model.RefreshAsync();

        Assert.Equal(WheelWizardStatus.NewTracks, fixture.Model.Status);
        Assert.Equal(TranslationFunctions.t("action.update"), fixture.Model.ButtonText);
        Assert.Equal("Download", fixture.Model.IconName);
        Assert.True(fixture.Model.CanExecuteMain);

        await fixture.Model.ExecuteMainAsync();

        await fixture.Launcher.Received(1).UpdateTracks(update);
        await fixture.Launcher.DidNotReceive().Launch();
        fixture.Presentation.Received(1).SetCloseGuarded(true);
        Assert.Equal(WheelWizardStatus.Ready, fixture.Model.Status);
        Assert.Equal(TranslationFunctions.t("action.play"), fixture.Model.ButtonText);
    }

    [Fact]
    public async Task ACancelledTrackUpdate_LeavesPlay()
    {
        using var fixture = new Fixture();
        fixture.Launcher.FindNewTracks().Returns(Tracks(2));
        fixture.Launcher.UpdateTracks(Arg.Any<TrackUpdate>()).Returns(Ok());
        fixture.Launcher.Launch().Returns(Ok());
        await fixture.Model.RefreshAsync();
        await fixture.Model.ExecuteMainAsync();

        Assert.Equal(WheelWizardStatus.Ready, fixture.Model.Status);
        fixture.Presentation.DidNotReceive().ShowError(Arg.Any<OperationError>());

        await fixture.Model.ExecuteMainAsync();

        await fixture.Launcher.Received(1).Launch();
        await fixture.Launcher.Received(1).UpdateTracks(Arg.Any<TrackUpdate>());
    }

    [Fact]
    public async Task ATrackUpdateThatFails_SaysWhy_AndLeavesPlay()
    {
        using var fixture = new Fixture();
        fixture.Launcher.FindNewTracks().Returns(Tracks(2));
        fixture.Launcher.UpdateTracks(Arg.Any<TrackUpdate>()).Returns((OperationResult)Fail("Tracks/1.szs came damaged"));
        await fixture.Model.RefreshAsync();

        await fixture.Model.ExecuteMainAsync();

        fixture.Presentation.Received(1).ShowError(Arg.Is<OperationError>(error => error.Message.Contains("damaged")));
        Assert.Equal(WheelWizardStatus.Ready, fixture.Model.Status);
    }

    [Fact]
    public async Task TracksThatCameInAnotherWay_TakeTheOfferAway()
    {
        using var fixture = new Fixture();
        fixture.TrackUpdates.GetInstalledNumber(Packs.Luminous).Returns(1);
        fixture.Launcher.FindNewTracks().Returns(Tracks(2), null as TrackUpdate);
        await fixture.Model.RefreshAsync();
        Assert.Equal(WheelWizardStatus.NewTracks, fixture.Model.Status);
        Assert.Equal("Beta 167 · Track Update 2 is out", fixture.Model.VersionText);

        await fixture.Model.CheckForNewsAsync();
        Assert.Equal(WheelWizardStatus.NewTracks, fixture.Model.Status);

        // the drive with the pack isn't there for a moment: no reason to offer an installation
        fixture.Files.File.Exists("pack.xml").Returns(false);
        await fixture.Model.CheckForNewsAsync();
        Assert.Equal(WheelWizardStatus.NewTracks, fixture.Model.Status);
        fixture.Files.File.Exists("pack.xml").Returns(true);
        await fixture.Launcher.Received(1).FindNewTracks();

        // "Launch on startup" has brought them and started the game
        fixture.TrackUpdates.GetInstalledNumber(Packs.Luminous).Returns(2);
        await fixture.Model.CheckForNewsAsync();

        Assert.Equal(WheelWizardStatus.Ready, fixture.Model.Status);
        Assert.Equal("Beta 167, Track Update 2 · newest", fixture.Model.VersionText);
    }

    [Fact]
    public async Task PlayWorksBeforeTheServerSaysWhetherThereAreNewTracks()
    {
        using var fixture = new Fixture();
        var answer = new TaskCompletionSource<TrackUpdate?>();
        fixture.Launcher.FindNewTracks().Returns(answer.Task, Task.FromResult<TrackUpdate?>(null));
        fixture.Launcher.Launch().Returns(Ok());
        await fixture.Model.RefreshAsync();

        Assert.Equal(WheelWizardStatus.Ready, fixture.Model.Status);
        await fixture.Model.ExecuteMainAsync();
        answer.SetResult(Tracks(1));

        await fixture.Launcher.Received(1).Launch();
        Assert.Equal(WheelWizardStatus.Ready, fixture.Model.Status);
    }

    [Fact]
    public async Task AnOutdatedBeta_IsUpdatedFirst()
    {
        using var fixture = new Fixture();
        fixture.Launcher.GetCurrentStatus().Returns(WheelWizardStatus.OutOfDate);
        fixture.Launcher.FindNewTracks().Returns(Tracks(1));

        await fixture.Model.RefreshAsync();

        Assert.Equal(WheelWizardStatus.OutOfDate, fixture.Model.Status);
        await fixture.Launcher.DidNotReceive().FindNewTracks();
    }

    [Fact]
    public async Task APageThatStaysOpen_LooksAgainAfterAWhile()
    {
        var time = new ManualTimeProvider();
        using var fixture = new Fixture(time);
        fixture.Launcher.FindNewTracks().Returns(null as TrackUpdate, Tracks(1));
        await fixture.Model.RefreshAsync();
        Assert.Equal(WheelWizardStatus.Ready, fixture.Model.Status);

        time.Seconds = 599;
        await fixture.Model.CheckForNewsAsync();
        Assert.Equal(WheelWizardStatus.Ready, fixture.Model.Status);
        await fixture.Launcher.Received(1).FindNewTracks();

        time.Seconds = 600;
        await fixture.Model.CheckForNewsAsync();
        Assert.Equal(WheelWizardStatus.NewTracks, fixture.Model.Status);
        await fixture.Model.CheckForNewsAsync();
        await fixture.Launcher.Received(2).FindNewTracks();
    }

    [Fact]
    public async Task ANewBeta_ShowsUpOnAPageThatStaysOpen()
    {
        var time = new ManualTimeProvider();
        using var fixture = new Fixture(time);
        await fixture.Model.RefreshAsync();
        fixture.Launcher.GetCurrentStatus().Returns(WheelWizardStatus.OutOfDate);

        time.Seconds = 601;
        await fixture.Model.CheckForNewsAsync();

        Assert.Equal(WheelWizardStatus.OutOfDate, fixture.Model.Status);
    }

    [Theory]
    [InlineData(WheelWizardStatus.NoServerButInstalled)] // no internet for a moment, or GitHub's limit
    [InlineData(WheelWizardStatus.ConfigNotFinished)] // the drive with the game isn't back yet after the computer slept
    [InlineData(WheelWizardStatus.NoDolphinExtension)]
    [InlineData(null)] // it threw
    public async Task ALookWithoutAnAnswer_LeavesThePageAsItIs_AndIsRepeatedSooner(WheelWizardStatus? answer)
    {
        var time = new ManualTimeProvider();
        using var fixture = new Fixture(time);
        await fixture.Model.RefreshAsync();
        var text = fixture.Model.VersionText;
        fixture.Launcher.GetCurrentStatus().Returns(_ => answer is { } status ? Task.FromResult(status) : throw new IOException("gone"));
        var changes = 0;
        fixture.Model.PropertyChanged += (_, _) => changes++;
        var looks = 1;

        // ten minutes after the page was opened, then after 1, 2, 5, 10 and 10 more
        foreach (var minutes in new[] { 10, 1, 2, 5, 10, 10 })
        {
            time.Seconds += 60 * minutes - 1;
            await fixture.Model.CheckForNewsAsync();
            await fixture.Launcher.Received(looks).GetCurrentStatus();
            time.Seconds++;
            await fixture.Model.CheckForNewsAsync();
            await fixture.Launcher.Received(++looks).GetCurrentStatus();
        }

        Assert.Equal(0, changes);
        Assert.Equal(WheelWizardStatus.Ready, fixture.Model.Status);
        Assert.Equal(text, fixture.Model.VersionText);
        Assert.True(fixture.Model.CanExecuteMain);

        // the answer is back, and with it a new beta
        answer = WheelWizardStatus.OutOfDate;
        time.Seconds += 600;
        await fixture.Model.CheckForNewsAsync();
        Assert.Equal(WheelWizardStatus.OutOfDate, fixture.Model.Status);
    }

    [Fact]
    public async Task APageThatWasOpenedOffline_LooksAgainAfterAMinute()
    {
        var time = new ManualTimeProvider();
        using var fixture = new Fixture(time);
        fixture.Launcher.GetCurrentStatus().Returns(WheelWizardStatus.NoServerButInstalled);
        await fixture.Model.RefreshAsync();
        Assert.Equal(WheelWizardStatus.NoServerButInstalled, fixture.Model.Status);
        fixture.Launcher.GetCurrentStatus().Returns(WheelWizardStatus.Ready);

        time.Seconds = 59;
        await fixture.Model.CheckForNewsAsync();
        Assert.Equal(WheelWizardStatus.NoServerButInstalled, fixture.Model.Status);
        time.Seconds = 60;
        await fixture.Model.CheckForNewsAsync();
        Assert.Equal(WheelWizardStatus.Ready, fixture.Model.Status);
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        public long Seconds { get; set; }
        public override long TimestampFrequency => 1;

        public override long GetTimestamp() => Seconds;
    }

    private sealed class Fixture : IDisposable
    {
        public ILauncher Launcher { get; } = Substitute.For<ILauncher>();
        public ISettingsManager Settings { get; } = Substitute.For<ISettingsManager>();
        public IDolphinLaunchService Dolphin { get; } = Substitute.For<IDolphinLaunchService>();
        public IHomePresentation Presentation { get; } = Substitute.For<IHomePresentation>();
        public ITrackUpdateService TrackUpdates { get; } = Substitute.For<ITrackUpdateService>();
        public IFileSystem Files { get; } = Substitute.For<IFileSystem>();
        public HomeViewModel Model { get; }

        public Fixture(TimeProvider? time = null)
        {
            var provider = Substitute.For<ILauncherProvider>();
            provider.GetActiveLauncher().Returns(Launcher);
            Launcher.GameTitle.Returns("Luminous Redux");
            var paths = Substitute.For<ICustomDistributionPaths>();
            paths.ActivePack.Returns(Packs.Luminous);
            paths.GetXmlFilePath(Packs.Luminous).Returns("pack.xml");
            paths.ReadVersion(Packs.Luminous).Returns(new PackVersion(167, "Beta 167"));
            Files.File.Exists("pack.xml").Returns(true);
            var distributions = Substitute.For<ICustomDistributionSingletonService>();
            distributions
                .Get(Packs.Luminous)
                .Returns(
                    new PackDistribution(
                        Packs.Luminous,
                        Files,
                        Substitute.For<ILogger<PackDistribution>>(),
                        Settings,
                        Substitute.For<IDownloadService>(),
                        paths,
                        Substitute.For<IPackReleaseService>(),
                        TrackUpdates
                    )
                );
            Launcher.GetCurrentStatus().Returns(WheelWizardStatus.Ready);
            Settings.PathsSetupCorrectly().Returns(true);
            Model = new HomeViewModel(provider, paths, distributions, Dolphin, Settings, Presentation, time ?? new ElapsedTimeProvider());
        }

        public void Dispose() => Model.Dispose();
    }

    // An operation has already exceeded the click cooldown when its completion timestamp is read.
    private sealed class ElapsedTimeProvider : TimeProvider
    {
        private long _timestamp;
        public override long TimestampFrequency => 1000;

        public override long GetTimestamp() => Interlocked.Add(ref _timestamp, 3000);
    }
}
