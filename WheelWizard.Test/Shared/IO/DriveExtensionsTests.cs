using System.IO.Abstractions;
using NSubstitute;
using Testably.Abstractions.Testing;
using WheelWizard.Shared.IO;

namespace WheelWizard.Test.Shared.IO;

public class DriveExtensionsTests
{
    [Fact]
    public void ResolvesLinkedParentsInsideTheTarget()
    {
        var files = new MockFileSystem(options => options.SimulatingOperatingSystem(SimulationMode.Linux));
        files.Directory.CreateDirectory("/mnt/disk/store");
        files.Directory.CreateSymbolicLink("/alias", "/mnt/disk");
        files.Directory.CreateSymbolicLink("/link", "/alias/store");

        Assert.Equal("/mnt/disk/store/new", files.ResolveLinkedFolder("/link/new"));
    }

    [Fact]
    public void CyclicTargetsStopAtTheLinkLimit()
    {
        var files = new MockFileSystem(options => options.SimulatingOperatingSystem(SimulationMode.Linux));
        files.Directory.CreateSymbolicLink("/loop", "/loop/child");

        Assert.Throws<IOException>(() => files.ResolveLinkedFolder("/loop"));
        Assert.False(files.LacksSpace("/loop", long.MaxValue));
    }

    [Fact]
    public void ChecksAvailableSpaceInAnExistingFolder()
    {
        var files = new Testably.Abstractions.RealFileSystem();
        var directory = files.Path.GetTempPath();
        Assert.True(files.LacksSpace(directory, long.MaxValue));
        Assert.False(files.LacksSpace(directory, 1));
    }

    [Fact]
    public void SpaceCheckKnowsALinuxDriveWithASpaceInItsName()
    {
        var linux = new MockFileSystem(options => options.SimulatingOperatingSystem(SimulationMode.Linux));
        var (system, asListed, big) = (
            Drive("/", 10),
            Drive(@"/run/media/player/BIG\040DISK", 10),
            Drive("/run/media/player/BIG DISK", 5000)
        );
        var files = Substitute.For<IFileSystem>();
        files.Path.Returns(linux.Path);
        files.DirectoryInfo.Returns(linux.DirectoryInfo);
        files.DriveInfo.GetDrives().Returns([system, asListed]);
        files.DriveInfo.New("/run/media/player/BIG DISK").Returns(big);

        Assert.False(files.LacksSpace("/run/media/player/BIG DISK/Launcher", 4096));
        Assert.True(files.LacksSpace("/home/player", 4096));

        static IDriveInfo Drive(string place, long free)
        {
            var root = Substitute.For<IDirectoryInfo>();
            root.FullName.Returns(place);
            var drive = Substitute.For<IDriveInfo>();
            drive.Name.Returns(place);
            drive.RootDirectory.Returns(root);
            drive.AvailableFreeSpace.Returns(free);
            return drive;
        }
    }

    [Theory]
    [InlineData(@"C:\data\linked")]
    [InlineData(@"C:\data\linked\new\download.part")]
    public void SpaceCheckUsesLinkedDestination(string path)
    {
        var files = new MockFileSystem(options => options.SimulatingOperatingSystem(SimulationMode.Windows));
        files.WithDrive(@"C:\", drive => drive.SetTotalSize(1024));
        files.WithDrive(@"D:\", drive => drive.SetTotalSize(8192));
        files.Directory.CreateDirectory(@"C:\data");
        files.Directory.CreateDirectory(@"D:\storage");
        files.Directory.CreateSymbolicLink(@"C:\data\linked", @"D:\storage");

        Assert.True(files.LacksSpace(@"C:\data", 4096));
        Assert.False(files.LacksSpace(path, 4096));
        Assert.True(files.LacksSpace(path, 16384));
    }
}
