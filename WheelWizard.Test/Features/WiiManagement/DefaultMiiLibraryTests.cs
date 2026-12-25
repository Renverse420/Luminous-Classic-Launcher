using Testably.Abstractions.Testing;
using WheelWizard.DiscImages;
using WheelWizard.Settings;
using WheelWizard.Settings.Types;
using WheelWizard.Test.Features.DiscImages;
using WheelWizard.WiiManagement.MiiManagement;
using WheelWizard.WiiManagement.MiiManagement.Domain.Mii;

namespace WheelWizard.Test.Features.WiiManagement;

public class DefaultMiiLibraryTests
{
    private const uint SystemId = 0xECFF82D2;

    [Theory]
    [InlineData("iso")]
    [InlineData("wbfs")]
    [InlineData("rvz")]
    public void Get_ReadsTheSixMiisFromTheGamesProgram(string format)
    {
        var library = Fixture(Program(6), format);

        for (var index = 0u; index < 6; index++)
        {
            var mii = library.Get(0x80000000 + index);
            Assert.True(mii.IsSuccess, mii.IsFailure ? mii.Error.Message : null);
            Assert.Equal((0x80000000 + index, SystemId), (mii.Value.MiiId, mii.Value.SystemId));
            Assert.Equal((MiiFavoriteColor)index, mii.Value.MiiFavoriteColor);
        }

        Assert.True(library.Get(0x80000006).IsFailure);
        Assert.NotSame(library.Get(0x80000000).Value, library.Get(0x80000000).Value);
    }

    [Fact]
    public void Get_FailsWithoutTheMiisOrAGameFile()
    {
        Assert.True(Fixture(Program(5)).Get(0x80000000).IsFailure);
        Assert.True(Fixture(Program(6), location: "").Get(0x80000000).IsFailure);
        Assert.True(Fixture(Program(6), location: "/games/other.iso").Get(0x80000000).IsFailure);
    }

    [Fact]
    public void Get_ReadsTheGameFileOnce()
    {
        var discImages = Substitute.For<IDiscImageService>();
        discImages.ReadMainProgram("/games/mkw.iso").Returns(Program(6));
        var library = Fixture(Program(6), discImages: discImages);

        library.Get(0x80000000);
        library.Get(0x80000001);

        discImages.Received(1).ReadMainProgram("/games/mkw.iso");
    }

    [Theory]
    [InlineData(0x80000000, SystemId, true)]
    [InlineData(0x80000005, SystemId, true)]
    [InlineData(0x80000006, SystemId, false)]
    [InlineData(0x7FFFFFFF, SystemId, false)]
    [InlineData(0x80000000, 0x12345678, false)]
    public void IsDefault_NeedsBothIds(uint miiId, uint systemId, bool expected) =>
        Assert.Equal(expected, DefaultMiiLibrary.IsDefault(miiId, systemId));

    /// <summary>A program with made-up Miis under the ids of the game's own, each with another favorite color.</summary>
    private static byte[] Program(int miis)
    {
        var program = SyntheticWiiDisc.Dol(0x400, 3);
        for (var index = 0; index < miis; index++)
        {
            var mii = MiiFactory.CreateDefaultMale();
            mii.MiiId = 0x80000000 + (uint)index;
            mii.SystemId = SystemId;
            mii.MiiFavoriteColor = (MiiFavoriteColor)index;
            MiiSerializer.Serialize(mii).Value.CopyTo(program, 0x122 + index * MiiSerializer.MiiBlockSize);
        }

        return program;
    }

    private static DefaultMiiLibrary Fixture(
        byte[] program,
        string format = "iso",
        string location = "/games/mkw.iso",
        IDiscImageService? discImages = null
    )
    {
        var fs = new MockFileSystem();
        fs.Directory.CreateDirectory("/games");
        fs.File.WriteAllBytes("/games/mkw.iso", new SyntheticWiiDisc { MainDol = program }.Build(format));
        var settings = Substitute.For<ISettingsManager>();
        var setting = new WhWzSetting<string>("GameLocation", location);
        settings.GAME_LOCATION.Returns(setting);
        settings.Get<string>(setting).Returns(location);
        return new DefaultMiiLibrary(settings, discImages ?? new DiscImageService(fs), fs);
    }
}
