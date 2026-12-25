using System.Diagnostics;
using System.IO.Abstractions;
using Microsoft.Extensions.Logging.Abstractions;
using Testably.Abstractions.Testing;
using WheelWizard.ApplicationData;
using WheelWizard.ApplicationData.Placement;
using WheelWizard.ApplicationLifecycle.Logging;
using WheelWizard.Settings;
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
        fixture.Entry.Received(1).Write(program, "the program".Length + "settings".Length);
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

        Assert.True(fixture.Placement.Check(LauncherPlacementMode.Installed, folder).IsFailure);
        Assert.True((await fixture.Placement.PlaceAsync(LauncherPlacementMode.Installed, folder, true)).IsFailure);

        Assert.True(fixture.Files.File.Exists(AppData + @"\config.json"));
        Assert.False(fixture.Files.File.Exists(folder + @"\LuminousClassicLauncher.exe"));
        fixture.Shortcuts.DidNotReceiveWithAnyArgs().Create(null!, false);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InstallingAgain_KeepsThePacksAndSettingsThatAreThere(bool somethingElse)
    {
        var fixture = new Fixture();
        if (somethingElse)
            fixture.Files.File.WriteAllText(AppData + @"\mine.txt", "");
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
        // Nothing stays of the first start, but nobody else's file goes with it.
        Assert.Equal(somethingElse, fixture.Files.Directory.Exists(AppData));
        Assert.Equal(somethingElse, fixture.Files.File.Exists(AppData + @"\mine.txt"));
        Assert.False(fixture.Files.File.Exists(AppData + @"\config.json"));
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
        // Another drive, so the data has to be copied.
        const string folder = @"D:\New";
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

        var placed = await fixture.Placement.PlaceAsync(mode, folder, true);

        Assert.Equal("The drive is gone.", placed.Error.Message);
        Assert.False(fixture.Files.Directory.Exists(folder));
        Assert.True(fixture.Files.File.Exists(AppData + @"\config.json"));
        Assert.Null(fixture.Saved);
        fixture.PausedLogs.Received(1).Dispose();
    }

    [Fact]
    public async Task InstalledLauncher_BecomesPortableWhereItIs()
    {
        var fixture = Fixture.InstalledIn(Installed).InUse();
        Assert.True(fixture.Placement.CanMakePortable);
        Assert.Equal(Installed, fixture.Placement.SuggestFolder(LauncherPlacementMode.Portable));
        Assert.False(fixture.Placement.MovesDataTo(Installed));
        Assert.False(fixture.Placement.CopiesProgramTo(Installed));

        var placed = await fixture.Placement.PlaceAsync(LauncherPlacementMode.Portable, Installed, false);

        Assert.True(placed.IsSuccess, placed.IsFailure ? placed.Error.Message : null);
        Assert.Equal(new PlacedLauncher(Installed + @"\LuminousClassicLauncher.exe", null), placed.Value);
        Assert.True(fixture.Files.File.Exists(Installed + @"\portable-lcl.txt"));
        Assert.Equal("settings", fixture.Files.File.ReadAllText(Installed + @"\Data\config.json"));
        Assert.Null(fixture.Saved);
        fixture.Shortcuts.Received(1).Remove();
        fixture.Entry.Received(1).Remove();
    }

    [Fact]
    public async Task PortableLauncher_IsInstalled_AndTheNewProgramDeletesThePortableOne()
    {
        const string stick = @"D:\Launcher";
        var fixture = Fixture.PortableIn(stick).InUse();
        Assert.True(fixture.Placement is { CanInstall: true, CanMakePortable: false, CanChoose: false });
        Assert.Equal(Installed, fixture.Placement.SuggestFolder(LauncherPlacementMode.Installed));
        Assert.True(fixture.Placement.MovesDataTo(Installed));

        var placed = await fixture.Placement.PlaceAsync(LauncherPlacementMode.Installed, Installed, desktopShortcut: true);

        var program = Installed + @"\LuminousClassicLauncher.exe";
        Assert.True(placed.IsSuccess, placed.IsFailure ? placed.Error.Message : null);
        Assert.Equal(new PlacedLauncher(program, null) { ReplacedProgramPath = stick + @"\LuminousClassicLauncher (1).exe" }, placed.Value);
        Assert.Equal("the program", fixture.Files.File.ReadAllText(program));
        Assert.Contains("PortableFolder", fixture.Files.File.ReadAllText(Installed + @"\Data\config.json"));
        Assert.Equal(Installed + @"\Data", fixture.Saved);
        Assert.Equal(
            ["LuminousClassicLauncher (1).exe"],
            fixture.Files.Directory.GetFileSystemEntries(stick).Select(fixture.Files.Path.GetFileName)
        );
        fixture.Shortcuts.Received(1).Create(program, true);
        fixture.Entry.ReceivedWithAnyArgs(1).Write(null!, 0);
        fixture.Paths.Received(1).Follow(stick + @"\Data", Installed + @"\Data");

        // The new program's first start
        fixture.Files.Directory.SetCurrentDirectory(Installed);
        var installed = new Fixture(files: fixture.Files, savedLocation: Installed + @"\Data");
        installed.Application.ExecutablePath.Returns(program);
        System.Environment.SetEnvironmentVariable("LCL_REPLACED_PROGRAM", placed.Value.ReplacedProgramPath);
        installed.Placement.RemoveReplacedProgram();
        Assert.False(fixture.Files.Directory.Exists(stick));
        Assert.True(installed.Placement is { IsPlaced: true, CanInstall: false, CanMakePortable: true, CanChoose: false });
    }

    [Theory]
    [InlineData("Data")]
    [InlineData("LuminousClassicLauncher")] // as portable copies had it before there was a choice
    public async Task PortableLauncher_IsInstalledWhereItIs(string dataFolder)
    {
        const string folder = @"C:\Games\Launcher";
        var fixture = Fixture.PortableIn(folder, dataFolder).InUse();
        Assert.Equal(folder, fixture.Placement.FolderFor(folder));

        var placed = await fixture.Placement.PlaceAsync(LauncherPlacementMode.Installed, folder, false);

        Assert.True(placed.IsSuccess, placed.IsFailure ? placed.Error.Message : null);
        Assert.Null(placed.Value.ReplacedProgramPath);
        Assert.Equal(folder + @"\LuminousClassicLauncher (1).exe", placed.Value.ProgramPath);
        Assert.False(fixture.Files.File.Exists(folder + @"\portable-lcl.txt"));
        Assert.Contains("PortableFolder", fixture.Files.File.ReadAllText(folder + @"\Data\config.json"));
        Assert.Equal(folder + @"\Data", fixture.Saved);
        var installed = new Fixture(files: fixture.Files, savedLocation: fixture.Saved);
        installed.Application.ExecutablePath.Returns(placed.Value.ProgramPath);
        Assert.True(installed.Placement is { IsPlaced: true, CanInstall: false });
    }

    [Theory]
    [InlineData(null, AppData)]
    [InlineData(@"C:\Games\Other\Data", @"C:\Games\Other\Data")]
    public async Task PortableLauncher_LeavesTheOneOfThisPcAlone(string? saved, string data)
    {
        var fixture = Fixture.PortableIn(@"D:\Launcher", savedLocation: saved).InUse();
        fixture.Files.Directory.CreateDirectory(data);
        fixture.Files.File.WriteAllText(data + @"\config.json", """{ "OnboardingCompleted": true }""");

        var check = fixture.Placement.Check(LauncherPlacementMode.Installed, Installed);
        Assert.Contains(FolderDisplay.Breakable(data), check.Error.Message);
        Assert.True((await fixture.Placement.PlaceAsync(LauncherPlacementMode.Installed, Installed, true)).IsFailure);
        Assert.Equal(saved, fixture.Saved);
        Assert.False(fixture.Files.Directory.Exists(Installed));

        // It was only opened there once, or the folder is gone.
        fixture.Files.File.WriteAllText(data + @"\config.json", """{ "OnboardingCompleted": false }""");
        Assert.True(fixture.Placement.Check(LauncherPlacementMode.Installed, Installed).IsSuccess);
        fixture.Files.Directory.Delete(data, recursive: true);
        Assert.True(fixture.Placement.Check(LauncherPlacementMode.Installed, Installed).IsSuccess);
    }

    [Fact]
    public async Task PortableLauncher_ThatCannotBeInstalled_StaysAsItWas()
    {
        const string stick = @"D:\Launcher";
        var transfer = Substitute.For<IDirectoryTransferService>();
        var fixture = Fixture.PortableIn(stick, transfer: transfer, savedLocation: @"C:\Gone").InUse();
        transfer
            .MoveContents(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<IProgress<double>?>())
            .Returns(call =>
            {
                Assert.Equal(Installed + @"\Data", fixture.Saved);
                fixture.Files.Directory.CreateDirectory(call.ArgAt<string>(1));
                return new(DirectoryMoveOutcome.CopyFailed, stick, call.ArgAt<string>(1), true, false, true, false, "The disk is full.");
            });

        var placed = await fixture.Placement.PlaceAsync(LauncherPlacementMode.Installed, Installed, true);

        Assert.Equal("The disk is full.", placed.Error.Message);
        Assert.Equal(@"C:\Gone", fixture.Saved);
        Assert.False(fixture.Files.Directory.Exists(Installed));
        Assert.True(fixture.Files.File.Exists(stick + @"\portable-lcl.txt"));
        Assert.True(fixture.Files.File.Exists(stick + @"\Data\config.json"));
        fixture.Shortcuts.DidNotReceiveWithAnyArgs().Create(null!, false);
        fixture.Entry.DidNotReceiveWithAnyArgs().Write(null!, 0);
        fixture.PausedLogs.Received(1).Dispose();
    }

    [Fact]
    public async Task DownloadedProgram_ThatTakesTheInstalledOnesData_ReplacesIt()
    {
        var fixture = Fixture.InstalledIn(Installed).InUse();
        fixture.Application.ExecutablePath.Returns(Downloaded);
        fixture.Entry.ProgramPath.Returns(Installed + @"\LuminousClassicLauncher.exe");

        var placed = await fixture.Placement.PlaceAsync(LauncherPlacementMode.Portable, @"D:\Launcher", false);

        Assert.Equal(Installed + @"\LuminousClassicLauncher.exe", placed.Value.ReplacedProgramPath);
        fixture.Entry.Received(1).Remove();
    }

    [Fact]
    public async Task InstalledLauncher_MovesToAnotherDrive_AndTheNewProgramDeletesTheInstalledOne()
    {
        var fixture = Fixture.InstalledIn(Installed).InUse();
        const string stick = @"D:\Launcher";
        Assert.True(fixture.Placement.MovesDataTo(stick));

        var placed = await fixture.Placement.PlaceAsync(LauncherPlacementMode.Portable, stick, false);

        Assert.True(placed.IsSuccess, placed.IsFailure ? placed.Error.Message : null);
        Assert.Equal(stick + @"\LuminousClassicLauncher.exe", placed.Value.ProgramPath);
        Assert.Equal(Installed + @"\LuminousClassicLauncher.exe", placed.Value.ReplacedProgramPath);
        Assert.Null(placed.Value.LeftBehind);
        Assert.Equal("settings", fixture.Files.File.ReadAllText(stick + @"\Data\config.json"));
        Assert.Equal(["portable-lcl.txt"], fixture.Files.Directory.GetFiles(stick, "portable*").Select(fixture.Files.Path.GetFileName));
        Assert.False(fixture.Files.Directory.Exists(Installed + @"\Data"));
        Assert.Null(fixture.Saved);
        // What the old program still writes belongs to the new folder.
        Assert.Equal(stick + @"\Data", fixture.Location.DirectoryPath);

        // The new program's first start
        fixture.Placement.Restart(placed.Value);
        fixture
            .Processes.Received(1)
            .Start(Arg.Is<ProcessStartInfo>(start => start.Environment["LCL_REPLACED_PROGRAM"] == placed.Value.ReplacedProgramPath));
        fixture.Files.Directory.SetCurrentDirectory(stick);
        var portable = new Fixture(files: fixture.Files);
        portable.Application.ExecutablePath.Returns(placed.Value.ProgramPath);
        System.Environment.SetEnvironmentVariable("LCL_REPLACED_PROGRAM", placed.Value.ReplacedProgramPath);
        portable.Placement.RemoveReplacedProgram();
        Assert.False(fixture.Files.Directory.Exists(Installed));
        Assert.Null(System.Environment.GetEnvironmentVariable("LCL_REPLACED_PROGRAM"));
        Assert.True(portable.Placement is { CanMakePortable: false, CanChoose: false, IsPlaced: true });
    }

    [Fact]
    public async Task UsedLauncher_MovesFromAppDataAtOnce_AndTheDownloadedFileStays()
    {
        var transfer = Substitute.For<IDirectoryTransferService>();
        var fixture = new Fixture(transfer).InUse();
        fixture.Files.File.WriteAllText(@"C:\Users\Player\Downloads\holiday.jpg", "");
        var folder = fixture.Placement.SuggestFolder(LauncherPlacementMode.Portable);

        var placed = await fixture.Placement.PlaceAsync(LauncherPlacementMode.Portable, folder, false);

        Assert.Null(placed.Value.ReplacedProgramPath);
        Assert.True(fixture.Files.File.Exists(Downloaded));
        Assert.Equal("settings", fixture.Files.File.ReadAllText(folder + @"\Data\config.json"));
        Assert.False(fixture.Files.Directory.Exists(AppData));
        fixture.Shortcuts.Received(1).Remove();
        fixture.Paths.Received(1).Follow(AppData, folder + @"\Data");
        // Nothing had to be copied: it is the same drive.
        transfer.DidNotReceiveWithAnyArgs().MoveContents(null!, null!);
    }

    [Fact]
    public async Task UsedLauncher_DoesNotTakeOverAnotherLaunchersData_NorMovesWhileAGameRuns()
    {
        var fixture = new Fixture().InUse();
        const string other = @"C:\Games\Launcher";
        fixture.Files.Directory.CreateDirectory(other + @"\Data");
        fixture.Files.File.WriteAllText(other + @"\Data\config.json", "someone else's");
        Assert.True(fixture.Placement.Check(LauncherPlacementMode.Portable, other).IsFailure);
        Assert.Equal(other + @"\LuminousClassicLauncher", fixture.Placement.FolderFor(other));

        fixture.Processes.GetProcessIds("Dolphin").Returns([42]);
        Assert.True((await fixture.Placement.PlaceAsync(LauncherPlacementMode.Portable, @"C:\New", false)).IsFailure);
        Assert.False(fixture.Files.Directory.Exists(@"C:\New"));
        Assert.True(fixture.Files.File.Exists(AppData + @"\config.json"));
    }

    [Fact]
    public void ReplacedProgram_IsOnlyDeletedByOneElsewhere()
    {
        var fixture = Fixture.InstalledIn(Installed);
        System.Environment.SetEnvironmentVariable("LCL_REPLACED_PROGRAM", Installed + @"\LuminousClassicLauncher.exe");
        fixture.Placement.RemoveReplacedProgram();
        Assert.True(fixture.Files.File.Exists(Installed + @"\LuminousClassicLauncher.exe"));
        Assert.Null(System.Environment.GetEnvironmentVariable("LCL_REPLACED_PROGRAM"));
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

    [Fact]
    public void WindowsShortcuts_AreFoundAndRemoved()
    {
        var fixture = new Fixture();
        fixture.Environment.GetFolderPath(System.Environment.SpecialFolder.Programs).Returns(@"C:\Start menu");
        fixture.Environment.GetFolderPath(System.Environment.SpecialFolder.DesktopDirectory).Returns(@"C:\Desktop");
        fixture.Files.Directory.CreateDirectory(@"C:\Desktop");
        var shortcuts = new WindowsLauncherShortcuts(fixture.Files, fixture.Environment);
        Assert.False(shortcuts.Exist);
        Assert.True(shortcuts.Remove().IsSuccess);

        fixture.Files.File.WriteAllText(@"C:\Desktop\Luminous & Classic Launcher.lnk", "");
        fixture.Files.File.WriteAllText(@"C:\Desktop\Mario Kart.lnk", "");
        Assert.True(shortcuts.Exist);
        Assert.True(shortcuts.Remove().IsSuccess);
        Assert.False(shortcuts.Exist);
        Assert.True(fixture.Files.File.Exists(@"C:\Desktop\Mario Kart.lnk"));
    }

    [Fact]
    public void WindowsShortcuts_ShowANewIcon()
    {
        var fixture = new Fixture();
        fixture.Environment.GetFolderPath(System.Environment.SpecialFolder.Programs).Returns(@"C:\Start menu");
        fixture.Environment.GetFolderPath(System.Environment.SpecialFolder.DesktopDirectory).Returns(@"C:\Desktop");
        var earlier = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        string[] files = [@"C:\Start menu\Luminous & Classic Launcher.lnk", @"C:\Desktop\Mario Kart.lnk"];
        foreach (var file in files)
        {
            fixture.Files.Directory.CreateDirectory(fixture.Files.Path.GetDirectoryName(file)!);
            fixture.Files.File.WriteAllText(file, "");
            fixture.Files.File.SetLastWriteTimeUtc(file, earlier);
        }
        var shortcuts = new CountingWindowsShortcuts(fixture.Files, fixture.Environment);

        Assert.True(shortcuts.RefreshIcon().IsSuccess);

        Assert.Equal(1, shortcuts.Notices);
        Assert.True(fixture.Files.File.GetLastWriteTimeUtc(files[0]) > earlier);
        Assert.Equal(earlier, fixture.Files.File.GetLastWriteTimeUtc(files[1]));
    }

    [Fact]
    public void LinuxEntry_GetsANewIcon_WhenThereIsOne()
    {
        var files = new MockFileSystem(options => options.SimulatingOperatingSystem(SimulationMode.Linux));
        var environment = Substitute.For<IRuntimeEnvironment>();
        environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData).Returns("/home/player/.local/share");
        const string theme = "/home/player/.local/share/icons/hicolor";
        const string icon = theme + "/256x256/apps/luminous-classic-launcher.png";
        var shortcuts = new LinuxShortcutsWithIcon(files, environment) { Icon = "the wheel" };

        // Not installed: nothing of the launcher belongs into the menus.
        Assert.True(shortcuts.RefreshIcon().IsSuccess);
        Assert.False(files.Directory.Exists(theme));

        Assert.True(shortcuts.Create("/home/player/LuminousClassicLauncher", onDesktop: false).IsSuccess);
        Assert.Equal("the wheel", files.File.ReadAllText(icon));
        var earlier = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        files.Directory.SetLastWriteTimeUtc(theme, earlier);

        shortcuts.Icon = "both packs";
        Assert.True(shortcuts.RefreshIcon().IsSuccess);

        Assert.Equal("both packs", files.File.ReadAllText(icon));
        Assert.True(files.Directory.GetLastWriteTimeUtc(theme) > earlier);
    }

    [Fact]
    public void MacDock_LosesItsPicturesOfTheApps()
    {
        const string folder = "/var/folders/ab/cd/C/";
        var files = new MockFileSystem(options => options.SimulatingOperatingSystem(SimulationMode.MacOS));
        files.Directory.CreateDirectory(folder);
        files.File.WriteAllText(folder + "com.apple.dock.iconcache", "the wheel");
        files.File.WriteAllText(folder + "com.apple.dock.other", "not ours to delete");
        var shortcuts = new MacLauncherShortcuts(files, CacheFolder(0, folder + "\n"));

        Assert.True(shortcuts.RefreshIcon().IsSuccess);
        Assert.Equal([folder + "com.apple.dock.other"], files.Directory.GetFiles(folder));

        // The Dock has not made new ones yet.
        Assert.True(shortcuts.RefreshIcon().IsSuccess);
    }

    [Theory]
    [InlineData(1, "")]
    [InlineData(0, "\n")]
    [InlineData(0, "/var/folders/of/nobody/C/\n")]
    public void MacDock_WithoutAKnownFolder_IsAFailure(int exitCode, string answer)
    {
        var files = new MockFileSystem(options => options.SimulatingOperatingSystem(SimulationMode.MacOS));

        Assert.True(new MacLauncherShortcuts(files, CacheFolder(exitCode, answer)).RefreshIcon().IsFailure);
    }

    private static IUnixProcessService CacheFolder(int exitCode, string answer)
    {
        var tools = Substitute.For<IUnixProcessService>();
        tools
            .Run(
                "getconf",
                Arg.Is<IEnumerable<string>>(arguments => arguments.SequenceEqual(new[] { "DARWIN_USER_CACHE_DIR" })),
                out Arg.Any<string>(),
                out Arg.Any<string>()
            )
            .Returns(call =>
            {
                call[2] = answer;
                call[3] = "";
                return Ok(exitCode);
            });
        return tools;
    }

    // The real notice would have the desktop of whoever runs the tests draw its icons again.
    private sealed class CountingWindowsShortcuts(IFileSystem files, IRuntimeEnvironment environment)
        : WindowsLauncherShortcuts(files, environment)
    {
        public int Notices { get; private set; }

        protected override void ForgetIcons() => Notices++;
    }

    private sealed class LinuxShortcutsWithIcon(IFileSystem files, IRuntimeEnvironment environment)
        : LinuxLauncherShortcuts(files, environment)
    {
        public string Icon { get; set; } = "";

        protected override Stream OpenIcon() => new MemoryStream(System.Text.Encoding.UTF8.GetBytes(Icon));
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
        public MockFileSystem Files { get; }
        public IRuntimeEnvironment Environment { get; } = Substitute.For<IRuntimeEnvironment>();
        public IApplicationProcess Application { get; } = Substitute.For<IApplicationProcess>();
        public IProcessLauncher Processes { get; } = Substitute.For<IProcessLauncher>();
        public ILauncherShortcuts Shortcuts { get; } = Substitute.For<ILauncherShortcuts>();
        public IInstalledAppEntry Entry { get; } = Substitute.For<IInstalledAppEntry>();
        public IDisposable PausedLogs { get; } = Substitute.For<IDisposable>();
        public IPortablePaths Paths { get; } = Substitute.For<IPortablePaths>();
        public ISettingsManager Settings { get; } = Substitute.For<ISettingsManager>();
        public LauncherPlacement Placement { get; }

        /// <summary>The launcher was set up, so its data counts.</summary>
        public Fixture InUse()
        {
            Settings.Get(Settings.ONBOARDING_COMPLETED).Returns(true);
            return this;
        }

        /// <summary>The data folder the registry holds.</summary>
        public string? Saved { get; private set; }

        public IApplicationDataLocation Location { get; }

        /// <summary>A launcher that was installed before: the program, its data and the registry value.</summary>
        public static Fixture InstalledIn(string folder)
        {
            var fixture = new Fixture(savedLocation: folder + @"\Data");
            fixture.Files.Directory.Delete(AppData, recursive: true);
            fixture.Files.File.WriteAllText(folder + @"\LuminousClassicLauncher.exe", "the program");
            fixture.Files.File.WriteAllText(folder + @"\Data\config.json", "settings");
            fixture.Application.ExecutablePath.Returns(folder + @"\LuminousClassicLauncher.exe");
            return fixture;
        }

        /// <summary>A portable launcher, whose program still has the name that the browser gave it.</summary>
        public static Fixture PortableIn(
            string folder,
            string dataFolder = "Data",
            IDirectoryTransferService? transfer = null,
            string? savedLocation = null
        )
        {
            var files = new MockFileSystem(options => options.SimulatingOperatingSystem(SimulationMode.Windows));
            files.WithDrive("D:");
            files.Directory.CreateDirectory($@"{folder}\{dataFolder}\logs");
            files.File.WriteAllText(folder + @"\portable-lcl.txt", "");
            files.File.WriteAllText(folder + @"\LuminousClassicLauncher (1).exe", "the program");
            files.File.WriteAllText($@"{folder}\{dataFolder}\config.json", """{ "PortableFolder": "" }""");
            files.Directory.SetCurrentDirectory(folder);
            var fixture = new Fixture(transfer, savedLocation, files);
            fixture.Files.Directory.Delete(AppData, recursive: true);
            fixture.Application.ExecutablePath.Returns(folder + @"\LuminousClassicLauncher (1).exe");
            return fixture;
        }

        public Fixture(IDirectoryTransferService? transfer = null, string? savedLocation = null, MockFileSystem? files = null)
        {
            Files = files ?? new(options => options.SimulatingOperatingSystem(SimulationMode.Windows));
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
            Shortcuts.Remove().Returns(Ok());
            Entry.Write(Arg.Any<string>(), Arg.Any<long>()).Returns(Ok());
            Entry.Remove().Returns(Ok());
            Entry.ProgramPath.Returns((string?)null);
            var logFiles = Substitute.For<IApplicationLogFiles>();
            logFiles.Pause().Returns(PausedLogs);
            var store = Substitute.For<IApplicationDataLocationStore>();
            store.Load().Returns(_ => Saved);
            store.When(value => value.Save(Arg.Any<string?>())).Do(call => Saved = call.Arg<string?>());
            transfer ??= new DirectoryTransferService(Files);
            var directories = new ApplicationDataDirectories(Files, Environment);
            // A portable launcher has its own place for a changed data folder.
            var ownStore = directories.PortableFolderPath is null ? store : new FileApplicationDataLocationStore(Files, directories);
            Location = new ApplicationDataLocation(Files, directories, ownStore, transfer);
            Placement = new(
                Files,
                Environment,
                Application,
                Processes,
                Location,
                new InstalledDataLocation(Files, Environment, store),
                transfer,
                new ApplicationDataOperationGate(),
                Settings,
                logFiles,
                Shortcuts,
                Entry,
                Paths,
                NullLogger<LauncherPlacement>.Instance
            );
        }
    }
}
