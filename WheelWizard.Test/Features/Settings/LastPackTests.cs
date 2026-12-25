using Microsoft.Extensions.Logging.Abstractions;
using Testably.Abstractions.Testing;
using WheelWizard.CustomDistributions;
using WheelWizard.Dolphin.Paths;
using WheelWizard.Settings;
using WheelWizard.Shared.Platform;
using WheelWizard.Shared.Processes;

namespace WheelWizard.Test.Features.Settings;

public class LastPackTests
{
    [Fact]
    public void IsTheOneTheSettingsSaved()
    {
        var files = new MockFileSystem();
        var location = SettingsTestUtils.CreateApplicationDataLocation();
        using var settings = new SettingsManager(
            new WhWzSettingManager(NullLogger<WhWzSettingManager>.Instance, files),
            Substitute.For<IDolphinSettingManager>(),
            files,
            SettingsTestUtils.CreateSettingsSignalBus(),
            new DolphinPathResolver(files, new RuntimeEnvironment()),
            location,
            new RuntimeEnvironment(),
            Substitute.For<IUnixCommandService>()
        );
        settings.LoadSettings();
        // Nobody has chosen one yet.
        Assert.Equal(PackId.Luminous, LastPack.Read(files, location.DirectoryPath));

        foreach (var pack in new[] { Packs.Classic, Packs.Luminous, Packs.Classic })
        {
            Assert.True(settings.Set(settings.ACTIVE_PACK, pack.Key));
            Assert.Equal(pack.Id, LastPack.Read(files, location.DirectoryPath));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{ \"ActivePack\": \"cla")]
    [InlineData("{ \"ActivePack\": 5 }")]
    [InlineData("{ \"ActivePack\": null }")]
    [InlineData("{ \"ActivePack\": \"another\" }")]
    [InlineData("{ \"DolphinLocation\": \"\" }")]
    public void IsLuminous_WhenTheSettingsDoNotSay(string settings)
    {
        var files = new MockFileSystem();
        files.Directory.CreateDirectory("/data");
        files.File.WriteAllText("/data/config.json", settings);

        Assert.Equal(PackId.Luminous, LastPack.Read(files, "/data"));
    }

    [Fact]
    public void DoesNotHoldUpTheStart()
    {
        Assert.Equal(PackId.Classic, LastPack.Take(Task.FromResult(PackId.Classic)));
        Assert.Equal(PackId.Luminous, LastPack.Take(new TaskCompletionSource<PackId>().Task));
        Assert.Equal(PackId.Luminous, LastPack.Take(Task.FromException<PackId>(new IOException("The folder is gone"))));
    }
}
