using System.Text.Json;
using Testably.Abstractions.Testing;
using WheelWizard.CustomDistributions;
using WheelWizard.Dolphin.Paths;
using WheelWizard.Launching;
using WheelWizard.Native;
using WheelWizard.Settings;
using WheelWizard.Settings.Types;
using WheelWizard.Shared.Platform;
using WheelWizard.WiiManagement.Controllers;

namespace WheelWizard.Test.Features.Launching;

public class LaunchPathTests
{
    private const string LuminousXml = """
        <wiidisc version="1">
          <id game="RMC"/>
          <options>
            <section name="Luminous Redux v2 BETA">
              <option name="Luminous Redux">
                <choice name="On"><patch id="LumReduxBETA" /><patch id="savetosdrwfcpulsarBETA" /></choice>
                <choice name="On+OptSave"><patch id="LumReduxBETA" /><patch id="savetosdoptpulsarBETA" /></choice>
              </option>
            </section>
          </options>
          <patch id="savetosdrwfcpulsarBETA"><savegame clone="true" external="/riivolution/save/RetroWFC_NoVR/{$__gameid}{$__region}"/></patch>
          <patch id="savetosdoptpulsarBETA"><savegame clone="true" external="/riivolution/save/optpack/{$__gameid}{$__region}"/></patch>
          <patch id="LumReduxBETA"><folder external="/LumReduxBETA/Tracks" disc="/Race/Course" create="true"/></patch>
        </wiidisc>
        """;

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Descriptor_NamesTheRootXmlSectionAndSaveChoice(int saveChoice)
    {
        var fs = new MockFileSystem(options => options.SimulatingOperatingSystem(SimulationMode.Linux));
        fs.Directory.CreateDirectory("/output");
        var settings = CreateSettings();
        var paths = Substitute.For<ICustomDistributionPaths>();
        paths.GetLaunchJsonFilePath(Packs.Luminous).Returns("/output/Luminous.json");
        paths.GetRootFolderPath(Packs.Luminous).Returns("/packs/Luminous");
        paths.GetXmlFilePath(Packs.Luminous).Returns("/packs/Luminous/Riivolution/LuminousReduxBETA.xml");
        paths.ReadXml(Packs.Luminous).Returns(PackXml.Parse(LuminousXml));
        paths.GetSaveChoice(Packs.Luminous).Returns(saveChoice);
        var descriptor = new PackLaunchDescriptor(fs, settings, paths);

        var written = descriptor.GenerateLaunchJson(Packs.Luminous);

        Assert.Equal("/output/Luminous.json", written);
        using var json = JsonDocument.Parse(fs.File.ReadAllText(written));
        var root = json.RootElement;
        Assert.Equal("/game.iso", root.GetProperty("base-file").GetString());
        Assert.Equal("Luminous Redux", root.GetProperty("display-name").GetString());
        Assert.Equal("dolphin-game-mod-descriptor", root.GetProperty("type").GetString());
        var patch = root.GetProperty("riivolution").GetProperty("patches")[0];
        Assert.Equal("/packs/Luminous", patch.GetProperty("root").GetString());
        Assert.Equal("/packs/Luminous/Riivolution/LuminousReduxBETA.xml", patch.GetProperty("xml").GetString());
        var option = Assert.Single(patch.GetProperty("options").EnumerateArray());
        Assert.Equal("Luminous Redux v2 BETA", option.GetProperty("section-name").GetString());
        Assert.Equal("Luminous Redux", option.GetProperty("option-name").GetString());
        Assert.Equal(saveChoice, option.GetProperty("choice").GetInt32());
    }

    [Fact]
    public void Descriptor_WithoutAReadableXml_UsesThePacksKnownNames()
    {
        var fs = new MockFileSystem(options => options.SimulatingOperatingSystem(SimulationMode.Linux));
        var paths = Substitute.For<ICustomDistributionPaths>();
        paths.GetLaunchJsonFilePath(Packs.Classic).Returns("/output/Classic.json");
        paths.GetRootFolderPath(Packs.Classic).Returns("/packs/Classic");
        paths.GetXmlFilePath(Packs.Classic).Returns("/packs/Classic/Riivolution/ctgpclassic.xml");
        paths.ReadXml(Packs.Classic).Returns((PackXmlInfo?)null);

        new PackLaunchDescriptor(fs, CreateSettings(), paths).GenerateLaunchJson(Packs.Classic);

        using var json = JsonDocument.Parse(fs.File.ReadAllText("/output/Classic.json"));
        var option = json.RootElement.GetProperty("riivolution").GetProperty("patches")[0].GetProperty("options")[0];
        Assert.Equal("CTGP Classic v5", option.GetProperty("section-name").GetString());
        Assert.Equal("CTGP Classic + Save To SD Options", option.GetProperty("option-name").GetString());
        Assert.Equal(1, option.GetProperty("choice").GetInt32());
    }

