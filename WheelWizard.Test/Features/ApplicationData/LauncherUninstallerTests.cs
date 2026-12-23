using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;
using Testably.Abstractions.Testing;
using WheelWizard.ApplicationData;
using WheelWizard.ApplicationData.Placement;
using WheelWizard.ApplicationLifecycle;
using WheelWizard.ApplicationLifecycle.Logging;
using WheelWizard.AutoUpdating;
using WheelWizard.Branding;
using WheelWizard.CustomDistributions;
using WheelWizard.Shared.Platform;
using WheelWizard.Shared.Processes;
using WheelWizard.Test.Shared;

namespace WheelWizard.Test.Features.ApplicationData;

public class LauncherUninstallerTests
{
    private const string Folder = @"C:\Programs\Player's launcher";
    private const string Program = Folder + @"\LuminousClassicLauncher.exe";
    private const string Data = Folder + @"\Data";

    [Fact]
    public async Task Uninstall_KeepsThePacksAndSaves_UnlessAskedOtherwise()
    {
        var fixture = new Fixture();

        var result = await fixture.Uninstaller.UninstallAsync(deleteData: false);

        Assert.True(result.IsSuccess);
        Assert.Null(result.Value.LeftBehind);
        Assert.True(fixture.Files.File.Exists(Data + @"\save.dat"));
        fixture.Shortcuts.Received(1).Remove();
        fixture.Entry.Received(1).Remove();
        fixture.Location.Received(1).TryUseExisting(Data, out Arg.Any<string>(), false);
        fixture.LogFiles.Received(1).Pause();

        fixture.Uninstaller.Finish(deleteData: false);
        Assert.DoesNotContain(Data.Replace("'", "''"), fixture.Script);
        Assert.Contains(@"[IO.File]::Delete('C:\Programs\Player''s launcher\LuminousClassicLauncher.exe')", fixture.Script);
        // Only when nothing else is in it
        Assert.EndsWith(@"[IO.Directory]::Delete('C:\Programs\Player''s launcher', $false) } catch { }", fixture.Script);
        Assert.Contains(@"[IO.Directory]::Delete('C:\Temp\.net\1', $true)", fixture.Script);
        fixture.Application.Received(1).Exit(0);
    }

    [Fact]
    public async Task Uninstall_DeletesTheData_AndNothingBesideIt()
    {
        var fixture = new Fixture();
        fixture.Files.File.WriteAllText(Folder + @"\my own.txt", "");
        fixture.Files.File.SetAttributes(Data + @"\save.dat", FileAttributes.ReadOnly);

        var result = await fixture.Uninstaller.UninstallAsync(deleteData: true);

        Assert.True(result.IsSuccess);
        Assert.Null(result.Value.LeftBehind);
        Assert.False(fixture.Files.Directory.Exists(Data));
        Assert.True(fixture.Files.File.Exists(Folder + @"\my own.txt"));
        fixture.Uninstaller.Finish(deleteData: true);
        Assert.Contains(@"[IO.Directory]::Delete('C:\Programs\Player''s launcher\Data', $true)", fixture.Script);
    }

    [Fact]
    public async Task Uninstall_IsRefused_WhenTheOpenLauncherIsAnotherOne_OrAGameRuns()
    {
        var fixture = new Fixture();
        fixture.Placement.IsGameRunning.Returns(true);
        Assert.True((await fixture.Uninstaller.UninstallAsync(deleteData: true)).IsFailure);
        Assert.True(fixture.Files.File.Exists(Data + @"\save.dat"));

        fixture = new Fixture();
        fixture.Location.PortableFolderPath.Returns(Folder);
        Assert.False(fixture.Uninstaller.CanUninstall);
        fixture = new Fixture();
        fixture.Application.ExecutablePath.Returns(@"D:\Other\LuminousClassicLauncher.exe");
        Assert.False(fixture.Uninstaller.CanUninstall);
        Assert.True((await fixture.Uninstaller.UninstallAsync(deleteData: true)).IsFailure);
        Assert.True(fixture.Files.File.Exists(Data + @"\save.dat"));
        fixture.Entry.DidNotReceive().Remove();
        fixture.Shortcuts.DidNotReceive().Remove();
    }

