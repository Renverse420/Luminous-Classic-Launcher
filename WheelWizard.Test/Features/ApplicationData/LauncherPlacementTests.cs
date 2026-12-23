using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Testably.Abstractions.Testing;
using WheelWizard.ApplicationData;
using WheelWizard.ApplicationData.Placement;
using WheelWizard.ApplicationLifecycle.Logging;
using WheelWizard.Shared.IO;
using WheelWizard.Shared.Platform;
using WheelWizard.Shared.Processes;
using WheelWizard.Test.Shared;

namespace WheelWizard.Test.Features.ApplicationData;

public class LauncherPlacementTests
{
    private const string Downloaded = @"C:\Users\Player\Downloads\LuminousClassicLauncher (1).exe";
    private const string AppData = @"C:\Users\Player\AppData\Roaming\LuminousClassicLauncher";
    private const string Installed = @"C:\Users\Player\AppData\Local\Programs\LuminousClassicLauncher";

    [Fact]
    public async Task Install_PutsProgramAndDataIntoTheFolder_AndMakesShortcuts()
    {
        var fixture = new Fixture();
        Assert.True(fixture.Placement.CanChoose);
        Assert.False(fixture.Placement.IsPlaced);
        Assert.Equal(Installed, fixture.Placement.SuggestFolder(LauncherPlacementMode.Installed));

        var placed = await fixture.Placement.PlaceAsync(LauncherPlacementMode.Installed, Installed, desktopShortcut: true);

        var program = Installed + @"\LuminousClassicLauncher.exe";
        Assert.True(placed.IsSuccess, placed.IsFailure ? placed.Error.Message : null);
        Assert.Equal(new PlacedLauncher(program, null), placed.Value);
        Assert.Equal("the program", fixture.Files.File.ReadAllText(program));
        Assert.Equal("settings", fixture.Files.File.ReadAllText(Installed + @"\Data\config.json"));
        Assert.Equal(Installed + @"\Data", fixture.Saved);
        Assert.False(fixture.Files.Directory.Exists(AppData));
        Assert.True(fixture.Files.File.Exists(Downloaded));
        Assert.False(fixture.Files.File.Exists(Installed + @"\portable-lcl.txt"));
        fixture.Shortcuts.Received(1).Create(program, true);
        // The log files stay closed: opening them again could make the old folder again.
        fixture.PausedLogs.DidNotReceive().Dispose();

        // The installed program knows that it is in its place, and asks nothing.
        fixture.Application.ExecutablePath.Returns(program);
        Assert.True(fixture.Placement.IsPlaced);
        Assert.False(fixture.Placement.CanChoose);
    }

    [Fact]
    public async Task Portable_KeepsEverythingInTheFolder_AndNothingElsewhere()
    {
        var fixture = new Fixture();
        fixture.Files.File.WriteAllText(@"C:\Users\Player\Downloads\holiday.jpg", "");
        var folder = fixture.Placement.SuggestFolder(LauncherPlacementMode.Portable);
        Assert.Equal(@"C:\Users\Player\Downloads\LuminousClassicLauncher", folder);

        var placed = await fixture.Placement.PlaceAsync(LauncherPlacementMode.Portable, folder, desktopShortcut: true);

        Assert.True(placed.IsSuccess);
        Assert.Equal(folder + @"\LuminousClassicLauncher.exe", placed.Value.ProgramPath);
        Assert.Equal("settings", fixture.Files.File.ReadAllText(folder + @"\Data\config.json"));
        Assert.False(fixture.Files.Directory.Exists(AppData));
        Assert.Null(fixture.Saved);
        fixture.Shortcuts.DidNotReceiveWithAnyArgs().Create(null!, false);

        fixture.Files.Directory.SetCurrentDirectory(folder);
        var directories = new ApplicationDataDirectories(fixture.Files, fixture.Environment);
        Assert.Equal(folder, directories.PortableFolderPath);
        Assert.Equal(folder + @"\Data", directories.DefaultDirectoryPath);
    }

