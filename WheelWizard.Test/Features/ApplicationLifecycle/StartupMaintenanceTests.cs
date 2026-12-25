using Microsoft.Extensions.Logging.Abstractions;
using WheelWizard.ApplicationData.Placement;
using WheelWizard.ApplicationLifecycle;
using WheelWizard.DolphinInstaller;
using WheelWizard.Onboarding;
using WheelWizard.Settings;
using WheelWizard.Settings.Types;

namespace WheelWizard.Test.Features.ApplicationLifecycle;

public class StartupMaintenanceTests
{
    [Fact]
    public async Task NewIcon_IsShownOnce_AfterAnUpdate()
    {
        var fixture = new Fixture { ShownIcon = 0, WasSetUp = true };

        await fixture.StartAsync();
        await fixture.IconRefreshed.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(StartupMaintenance.IconNumber, fixture.ShownIcon);

        await fixture.StartAsync();
        fixture.Shortcuts.Received(1).RefreshIcon();
    }

    [Fact]
    public async Task FirstStart_OnlyNotesTheIcon()
    {
        var fixture = new Fixture { ShownIcon = 0, WasSetUp = false };

        await fixture.StartAsync();

        Assert.Equal(StartupMaintenance.IconNumber, fixture.ShownIcon);
        fixture.Shortcuts.DidNotReceive().RefreshIcon();
    }

    [Fact]
    public async Task IconThatCannotBeNoted_IsNotShownAtEveryStart()
    {
        var fixture = new Fixture
        {
            ShownIcon = 0,
            WasSetUp = true,
            CanSave = false,
        };

        await fixture.StartAsync();

        fixture.Shortcuts.DidNotReceive().RefreshIcon();
    }

    private sealed class Fixture
    {
        private readonly TaskCompletionSource _iconRefreshed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly SemaphoreSlim _entryRefreshed = new(0);

        public int ShownIcon { get; set; }
        public bool WasSetUp { get; init; }
        public bool CanSave { get; init; } = true;
        public Task IconRefreshed => _iconRefreshed.Task;
        public ILauncherShortcuts Shortcuts { get; } = Substitute.For<ILauncherShortcuts>();
        private ILauncherUninstaller Uninstaller { get; } = Substitute.For<ILauncherUninstaller>();

        public Fixture()
        {
            Shortcuts
                .RefreshIcon()
                .Returns(_ =>
                {
                    _iconRefreshed.TrySetResult();
                    return Ok();
                });
            Uninstaller.When(uninstaller => uninstaller.RefreshEntry()).Do(_ => _entryRefreshed.Release());
        }

        public async Task StartAsync()
        {
            var settings = Substitute.For<ISettingsManager>();
            var shownIcon = new WhWzSetting<int>("ShownIcon", 0, _ => { });
            settings.SHOWN_ICON.Returns(shownIcon);
            settings.Get(shownIcon).Returns(_ => ShownIcon);
            settings
                .Set(shownIcon, Arg.Any<int>())
                .Returns(call =>
                {
                    if (CanSave)
                        ShownIcon = call.ArgAt<int>(1);
                    return CanSave;
                });
            settings.Get(settings.ONBOARDING_COMPLETED).Returns(WasSetUp);
            var maintenance = new StartupMaintenance(
                Substitute.For<ILauncherPlacement>(),
                Uninstaller,
                Shortcuts,
                Substitute.For<IPortablePaths>(),
                Substitute.For<IManagedDolphinService>(),
                Substitute.For<IOnboardingService>(),
                settings,
                NullLogger<StartupMaintenance>.Instance
            );
            await maintenance.RunAsync(_ => { });
            // The last of the work that it leaves to the background.
            Assert.True(await _entryRefreshed.WaitAsync(TimeSpan.FromSeconds(30)));
        }
    }
}