    [Fact]
    public async Task BlockedDolphinPreflight_WritesNothing()
    {
        var fs = new MockFileSystem(options => options.SimulatingOperatingSystem(SimulationMode.Linux));
        var settings = CreateSettings();
        fs.File.WriteAllText("/game.iso", "game");
        fs.Directory.CreateDirectory("/packs/Luminous/Riivolution");
        fs.File.WriteAllText("/packs/Luminous/Riivolution/LuminousReduxBETA.xml", LuminousXml);
        var dolphin = Substitute.For<IDolphinLaunchService>();
        dolphin.PreflightDolphinAsync().Returns(Fail("cancelled"));
        var remotes = Substitute.For<IWiiRemoteConfigurationService>();
        var descriptor = Substitute.For<IPackLaunchDescriptor>();
        var paths = Substitute.For<ICustomDistributionPaths>();
        paths.GetXmlFilePath(Packs.Luminous).Returns("/packs/Luminous/Riivolution/LuminousReduxBETA.xml");
        var launcher = new PackLaunchService(
            settings,
            fs,
            dolphin,
            remotes,
            Substitute.For<IDolphinPaths>(),
            paths,
            descriptor,
            Substitute.For<IRuntimeEnvironment>(),
            Substitute.For<INativeMiis>()
        );

        Assert.True((await launcher.LaunchAsync(Packs.Luminous)).IsFailure);

        dolphin.DidNotReceive().KillDolphin();
        Assert.Empty(remotes.ReceivedCalls());
        Assert.Empty(descriptor.ReceivedCalls());
    }

    [Fact]
    public async Task NotInstalledPack_FailsBeforeDolphin()
    {
        var fs = new MockFileSystem(options => options.SimulatingOperatingSystem(SimulationMode.Linux));
        fs.File.WriteAllText("/game.iso", "game");
        var dolphin = Substitute.For<IDolphinLaunchService>();
        var paths = Substitute.For<ICustomDistributionPaths>();
        paths.GetXmlFilePath(Packs.Classic).Returns("/packs/Classic/Riivolution/ctgpclassic.xml");
        var launcher = new PackLaunchService(
            CreateSettings(),
            fs,
            dolphin,
            Substitute.For<IWiiRemoteConfigurationService>(),
            Substitute.For<IDolphinPaths>(),
            paths,
            Substitute.For<IPackLaunchDescriptor>(),
            Substitute.For<IRuntimeEnvironment>(),
            Substitute.For<INativeMiis>()
        );

        var result = await launcher.LaunchAsync(Packs.Classic);

        Assert.True(result.IsFailure);
        Assert.Contains("not installed", result.Error.Message);
        Assert.Empty(dolphin.ReceivedCalls());
    }

    [Fact]
    public async Task MiisThatWaitForDolphin_KeepAnotherOneFromStarting()
    {
        var fs = new MockFileSystem(options => options.SimulatingOperatingSystem(SimulationMode.Linux));
        fs.File.WriteAllText("/game.iso", "game");
        fs.Directory.CreateDirectory("/packs/Luminous/Riivolution");
        fs.File.WriteAllText("/packs/Luminous/Riivolution/LuminousReduxBETA.xml", LuminousXml);
        var dolphin = Substitute.For<IDolphinLaunchService>();
        dolphin.PreflightDolphinAsync().Returns(Ok());
        dolphin.LaunchDolphin(default!, default, default).ReturnsForAnyArgs(Ok());
        var paths = Substitute.For<ICustomDistributionPaths>();
        paths.GetXmlFilePath(Packs.Luminous).Returns("/packs/Luminous/Riivolution/LuminousReduxBETA.xml");
        var descriptor = Substitute.For<IPackLaunchDescriptor>();
        descriptor.GenerateLaunchJson(Packs.Luminous).Returns("/launch.json");
        var miis = Substitute.For<INativeMiis>();
        var launcher = new PackLaunchService(
            CreateSettings(),
            fs,
            dolphin,
            Substitute.For<IWiiRemoteConfigurationService>(),
            Substitute.For<IDolphinPaths>(),
            paths,
            descriptor,
            Substitute.For<IRuntimeEnvironment>(),
            miis
        );

        miis.BringBack().Returns(false);
        var result = await launcher.LaunchAsync(Packs.Luminous);
        Assert.Contains("Dolphin is still open", result.Error!.Message);
        await dolphin.DidNotReceiveWithAnyArgs().LaunchDolphin(default!, default, default);

        miis.BringBack().Returns(true);
        Assert.True((await launcher.LaunchAsync(Packs.Luminous)).IsSuccess);
        await dolphin.ReceivedWithAnyArgs(1).LaunchDolphin(default!, default, default);
    }

    private static ISettingsManager CreateSettings()
    {
        var settings = Substitute.For<ISettingsManager>();
        settings.GAME_LOCATION.Returns(new WhWzSetting<string>("GamePath", "/game.iso"));
        settings.Get<string>(Arg.Any<Setting<string>>()).Returns(call => (string)call.Arg<Setting<string>>().Get());
        return settings;
    }
}