    [Theory]
    [InlineData(true, true, true)] // installed
    [InlineData(true, false, false)] // portable
    [InlineData(false, true, false)] // runs from the downloads
    public void Entry_IsKeptUpToDate_OnlyForAnInstalledLauncher(bool placed, bool canMakePortable, bool written)
    {
        var fixture = new Fixture();
        fixture.Entry.ProgramPath.Returns((string?)null);
        fixture.Placement.IsPlaced.Returns(placed);
        fixture.Placement.CanMakePortable.Returns(canMakePortable);

        fixture.Uninstaller.RefreshEntry();

        fixture.Entry.Received(written ? 1 : 0).Write(Program, "the program".Length + "my save".Length);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Windows_StartsTheProgramToUninstallIt(bool uninstall)
    {
        var options = StartupOptions.Parse(uninstall ? ["--launch", "classic", "--uninstall"] : ["--launch", "classic"]);
        Assert.Equal(new StartupOptions(Packs.Classic, uninstall), options);
    }

    [WindowsFact]
    public void WindowsEntry_IsWrittenUpdatedAndRemoved()
    {
        const string key = @"Software\LuminousClassicLauncherTest";
        var branding = Substitute.For<IBrandingSingletonService>();
        branding.Branding.Returns(new BrandingSingletonService().Branding);
        var entry = new WindowsInstalledAppEntry(branding, key);
        try
        {
            Assert.Null(entry.ProgramPath);
            Assert.True(entry.Write(Program, 3L * 1024 * 1024 * 1024).IsSuccess);
            Assert.Equal(Program, entry.ProgramPath);
            Assert.True(entry.Write(Program, 5000).IsSuccess);
#pragma warning disable CA1416
            using (var written = Registry.CurrentUser.OpenSubKey(key)!)
            {
                Assert.Equal("Luminous & Classic Launcher", written.GetValue("DisplayName"));
                Assert.Equal(branding.Branding.Version, written.GetValue("DisplayVersion"));
                Assert.Equal($"\"{Program}\" --uninstall", written.GetValue("UninstallString"));
                Assert.Equal(Folder, written.GetValue("InstallLocation"));
                Assert.Equal(4, written.GetValue("EstimatedSize"));
            }
            Assert.True(entry.Remove().IsSuccess);
            Assert.True(entry.Remove().IsSuccess);
            // The size that was still being counted
            Assert.True(entry.Write(Program, 6000).IsSuccess);
            Assert.Null(Registry.CurrentUser.OpenSubKey(key));
#pragma warning restore CA1416
        }
        finally
        {
            entry.Remove();
        }
    }

    private sealed class Fixture
    {
        public MockFileSystem Files { get; } = new(options => options.SimulatingOperatingSystem(SimulationMode.Windows));
        public IApplicationProcess Application { get; } = Substitute.For<IApplicationProcess>();
        public IApplicationDataLocation Location { get; } = Substitute.For<IApplicationDataLocation>();
        public IApplicationLogFiles LogFiles { get; } = Substitute.For<IApplicationLogFiles>();
        public ILauncherPlacement Placement { get; } = Substitute.For<ILauncherPlacement>();
        public ILauncherShortcuts Shortcuts { get; } = Substitute.For<ILauncherShortcuts>();
        public IInstalledAppEntry Entry { get; } = Substitute.For<IInstalledAppEntry>();
        public LauncherUninstaller Uninstaller { get; }

        /// <summary>What deletes the program once it has ended.</summary>
        public string Script { get; private set; } = string.Empty;

        public Fixture()
        {
            Files.Directory.CreateDirectory(Data);
            Files.File.WriteAllText(Program, "the program");
            Files.File.WriteAllText(Data + @"\save.dat", "my save");
            Application.ExecutablePath.Returns(Program);
            Location.DirectoryPath.Returns(Data);
            Location.PortableFolderPath.Returns((string?)null);
            Entry.ProgramPath.Returns(Program);
            Entry.Write(Arg.Any<string>(), Arg.Any<long>()).Returns(Ok());
            var environment = Substitute.For<IRuntimeEnvironment>();
            environment.IsWindows.Returns(true);
            var processes = Substitute.For<IProcessLauncher>();
            processes
                .When(value => value.Start(Arg.Any<ProcessStartInfo>()))
                .Do(call => Script = call.Arg<ProcessStartInfo>().ArgumentList[^1]);
            var extraction = Substitute.For<IBundleExtractionCleanupService>();
            extraction.CurrentExtractionDirectory.Returns(@"C:\Temp\.net\1");
            Uninstaller = new(
                Files,
                environment,
                Application,
                processes,
                Location,
                new ApplicationDataOperationGate(),
                LogFiles,
                Placement,
                Shortcuts,
                Entry,
                extraction,
                NullLogger<LauncherUninstaller>.Instance
            );
        }
    }
}
