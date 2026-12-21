using Testably.Abstractions.Testing;
using WheelWizard.ApplicationData;
using WheelWizard.CustomDistributions;
using WheelWizard.Dolphin.Paths;
using WheelWizard.Settings;
using WheelWizard.Settings.Types;
using WheelWizard.Shared.Platform;

namespace WheelWizard.Test.Features.Dolphin;

public class FeaturePathOwnershipTests
{
    [Fact]
    public void DolphinPaths_FollowTheirOwnSettings_WhenUserAndCustomFoldersChange()
    {
        var fs = NewFileSystem();
        var (settings, paths) = CreateDolphinPaths(fs, "/first-user");

        Assert.Equal("/first-user/Config", paths.ConfigFolderPath);
        Assert.Equal("/first-user/Load", paths.LoadFolderPath);
        Assert.Equal("/first-user/Wii", paths.WiiFolderPath);

        settings.USER_FOLDER_PATH.Set("/second-user", skipSave: true);
        fs.Directory.CreateDirectory("/custom-load");
        fs.Directory.CreateDirectory("/custom-nand");
        settings.LOAD_PATH.Set("/custom-load", skipSave: true);
        settings.NAND_ROOT_PATH.Set("/custom-nand", skipSave: true);

        Assert.Equal("/second-user/Config", paths.ConfigFolderPath);
        Assert.Equal("/custom-load", paths.LoadFolderPath);
        Assert.Equal("/custom-nand", paths.WiiFolderPath);

        fs.Directory.Delete("/custom-load");
        fs.Directory.Delete("/custom-nand");

        Assert.Equal("/second-user/Load", paths.LoadFolderPath);
        Assert.Equal("/second-user/Wii", paths.WiiFolderPath);
    }

    [Fact]
    public void SeparateDolphinOwners_DoNotReadEachOthersSettings()
    {
        var fs = NewFileSystem();
        var (firstSettings, first) = CreateDolphinPaths(fs, "/first");
        var (_, second) = CreateDolphinPaths(fs, "/second");

        firstSettings.USER_FOLDER_PATH.Set("/changed", skipSave: true);

        Assert.Equal("/changed/Config", first.ConfigFolderPath);
        Assert.Equal("/second/Config", second.ConfigFolderPath);
    }

    private static MockFileSystem NewFileSystem() => new(options => options.SimulatingOperatingSystem(SimulationMode.Linux));

    private static (ISettingsManager, DolphinPaths) CreateDolphinPaths(MockFileSystem fs, string userFolder)
    {
        var settings = Substitute.For<ISettingsManager>();
        settings.USER_FOLDER_PATH.Returns(new WhWzSetting<string>("UserFolderPath", userFolder));
        settings.DOLPHIN_LOCATION.Returns(new WhWzSetting<string>("DolphinLocation", "dolphin-emu"));
        settings.LOAD_PATH.Returns(
            new WhWzSetting<string>("LoadPath", "").SetValidation(value =>
                value is string directory && !string.IsNullOrWhiteSpace(directory) && fs.Directory.Exists(directory)
            )
        );
        settings.NAND_ROOT_PATH.Returns(
            new WhWzSetting<string>("NandRootPath", "").SetValidation(value =>
                value is string directory && !string.IsNullOrWhiteSpace(directory) && fs.Directory.Exists(directory)
            )
        );
        settings.Get<string>(Arg.Any<Setting<string>>()).Returns(call => (string)call.Arg<Setting<string>>().Get());
        return (settings, new DolphinPaths(settings, new DolphinPathResolver(fs, Substitute.For<IRuntimeEnvironment>()), fs));
    }
}
