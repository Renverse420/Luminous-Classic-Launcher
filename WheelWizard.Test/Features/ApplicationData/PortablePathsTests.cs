using Microsoft.Extensions.Logging.Abstractions;
using Testably.Abstractions.Testing;
using WheelWizard.ApplicationData;
using WheelWizard.ApplicationData.Placement;
using WheelWizard.Settings;
using WheelWizard.Settings.Types;

namespace WheelWizard.Test.Features.ApplicationData;

public class PortablePathsTests
{
    private readonly MockFileSystem _files = new(options => options.SimulatingOperatingSystem(SimulationMode.Windows));
    private readonly ISettingsManager _settings = Substitute.For<ISettingsManager>();
    private readonly IApplicationDataLocation _location = Substitute.For<IApplicationDataLocation>();
    private readonly Setting<string> _folder = new WhWzSetting<string>("PortableFolder", "");
    private readonly Setting<string> _dolphin;
    private readonly Setting<string> _userFolder;
    private readonly Setting<string> _game;

    public PortablePathsTests()
    {
        _files.WithDrive("E:").WithDrive("F:");
        _dolphin = new WhWzSetting<string>("DolphinLocation", "").SetValidation(_files.File.Exists).SetRetainUnavailable();
        _userFolder = new WhWzSetting<string>("UserFolderPath", "").SetValidation(_files.Directory.Exists).SetRetainUnavailable();
        _game = new WhWzSetting<string>("GameLocation", "").SetValidation(_files.File.Exists).SetRetainUnavailable();
        _settings.PORTABLE_FOLDER.Returns(_folder);
        _settings.DOLPHIN_LOCATION.Returns(_dolphin);
        _settings.USER_FOLDER_PATH.Returns(_userFolder);
        _settings.GAME_LOCATION.Returns(_game);
        _settings.Get(Arg.Any<Setting<string>>()).Returns(call => call.Arg<Setting<string>>().Get());
        _settings
            .Set(Arg.Any<Setting<string>>(), Arg.Any<string>(), Arg.Any<bool>())
            .Returns(call => call.Arg<Setting<string>>().Set(call.Arg<string>()));
    }

    [Fact]
    public void AnotherDriveLetter_TakesTheGameBesideTheLauncherAlong()
    {
        _folder.Set(@"E:\Games\Launcher");
        _dolphin.KeepUnavailable(@"E:\Games\Launcher\Data\Dolphin\App\Dolphin.exe");
        _userFolder.KeepUnavailable(@"E:\Games\Launcher\Data\Dolphin\User");
        _game.KeepUnavailable(@"E:\Discs\Mario Kart Wii.rvz");
        AddFile(@"F:\Games\Launcher\Data\Dolphin\App\Dolphin.exe");
        AddFile(@"F:\Games\Launcher\Data\Dolphin\User\Config\Dolphin.ini");
        AddFile(@"F:\Discs\Mario Kart Wii.rvz");

        Follow(@"F:\Games\Launcher");

        Assert.Equal(@"F:\Games\Launcher\Data\Dolphin\App\Dolphin.exe", _dolphin.Get());
        Assert.Equal(@"F:\Games\Launcher\Data\Dolphin\User", _userFolder.Get());
        Assert.Equal(@"F:\Discs\Mario Kart Wii.rvz", _game.Get());
        Assert.Equal(@"F:\Games\Launcher", _folder.Get());
    }

    [Fact]
    public void AMovedFolder_TakesOnlyItsOwnFilesAlong()
    {
        _folder.Set(@"C:\Launcher");
        _dolphin.KeepUnavailable(@"C:\Launcher\Dolphin\Dolphin.exe");
        AddFile(@"C:\Discs\Mario Kart Wii.rvz");
        _game.Set(@"C:\Discs\Mario Kart Wii.rvz");
        AddFile(@"E:\Stick\My Launcher\Dolphin\Dolphin.exe");
        AddFile(@"E:\Discs\Mario Kart Wii.rvz");

        Follow(@"E:\Stick\My Launcher");

        Assert.Equal(@"E:\Stick\My Launcher\Dolphin\Dolphin.exe", _dolphin.Get());
        Assert.Equal(@"C:\Discs\Mario Kart Wii.rvz", _game.Get());
    }

    [Fact]
    public void AGameThatIsNotThere_StaysRemembered()
    {
        _folder.Set(@"E:\Launcher");
        _game.KeepUnavailable(@"D:\Discs\Mario Kart Wii.rvz");

        Follow(@"F:\Launcher");

        Assert.Equal(@"D:\Discs\Mario Kart Wii.rvz", _game.UnavailableValue);
        Assert.Equal(@"F:\Launcher", _folder.Get());
    }

    [Fact]
    public void DataThatWasJustMoved_IsFollowed()
    {
        // Someone's own Dolphin that still uses the folder the launcher had made for its own.
        AddFile(@"C:\Dolphin\Dolphin.exe");
        _dolphin.Set(@"C:\Dolphin\Dolphin.exe");
        AddFile(@"C:\AppData\LuminousClassicLauncher\Dolphin\User\Config\Dolphin.ini");
        _userFolder.Set(@"C:\AppData\LuminousClassicLauncher\Dolphin\User");
        _files.Directory.CreateDirectory(@"C:\Launcher");
        _files.Directory.Move(@"C:\AppData\LuminousClassicLauncher", @"C:\Launcher\Data");

        new PortablePaths(_settings, _location, _files, NullLogger<PortablePaths>.Instance).Follow(
            @"C:\AppData\LuminousClassicLauncher",
            @"C:\Launcher\Data"
        );

        Assert.Equal(@"C:\Dolphin\Dolphin.exe", _dolphin.Get());
        Assert.Equal(@"C:\Launcher\Data\Dolphin\User", _userFolder.Get());
    }

    [Fact]
    public void AnInstalledLauncher_ChangesNothing()
    {
        _folder.Set(@"E:\Launcher");

        Follow(null);

        Assert.Equal(@"E:\Launcher", _folder.Get());
    }

    private void Follow(string? folder)
    {
        _location.PortableFolderPath.Returns(folder);
        new PortablePaths(_settings, _location, _files, NullLogger<PortablePaths>.Instance).Follow();
    }

    private void AddFile(string path)
    {
        _files.Directory.CreateDirectory(_files.Path.GetDirectoryName(path)!);
        _files.File.WriteAllText(path, "");
    }
}
