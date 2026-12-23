using System.Security.AccessControl;
using System.Security.Principal;
using Testably.Abstractions;
using Testably.Abstractions.Testing;
using WheelWizard.Dolphin.Discovery;
using WheelWizard.Dolphin.Paths;
using WheelWizard.DolphinInstaller;
using WheelWizard.Settings;
using WheelWizard.Settings.Types;
using WheelWizard.Shared.Platform;

namespace WheelWizard.Test.Features.Dolphin;

public class DolphinFolderServiceTests
{
    private const string Folder = @"C:\Dolphin User";
    private const string Program = @"C:\Program Files\Dolphin-x64";
    private const string Documents = @"C:\Users\Player\Documents\Dolphin Emulator";
    private const string Own = @"C:\Launcher\Dolphin\User";

    [Fact]
    public void FolderDolphinCanSaveIn_IsLeftAsItWas()
    {
        var test = new Fixture();
        test.Files.Directory.CreateDirectory(Folder + @"\Wii\shared2\sys");
        test.Files.File.WriteAllText(Folder + @"\Wii\shared2\sys\SYSCONF", "settings");

        Assert.True(test.Service.CanSave(Folder));

        Assert.Equal([Folder + @"\Wii\shared2\sys\SYSCONF"], test.Files.Directory.GetFiles(Folder, "*", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData(Folder)]
    [InlineData(Folder + @"\Config")]
    [InlineData(Folder + @"\Wii\shared2\sys")]
    public void NoFilesAllowedInOneOfDolphinsPlaces_CantSave(string denied)
    {
        var test = new Fixture();
        test.Files.Directory.CreateDirectory(Folder + @"\Config");
        test.Files.Directory.CreateDirectory(Folder + @"\Wii\shared2\sys");
        test.Deny(denied);

        Assert.False(test.Service.CanSave(Folder));
    }

    [Fact]
    public void FolderThatIsNotThereYet_DependsOnWhereItWillBeMade()
    {
        var test = new Fixture();
        test.Files.Directory.CreateDirectory(@"C:\Launcher");
        test.Files.Directory.CreateDirectory(@"C:\Program Files");
        test.Deny(@"C:\Program Files");

        Assert.True(test.Service.CanSave(Own));
        Assert.False(test.Service.CanSave(Program));
    }

    [Fact]
    public void Linux_IsNeverJudged()
    {
        var test = new Fixture();
        test.Environment.IsLinux.Returns(true);
        test.Files.Directory.CreateDirectory(Folder);
        test.Deny(Folder);

        Assert.True(test.Service.CanSave(Folder));
    }

    [Fact]
    public void ProgramFolder_IsOneWithDolphinAndWithoutItsData()
    {
        var test = new Fixture();
        test.Files.Directory.CreateDirectory(Program);
        Assert.False(test.Service.IsProgramFolder(Program));

        test.Files.File.WriteAllText(Program + @"\Dolphin.exe", "");
        Assert.True(test.Service.IsProgramFolder(Program));

        // someone chose it before and has saves in it by now
        test.Files.Directory.CreateDirectory(Program + @"\Wii");
        Assert.False(test.Service.IsProgramFolder(Program));
    }

    [Fact]
    public void InsteadOfTheProgramFolder_ItsOwnDolphinIsAsked()
    {
        var test = new Fixture();
        test.Files.Directory.CreateDirectory(Program);
        test.Files.File.WriteAllText(Program + @"\Dolphin.exe", "");
        test.Files.Directory.CreateDirectory(Documents);
        test.Discovery.FindUserDirectory(Program + @"\Dolphin.exe", "").Returns(Documents);

        Assert.Equal(new DolphinFolder(Documents, IsNew: false), test.Service.FindInsteadOf(Program));
    }

    [Theory]
    [InlineData(false)] // the one that is found can't be saved in either
    [InlineData(true)] // it is the same one
    public void NothingBetterFound_OffersTheLaunchersOwn(bool same)
    {
        var test = new Fixture();
        test.Files.Directory.CreateDirectory(Documents);
        test.Deny(Documents);
        test.Discovery.FindUserDirectory(Fixture.Location, "").Returns(Documents);

        Assert.Equal(new DolphinFolder(Own, IsNew: true), test.Service.FindInsteadOf(same ? Documents + @"\" : Folder));
        test.Files.Directory.CreateDirectory(Own + @"\Wii");
        Assert.Equal(new DolphinFolder(Own, IsNew: false), test.Service.FindInsteadOf(null));
        Assert.Null(test.Service.FindInsteadOf(Own));
    }

    [Fact]
    public async Task NewFolder_GetsWhatTheOldOneHolds()
    {
        var test = new Fixture();
        test.SetFolder(Program);
        test.Files.Directory.CreateDirectory(Program + @"\Wii");
        test.Managed.ImportUserData(Program + @"\Wii", Program + @"\Config").Returns(Ok());

        Assert.True((await test.Service.UseAsync(new(Own, IsNew: true), insteadOf: Program)).IsSuccess);

        Assert.Equal(Own, test.UserFolder.Get());
        Assert.True(test.Files.Directory.Exists(Own));
        test.Managed.Received(1).ImportUserData(Program + @"\Wii", Program + @"\Config");
    }

    [Theory]
    [InlineData(false, true)] // it has data of its own
    [InlineData(true, false)] // nothing to copy
    public async Task NothingIsCopied_IntoAFolderInUseOrFromAnEmptyOne(bool isNew, bool hasData)
    {
        var test = new Fixture();
        test.SetFolder(Program);
        if (hasData)
            test.Files.Directory.CreateDirectory(Program + @"\Wii");

        Assert.True((await test.Service.UseAsync(new(Documents, isNew), insteadOf: Program)).IsSuccess);

        Assert.Equal(Documents, test.UserFolder.Get());
        test.Managed.DidNotReceive().ImportUserData(Arg.Any<string>(), Arg.Any<string>());
    }

    [Fact]
    public async Task FailedCopy_KeepsTheOldFolderAndLeavesNoHalfCopy()
    {
        var test = new Fixture();
        test.SetFolder(Folder);
        test.Files.Directory.CreateDirectory(Folder + @"\Wii");
        test.Managed.ImportUserData(Folder + @"\Wii", Folder + @"\Config")
            .Returns(_ =>
            {
                test.Files.Directory.CreateDirectory(Own + @"\Wii\shared2");
                return Fail("disk full");
            });

        var result = await test.Service.UseAsync(new(Own, IsNew: true), insteadOf: Folder);

        Assert.Equal("disk full", result.Error?.Message);
        Assert.Equal(Folder, test.UserFolder.Get());
        Assert.False(test.Files.Directory.Exists(Own + @"\Wii"));
    }

    [Theory]
    [InlineData(Documents, 1)]
    [InlineData(Own, 0)]
    public async Task ManagedDolphin_StaysManagedOnlyInItsOwnFolder(string folder, int deactivated)
    {
        var test = new Fixture();
        test.SetFolder(Folder);
        test.Managed.IsActive.Returns(true);

        Assert.True((await test.Service.UseAsync(new(folder, IsNew: false), insteadOf: Folder)).IsSuccess);

        test.Managed.Received(deactivated).Deactivate();
    }

    // The interceptions above only say what this program makes of a refusal; this one is refused by the system.
    [Fact]
    public void RealFolderWithoutWritePermission_CantSave()
    {
        var folder = Directory.CreateTempSubdirectory("launcher-test-");
        var environment = Substitute.For<IRuntimeEnvironment>();
        var service = new DolphinFolderService(
            Substitute.For<ISettingsManager>(),
            Substitute.For<IDolphinPaths>(),
            Substitute.For<IDolphinDiscoveryService>(),
            Substitute.For<IManagedDolphinService>(),
            new RealFileSystem(),
            environment
        );
        try
        {
            Assert.True(service.CanSave(folder.FullName));
            Assert.Empty(folder.GetFileSystemInfos());

            if (OperatingSystem.IsWindows())
            {
                var access = folder.GetAccessControl();
                access.AddAccessRule(
                    new(new SecurityIdentifier(WellKnownSidType.WorldSid, null), FileSystemRights.CreateFiles, AccessControlType.Deny)
                );
                folder.SetAccessControl(access);
            }
            else
            {
                folder.UnixFileMode = UnixFileMode.UserRead | UnixFileMode.UserExecute;
            }

            Assert.False(service.CanSave(folder.FullName));
        }
        finally
        {
            if (!OperatingSystem.IsWindows())
                folder.UnixFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
            folder.Delete(recursive: true);
        }
    }

    private sealed class Fixture
    {
        public const string Location = @"D:\Dolphin\Dolphin.exe";

        public MockFileSystem Files { get; } = new(options => options.SimulatingOperatingSystem(SimulationMode.Windows));
        public IRuntimeEnvironment Environment { get; } = Substitute.For<IRuntimeEnvironment>();
        public IDolphinDiscoveryService Discovery { get; } = Substitute.For<IDolphinDiscoveryService>();
        public IManagedDolphinService Managed { get; } = Substitute.For<IManagedDolphinService>();
        public WhWzSetting<string> UserFolder { get; } = new("UserFolderPath", "");
        public DolphinFolderService Service { get; }

        public Fixture()
        {
            var program = new WhWzSetting<string>("DolphinLocation", Location);
            var settings = Substitute.For<ISettingsManager>();
            settings.USER_FOLDER_PATH.Returns(UserFolder);
            settings.DOLPHIN_LOCATION.Returns(program);
            settings.Get(UserFolder).Returns(_ => (string)UserFolder.Get());
            settings.Get(program).Returns(Location);
            settings.Set(UserFolder, Arg.Any<string>()).Returns(call => UserFolder.Set(call.ArgAt<string>(1), skipSave: true));
            var paths = Substitute.For<IDolphinPaths>();
            paths.WiiFolderPath.Returns(_ => UserFolder.Get() + @"\Wii");
            Managed.UserFolderPath.Returns(Own);
            Service = new(settings, paths, Discovery, Managed, Files, Environment);
        }

        public void SetFolder(string folder)
        {
            Files.Directory.CreateDirectory(folder);
            UserFolder.Set(folder, skipSave: true);
        }

        /// <summary>Nobody may make a file in this folder.</summary>
        public void Deny(string folder) =>
            Files.Intercept.Creating(
                FileSystemTypes.File,
                change =>
                {
                    if (Files.Path.GetDirectoryName(change.Path) == folder)
                        throw new UnauthorizedAccessException("Access to the path is denied.");
                }
            );
    }
}