    [Fact]
    public async Task Portable_InAFolderOfItsOwn_StaysThere()
    {
        // Someone already gave the downloaded file its own folder, on a USB stick for example.
        var fixture = new Fixture();
        const string folder = @"C:\Users\Player\Downloads";
        Assert.Equal(folder, fixture.Placement.SuggestFolder(LauncherPlacementMode.Portable));
        Assert.False(fixture.Placement.CopiesProgramTo(folder));

        var placed = await fixture.Placement.PlaceAsync(LauncherPlacementMode.Portable, folder, desktopShortcut: false);

        Assert.True(placed.IsSuccess);
        Assert.Equal(Downloaded, placed.Value.ProgramPath);
        Assert.False(fixture.Files.File.Exists(folder + @"\LuminousClassicLauncher.exe"));
    }

    [Fact]
    public void PickedFolder_GetsAFolderOfItsOwn_UnlessItIsEmptyOrTheLaunchers()
    {
        var fixture = new Fixture();
        fixture.Files.Directory.CreateDirectory(@"C:\Empty");
        fixture.Files.Directory.CreateDirectory(@"C:\Games\Other");
        fixture.Files.Directory.CreateDirectory(@"C:\Launcher\Data");
        fixture.Files.File.WriteAllText(@"C:\Launcher\Data\config.json", "");

        Assert.Equal(@"C:\LuminousClassicLauncher", fixture.Placement.FolderFor(@"C:\"));
        Assert.Equal(@"C:\Empty", fixture.Placement.FolderFor(@"C:\Empty\"));
        Assert.Equal(@"C:\Games\LuminousClassicLauncher", fixture.Placement.FolderFor(@"C:\Games"));
        Assert.Equal(@"C:\Launcher", fixture.Placement.FolderFor(@"C:\Launcher"));
    }

    [Theory]
    [InlineData(@"C:\Program Files\LuminousClassicLauncher")]
    [InlineData(@"C:\Windows")]
    [InlineData(@"C:\Users\Player\AppData\Roaming\LuminousClassicLauncher")]
    [InlineData(@"C:\Users\Player\AppData\Roaming\LuminousClassicLauncher\Inside")]
    [InlineData(@"C:\Games")]
    public async Task UnusableFolders_AreRefused_AndLeftAlone(string folder)
    {
        var fixture = new Fixture();
        fixture.Files.Directory.CreateDirectory(@"C:\Games\Other");

        Assert.True(fixture.Placement.Check(folder).IsFailure);
        Assert.True((await fixture.Placement.PlaceAsync(LauncherPlacementMode.Installed, folder, true)).IsFailure);

        Assert.True(fixture.Files.File.Exists(AppData + @"\config.json"));
        Assert.False(fixture.Files.File.Exists(folder + @"\LuminousClassicLauncher.exe"));
        fixture.Shortcuts.DidNotReceiveWithAnyArgs().Create(null!, false);
    }

    [Fact]
    public async Task InstallingAgain_KeepsThePacksAndSettingsThatAreThere()
    {
        var fixture = new Fixture();
        fixture.Files.Directory.CreateDirectory(Installed + @"\Data\Packs");
        fixture.Files.File.WriteAllText(Installed + @"\Data\config.json", "my old settings");
        fixture.Files.File.WriteAllText(Installed + @"\LuminousClassicLauncher.exe", "an old program");
        // It was portable then.
        fixture.Files.File.WriteAllText(Installed + @"\portable-lcl.txt", "");

        var placed = await fixture.Placement.PlaceAsync(LauncherPlacementMode.Installed, Installed, false);

        Assert.True(placed.IsSuccess);
        Assert.Equal("my old settings", fixture.Files.File.ReadAllText(Installed + @"\Data\config.json"));
        Assert.Equal("the program", fixture.Files.File.ReadAllText(Installed + @"\LuminousClassicLauncher.exe"));
        Assert.False(fixture.Files.File.Exists(Installed + @"\portable-lcl.txt"));
        Assert.Equal(Installed + @"\Data", fixture.Saved);
    }

    [Theory]
    [InlineData(LauncherPlacementMode.Installed, Installed)]
    [InlineData(LauncherPlacementMode.Installed, @"D:\Games\Launcher")]
    [InlineData(LauncherPlacementMode.Portable, @"D:\Games\Launcher")]
    public async Task InstallThatWasDeletedByHand_IsAskedAboutAgain(LauncherPlacementMode mode, string folder)
    {
        // The registry still names its data folder, and looking for it made that folder again.
        const string data = Installed + @"\Data";
        var fixture = new Fixture(savedLocation: data);
        fixture.Files.Directory.CreateDirectory(data + @"\logs");
        Assert.True(fixture.Placement.CanChoose);
        Assert.False(fixture.Placement.IsPlaced);
        Assert.Equal(Installed, fixture.Placement.SuggestFolder(LauncherPlacementMode.Installed));

        var placed = await fixture.Placement.PlaceAsync(mode, folder, false);

        Assert.True(placed.IsSuccess, placed.IsFailure ? placed.Error.Message : null);
        Assert.True(fixture.Files.Directory.Exists(folder + @"\Data\logs"));
        Assert.Equal(mode == LauncherPlacementMode.Portable ? null : folder + @"\Data", fixture.Saved);
        Assert.Equal(folder == Installed, fixture.Files.Directory.Exists(data));
    }

    [Theory]
    [InlineData(LauncherPlacementMode.Installed)]
    [InlineData(LauncherPlacementMode.Portable)]
    public async Task DataThatCannotBeMoved_LeavesEverythingAsItWas(LauncherPlacementMode mode)
    {
        var transfer = Substitute.For<IDirectoryTransferService>();
        var fixture = new Fixture(transfer);
        transfer
            .MoveContents(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<IProgress<double>?>())
            .Returns(call =>
            {
                fixture.Files.Directory.CreateDirectory(call.ArgAt<string>(1));
                fixture.Files.File.WriteAllText(call.ArgAt<string>(1) + @"\half", "");
                return new(DirectoryMoveOutcome.CopyFailed, AppData, call.ArgAt<string>(1), true, false, true, false, "The drive is gone.");
            });

        var placed = await fixture.Placement.PlaceAsync(mode, @"C:\New", true);

        Assert.Equal("The drive is gone.", placed.Error.Message);
        Assert.False(fixture.Files.Directory.Exists(@"C:\New"));
        Assert.True(fixture.Files.File.Exists(AppData + @"\config.json"));
        Assert.Null(fixture.Saved);
        fixture.PausedLogs.Received(1).Dispose();
    }

    [Fact]
    public async Task MissingShortcuts_DoNotUndoTheInstall()
    {
        var fixture = new Fixture();
        fixture.Shortcuts.Create(Arg.Any<string>(), Arg.Any<bool>()).Returns(Fail("No Start menu"));

        var placed = await fixture.Placement.PlaceAsync(LauncherPlacementMode.Installed, Installed, true);

        Assert.Equal("No Start menu", placed.Value.ShortcutError);
        Assert.True(fixture.Files.File.Exists(Installed + @"\LuminousClassicLauncher.exe"));
    }

    [Fact]
    public void Restart_StartsTheNewProgram_ThenEndsThisOne()
    {
        var fixture = new Fixture();
        var processes = fixture.Processes;

        Assert.True(fixture.Placement.Restart(new(Installed + @"\LuminousClassicLauncher.exe", null)).IsSuccess);

        Received.InOrder(() =>
        {
            processes.Start(
                Arg.Is<ProcessStartInfo>(start =>
                    start.FileName == Installed + @"\LuminousClassicLauncher.exe" && !start.Environment.ContainsKey("LCL_BASEDIR")
                )
            );
            fixture.Application.Exit(0);
        });

        processes.When(value => value.Start(Arg.Any<ProcessStartInfo>())).Do(_ => throw new IOException("blocked"));
        fixture.Application.ClearReceivedCalls();
        Assert.True(fixture.Placement.Restart(new(Installed + @"\LuminousClassicLauncher.exe", null)).IsFailure);
        fixture.Application.DidNotReceive().Exit(Arg.Any<int>());
    }

    [Fact]
    public void Question_IsOnlyForADownloadedProgram()
    {
        var fixture = new Fixture();
        fixture.Application.IsSingleFile.Returns(false);
        Assert.False(fixture.Placement.CanChoose);

        fixture = new Fixture();
        fixture.Application.IsStoreAppChild.Returns(true);
        Assert.False(fixture.Placement.CanChoose);

        fixture = new Fixture();
        fixture.Environment.IsWindows.Returns(false);
        fixture.Environment.IsMacOS.Returns(true);
        Assert.False(fixture.Placement.CanChoose);
    }

    [Fact]
    public void LinuxEntry_QuotesTheProgramsPath()
    {
        var entry = LinuxLauncherShortcuts.DescribeEntry("/home/player/My $ 100%/LuminousClassicLauncher");

        Assert.Contains("\nExec=\"/home/player/My \\\\$ 100%%/LuminousClassicLauncher\"\n", entry);
        Assert.StartsWith("[Desktop Entry]\n", entry);
        Assert.DoesNotContain('\r', entry);
    }

    [WindowsFact]
    public void WindowsShortcut_LeadsToTheProgram()
    {
        var folder = Directory.CreateTempSubdirectory("lcl-shortcut-ä&").FullName;
        try
        {
            var program = Path.Combine(folder, "LuminousClassicLauncher.exe");
            File.WriteAllText(program, "");
            var shortcut = Path.Combine(folder, "Luminous & Classic Launcher.lnk");

            WindowsShortcut.Create(shortcut, program);

            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            var read = shell.CreateShortcut(shortcut);
            Assert.Equal(program, (string)read.TargetPath, ignoreCase: true);
            Assert.Equal(folder, (string)read.WorkingDirectory, ignoreCase: true);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private sealed class Fixture
    {
        public MockFileSystem Files { get; } = new(options => options.SimulatingOperatingSystem(SimulationMode.Windows));
        public IRuntimeEnvironment Environment { get; } = Substitute.For<IRuntimeEnvironment>();
        public IApplicationProcess Application { get; } = Substitute.For<IApplicationProcess>();
        public IProcessLauncher Processes { get; } = Substitute.For<IProcessLauncher>();
        public ILauncherShortcuts Shortcuts { get; } = Substitute.For<ILauncherShortcuts>();
        public IDisposable PausedLogs { get; } = Substitute.For<IDisposable>();
        public LauncherPlacement Placement { get; }

        /// <summary>The data folder the registry holds.</summary>
        public string? Saved { get; private set; }

        public Fixture(IDirectoryTransferService? transfer = null, string? savedLocation = null)
        {
            Files.WithDrive("D:");
            Saved = savedLocation;
            Environment.IsWindows.Returns(true);
            Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData).Returns(@"C:\Users\Player\AppData\Roaming");
            Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData).Returns(@"C:\Users\Player\AppData\Local");
            Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFiles).Returns(@"C:\Program Files");
            Environment.GetFolderPath(System.Environment.SpecialFolder.Windows).Returns(@"C:\Windows");
            Files.Directory.CreateDirectory(@"C:\Users\Player\Downloads");
            Files.File.WriteAllText(Downloaded, "the program");
            Files.Directory.CreateDirectory(AppData + @"\logs");
            Files.File.WriteAllText(AppData + @"\config.json", "settings");
            Files.File.WriteAllText(AppData + @"\logs\log.txt", "");
            Application.ExecutablePath.Returns(Downloaded);
            Application.IsSingleFile.Returns(true);
            Shortcuts.Create(Arg.Any<string>(), Arg.Any<bool>()).Returns(Ok());
            var logFiles = Substitute.For<IApplicationLogFiles>();
            logFiles.Pause().Returns(PausedLogs);
            var store = Substitute.For<IApplicationDataLocationStore>();
            store.Load().Returns(savedLocation);
            store.When(value => value.Save(Arg.Any<string?>())).Do(call => Saved = call.Arg<string?>());
            transfer ??= new DirectoryTransferService(Files);
            var location = new ApplicationDataLocation(Files, new ApplicationDataDirectories(Files, Environment), store, transfer);
            Placement = new(
                Files,
                Environment,
                Application,
                Processes,
                location,
                transfer,
                new ApplicationDataOperationGate(),
                logFiles,
                Shortcuts,
                NullLogger<LauncherPlacement>.Instance
            );
        }
    }
}
