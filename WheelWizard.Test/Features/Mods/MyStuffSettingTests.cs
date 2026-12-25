using System.Buffers.Binary;
using Testably.Abstractions.Testing;
using WheelWizard.CustomDistributions;
using WheelWizard.Dolphin.Paths;
using WheelWizard.Mods;
using WheelWizard.Native;
using WheelWizard.Settings;
using WheelWizard.Settings.Types;

namespace WheelWizard.Test.Features.Mods;

public class MyStuffSettingTests
{
    private const string Path = "/dolphin/Wii/shared2/Pulsar/LumRedux/Settings.pul";
    private const int Pages = 0x20;
    private const int Misc = 0x80;
    private const int At = Pages + 0x14 + 5 * 12 + 8;

    [Theory]
    [InlineData(0, MyStuffMode.Off)]
    [InlineData(1, MyStuffMode.FromPack)]
    [InlineData(2, MyStuffMode.Ctgp)]
    [InlineData(3, MyStuffMode.CtgpMusicOnly)]
    public void Setting_IsRead_AndTurnedOn(byte value, MyStuffMode expected)
    {
        var (files, setting) = Create(GameSettings(value));
        Assert.Equal(expected, setting.Read(Packs.Luminous));

        Assert.True(setting.TurnOn(Packs.Luminous).IsSuccess);

        Assert.Equal(MyStuffMode.FromPack, setting.Read(Packs.Luminous));
        // Nothing but this one byte.
        Assert.Equal(GameSettings(1), files.File.ReadAllBytes(Path));
    }

    [Fact]
    public void Setting_IsUnknown_InAFileOfAnotherKind()
    {
        foreach (
            var change in new Action<byte[]>[]
            {
                file => file[0] = 0, // not the pack's settings
                file => file[7] = 3, // an older version
                file => file[Misc + 0xC + 0x4F] = 0, // from before Beta 97: the byte can hold anything
                file => file[Pages + 0xF] = 5, // without that page
                file => file[At] = 33, // no such choice
                file => file[0x11] = 0x7F, // leads out of the file
            }
        )
        {
            var content = GameSettings(0);
            change(content);
            var (files, setting) = Create(content);

            Assert.Null(setting.Read(Packs.Luminous));
            if (content[At] != 33)
                Assert.True(setting.TurnOn(Packs.Luminous).IsFailure);
            if (content[At] != 33)
                Assert.Equal(content, files.File.ReadAllBytes(Path));
        }

        Assert.Null(Create(new byte[6]).Setting.Read(Packs.Luminous));
        // Never started: the other pack has no file.
        Assert.Null(Create(GameSettings(1)).Setting.Read(Packs.Classic));
    }

    private static (MockFileSystem Files, MyStuffSetting Setting) Create(byte[] content)
    {
        var files = new MockFileSystem(options => options.SimulatingOperatingSystem(SimulationMode.Linux));
        files.Directory.CreateDirectory("/dolphin/Wii/shared2/Pulsar/LumRedux");
        files.File.WriteAllBytes(Path, content);
        var dolphin = Substitute.For<IDolphinPaths>();
        dolphin.WiiFolderPath.Returns("/dolphin/Wii");
        var settings = Substitute.For<ISettingsManager>();
        settings.LUMINOUS_PLAY_WITH.Returns(new WhWzSetting<string>("LuminousPlayWith", "dolphin", _ => { }));
        settings.CLASSIC_PLAY_WITH.Returns(new WhWzSetting<string>("ClassicPlayWith", "dolphin", _ => { }));
        settings.Get(Arg.Any<Setting<string>>()).Returns("dolphin");
        return (files, new(dolphin, Substitute.For<INativeBuildService>(), settings, files));
    }

    /// <summary>As the packs write it: a header with the sections' places, the pages, the misc section.</summary>
    private static byte[] GameSettings(byte myStuff)
    {
        var file = new byte[0x100];
        Number(0, 0x50554C50);
        Number(4, 4);
        Number(0x10, Pages);
        Number(0x14, Misc);
        Number(Pages, 0x50414745);
        Number(Pages + 0xC, 7);
        file[At] = myStuff;
        file[Misc + 0xC + 0x4F] = 0x80;
        return file;

        void Number(int at, uint value) => BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(at), value);
    }
}
