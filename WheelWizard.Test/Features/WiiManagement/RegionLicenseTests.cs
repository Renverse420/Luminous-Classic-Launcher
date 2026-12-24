using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Testably.Abstractions.Testing;
using WheelWizard.CustomDistributions;
using WheelWizard.Dolphin.Paths;
using WheelWizard.MiiImages.Domain;
using WheelWizard.Models.Enums;
using WheelWizard.RrRooms;
using WheelWizard.Settings;
using WheelWizard.Shared.Binary;
using WheelWizard.Shared.Platform;
using WheelWizard.Shared.Polling;
using WheelWizard.Shared.Processes;
using WheelWizard.WiiManagement;
using WheelWizard.WiiManagement.GameLicense;
using WheelWizard.WiiManagement.MiiManagement;
using WheelWizard.WiiManagement.MiiManagement.Domain.Mii;

namespace WheelWizard.Test.Features.WiiManagement;

public class RegionLicenseTests
{
    [Fact]
    public void RegionSummaries_KeepSparseSlotIndexes_AndDoNotChangeActiveData()
    {
        var (service, fs, settings) = Create();
        AddSave(fs, MarioKartWiiEnums.Regions.Europe, 0, 3);
        AddSave(fs, MarioKartWiiEnums.Regions.Japan, 2);
        var users = service.LicenseCollection.Users;
        var profiles = service.GetRegionLicenses();
        Assert.Equal(3, profiles.Count);
        Assert.Equal(new[] { 0, 3 }, profiles.Where(p => p.Region == MarioKartWiiEnums.Regions.Europe).Select(p => p.Slot));
        Assert.Equal("Slot 3", profiles.Single(p => p.Region == MarioKartWiiEnums.Regions.Japan).Name);
        Assert.Same(users, service.LicenseCollection.Users);
        Assert.Empty(users);
        Assert.DoesNotContain(settings.ReceivedCalls(), call => call.GetMethodInfo().Name == "Set");
    }

    [Fact]
    public void RegionSummaries_IncludeAtMostFourProfilesPerRegion()
    {
        var (service, fs, _) = Create();
        foreach (var region in Enum.GetValues<MarioKartWiiEnums.Regions>().Where(r => r != MarioKartWiiEnums.Regions.None))
            AddSave(fs, region, 0, 1, 2, 3);
        Assert.Equal(16, service.GetRegionLicenses().Count);
    }

    [Fact]
    public void RegionSummaries_IgnoreTruncatedAndEmptySaves()
    {
        var (service, fs, _) = Create();
        AddSave(fs, MarioKartWiiEnums.Regions.Europe);
        fs.Directory.CreateDirectory("/saves/RMCJ");
        fs.File.WriteAllText("/saves/RMCJ/rksys.dat", "RKSD0006");
        Assert.Empty(service.GetRegionLicenses());
    }

    [Fact]
    public void LoadLicense_ReadsTheVrAndBrOfThePacksRatingFile()
    {
        var (service, fs, _) = Create();
        AddSave(fs, MarioKartWiiEnums.Regions.Europe, 0);
        var current = new byte[1208];
        Convert.FromHexString("5252525400020064").CopyTo(current, 0);
        BigEndianBinary.WriteUInt32BigEndian(current, 8, 1);
        BigEndianBinary.WriteUInt32BigEndian(current, 12, 25862);
        BigEndianBinary.WriteUInt32BigEndian(current, 16, 75001);
        fs.Directory.CreateDirectory("/nand/shared2/Pulsar/LumRedux");
        fs.File.WriteAllBytes("/nand/shared2/Pulsar/LumRedux/LUMRating.pul", current);

        Assert.True(service.LoadLicense().IsSuccess);
        Assert.Equal((25862u, 75001u), (service.GetUserData(0).Vr, service.GetUserData(0).Br));
    }

    [Fact]
    public void LoadLicense_ShowsTheGamesOwnMii()
    {
        var defaultMiis = Substitute.For<IDefaultMiiLibrary>();
        defaultMiis.Get(0x80000003).Returns(new Mii { MiiId = 0x80000003, SystemId = 0xECFF82D2 });
        var (service, fs, _) = Create(defaultMiis);
        AddSave(fs, MarioKartWiiEnums.Regions.Europe, 0);
        SetMiiIds(fs, 0x80000003, 0xECFF82D2);

        Assert.True(service.LoadLicense().IsSuccess);

        var mii = service.GetUserData(0).Mii;
        Assert.Equal(0x80000003, mii!.MiiId);
        Assert.Same(mii, LockedMii.For(mii));
        // It isn't in the Mii file, so there is nothing to rename.
        Assert.True(service.ChangeMiiName(0, "Renamed").IsFailure);
    }

