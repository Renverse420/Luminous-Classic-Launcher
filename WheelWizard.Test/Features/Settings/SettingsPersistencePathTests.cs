using Microsoft.Extensions.Logging.Abstractions;
using Testably.Abstractions.Testing;
using WheelWizard.Settings;
using WheelWizard.Settings.Types;

namespace WheelWizard.Test.Features.Settings;

public class SettingsPersistencePathTests
{
    [Fact]
    public void ApplicationSettings_SaveToRequestedDestination_WithoutChangingOriginal()
    {
        var fs = new MockFileSystem();
        var original = fs.Path.GetFullPath("/original/config.json");
        var relocated = fs.Path.GetFullPath("/relocated/config.json");
        fs.Directory.CreateDirectory(fs.Path.GetDirectoryName(original)!);
        const string originalJson = "{\"Volume\":12}";
        fs.File.WriteAllText(original, originalJson);
        var manager = new WhWzSettingManager(NullLogger<WhWzSettingManager>.Instance, fs);
        var setting = new WhWzSetting<int>("Volume", 5);
        manager.RegisterSetting(setting);

        manager.LoadSettings(original);
        Assert.Equal(12, setting.Get());
        setting.Set(20, skipSave: true);
        manager.SaveSettings(relocated, setting);

        Assert.Equal(originalJson, fs.File.ReadAllText(original));
        Assert.Contains("\"Volume\": 20", fs.File.ReadAllText(relocated));
    }

    [Fact]
    public void DolphinSettings_ReloadAndSave_UseNewUserDirectory()
    {
        var fs = new MockFileSystem();
        var first = fs.Path.GetFullPath("/first/Config");
        var second = fs.Path.GetFullPath("/second/Config");
        fs.Directory.CreateDirectory(first);
        fs.Directory.CreateDirectory(second);
        var firstFile = fs.Path.Combine(first, "Dolphin.ini");
        var secondFile = fs.Path.Combine(second, "Dolphin.ini");
        const string originalIni = "[General]\nNANDRootPath = /first-nand\n";
        fs.File.WriteAllText(firstFile, originalIni);
        fs.File.WriteAllText(secondFile, "[General]\nNANDRootPath = /second-nand\nOther = keep\n");
        var manager = new DolphinSettingManager(fs);
        var setting = new DolphinSetting<string>(("Dolphin.ini", "General", "NANDRootPath"), "");
        manager.RegisterSetting(setting);

        manager.LoadSettings(first);
        manager.ReloadSettings(second);
        Assert.Equal("/second-nand", setting.Get());
        setting.Set("/updated", skipSave: true);
        manager.SaveSettings(second, setting);

        Assert.Equal(originalIni, fs.File.ReadAllText(firstFile));
        Assert.Contains("NANDRootPath = /updated", fs.File.ReadAllText(secondFile));
        Assert.Contains("Other = keep", fs.File.ReadAllText(secondFile));
    }
}