    [Fact]
    public void LoadLicense_KeepsTheSavesNameOfAMissingMii()
    {
        var defaultMiis = Substitute.For<IDefaultMiiLibrary>();
        var (service, fs, _) = Create(defaultMiis);
        AddSave(fs, MarioKartWiiEnums.Regions.Europe, 0);
        // The same id as one of the game's own, but made on a console.
        SetMiiIds(fs, 0x80000003, 0x12345678);

        Assert.True(service.LoadLicense().IsSuccess);

        var user = service.GetUserData(0);
        Assert.Equal("Slot 1", user.NameOfMii);
        Assert.IsType<LockedMii>(LockedMii.For(user.Mii));
        Assert.True(service.ChangeMiiName(0, "Renamed").IsFailure);
        Assert.Equal("Slot 1", user.NameOfMii);
        defaultMiis.DidNotReceiveWithAnyArgs().Get(default);
    }

    private static void SetMiiIds(MockFileSystem fs, uint miiId, uint systemId)
    {
        const string path = "/saves/RMCP/rksys.dat";
        var data = fs.File.ReadAllBytes(path);
        BigEndianBinary.WriteUInt32BigEndian(data, 8 + 0x28, miiId);
        BigEndianBinary.WriteUInt32BigEndian(data, 8 + 0x2C, systemId);
        fs.File.WriteAllBytes(path, data);
    }

    [Theory]
    [InlineData(1207, 2, 100)]
    [InlineData(1608, 3, 100)]
    [InlineData(1208, 2, 99)]
    [InlineData(1208, 1, 100)]
    public void ReadRating_RejectsInvalidLayout(int size, ushort version, ushort capacity)
    {
        var data = new byte[size];
        BigEndianBinary.WriteUInt32BigEndian(data, 0, 0x52525254);
        BigEndianBinary.WriteUInt16BigEndian(data, 4, version);
        BigEndianBinary.WriteUInt16BigEndian(data, 6, capacity);
        BigEndianBinary.WriteUInt32BigEndian(data, 8, 1);
        Assert.Null(new PackRatingReader().ReadRatingFromFile(data, 1));
    }

    private static void AddSave(MockFileSystem fs, MarioKartWiiEnums.Regions region, params int[] slots)
    {
        var data = new byte[0x2BC000];
        Encoding.ASCII.GetBytes("RKSD0006").CopyTo(data, 0);
        foreach (var slot in slots)
        {
            var offset = 8 + slot * 0x8CC0;
            Encoding.ASCII.GetBytes("RKPD").CopyTo(data, offset);
            Encoding.BigEndianUnicode.GetBytes($"Slot {slot + 1}").CopyTo(data, offset + 0x14);
            BigEndianBinary.WriteUInt32BigEndian(data, offset + 0x5C, (uint)(slot + 1));
        }
        var path = $"/saves/{GameRegion.GetGameId(region)}/rksys.dat";
        fs.Directory.CreateDirectory(fs.Path.GetDirectoryName(path)!);
        fs.File.WriteAllBytes(path, data);
    }

    private static (GameLicenseSingletonService, MockFileSystem, ISettingsManager) Create(IDefaultMiiLibrary? defaultMiis = null)
    {
        var fs = new MockFileSystem();
        var paths = Substitute.For<ICustomDistributionPaths>();
        paths.ActivePack.Returns(Packs.Luminous);
        paths.GetRootFolderPath(Arg.Any<PackDefinition>()).Returns("/saves");
        paths
            .GetSaveFolderPath(Arg.Any<PackDefinition>(), Arg.Any<MarioKartWiiEnums.Regions>())
            .Returns(call => "/saves/" + GameRegion.GetGameId(call.ArgAt<MarioKartWiiEnums.Regions>(1)));
        var settings = Substitute.For<ISettingsManager>();
        var miis = Substitute.For<IMiiDbService>();
        miis.GetByAvatarId(Arg.Any<uint>()).Returns(Fail("Missing Mii"));
        var dolphinPaths = Substitute.For<IDolphinPaths>();
        var gameNand = Substitute.For<IGameNandLocator>();
        gameNand.Current.Returns(new GameNand("/nand"));
        var saveRegions = Substitute.For<ISaveRegionService>();
        saveRegions.ResolveActiveRegion(Arg.Any<Func<MarioKartWiiEnums.Regions, string?>>()).Returns(MarioKartWiiEnums.Regions.Europe);
        var service = new GameLicenseSingletonService(
            miis,
            defaultMiis ?? Substitute.For<IDefaultMiiLibrary>(),
            fs,
            new PackRatingReader(),
            settings,
            saveRegions,
            dolphinPaths,
            gameNand,
            paths,
            Substitute.For<IRoomPresence>(),
            Substitute.For<IProcessLauncher>(),
            Substitute.For<IRuntimeEnvironment>(),
            Substitute.For<IUnixProcessService>(),
            Substitute.For<IPollingScheduler>(),
            System.TimeProvider.System,
            NullLogger<GameLicenseSingletonService>.Instance
        );
        return (service, fs, settings);
    }
}
