using System.Buffers.Binary;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Testably.Abstractions.Testing;
using WheelWizard.ApplicationData;
using WheelWizard.Dolphin.Paths;
using WheelWizard.Native;
using WheelWizard.Shared.Binary;
using WheelWizard.Shared.Processes;
using WheelWizard.WiiManagement.MiiManagement;

namespace WheelWizard.Test.Features.Native;

public class NativeMiisTests
{
    private const string Dolphin = "/dolphin/Wii/shared2/menu/FaceLib/RFL_DB.dat";
    private const string Native = "/data/Native/NAND/shared2/menu/FaceLib/RFL_DB.dat";

    private readonly MockFileSystem _files = new();
    private readonly IProcessLauncher _processes = Substitute.For<IProcessLauncher>();
    private readonly IDolphinPaths _dolphin = Substitute.For<IDolphinPaths>();
    private readonly Func<NativeMiis> _startLauncher;
    private readonly NativeMiis _miis;

    public NativeMiisTests()
    {
        var data = Substitute.For<IApplicationDataLocation>();
        data.DirectoryPath.Returns("/data");
        _dolphin.WiiFolderPath.Returns("/dolphin/Wii");
        _dolphin.ExecutablePath.Returns("/dolphin/MyDolphin.exe");
        _files.Directory.CreateDirectory("/dolphin/Wii");
        _processes.GetProcessIds(Arg.Any<string>()).Returns([]);
        _startLauncher = () => new(_files, data, _dolphin, _processes, NullLogger<NativeMiis>.Instance);
        _miis = _startLauncher();
    }

    [Fact]
    public void Start_GivesTheNativeVersionDolphinsMiis()
    {
        _miis.Exchange();
        Assert.False(_files.File.Exists(Native)); // Dolphin without Miis

        Save(Dolphin, Made("Ann", 1), Made("Bea", 2));
        var before = _files.File.ReadAllBytes(Dolphin);
        _miis.Exchange();
        Assert.Equal(before, _files.File.ReadAllBytes(Native));
        Assert.Equal(before, _files.File.ReadAllBytes(Dolphin));

        Save(Dolphin, Made("Ann", 1), Made("Bob", 2), Made("Cleo", 3)); // changed and made in Dolphin or in the launcher
        _miis.Exchange();
        Assert.Equal(["0 Ann", "1 Bob", "2 Cleo"], Names(Native));
        Assert.False(_files.File.Exists(Dolphin + ".bak"));
    }

    [Fact]
    public void NewAndChangedMiis_GoIntoBothLists_AndDolphinsOldListIsKept()
    {
        Save(Dolphin, Made("Ann", 1), null, Made("Bea", 2));
        _miis.Exchange();
        var before = _files.File.ReadAllBytes(Dolphin);

        // In the game: Ann gets another name, and Mira and Theo are made
        Save(Native, Made("Anna", 1), Made("Mira", 7, native: true), Made("Bea", 2), Made("Theo", 8, native: true));
        _miis.BringBack();

        Assert.Equal(["0 Anna", "1 Mira", "2 Bea", "3 Theo"], Names(Dolphin));
        Assert.Equal(_files.File.ReadAllBytes(Dolphin), _files.File.ReadAllBytes(Native));
        Assert.Equal(before, _files.File.ReadAllBytes(Dolphin + ".bak"));
        AssertNothingElseChanged(before, _files.File.ReadAllBytes(Dolphin));

        // The same Mii again
        Save(Native, Made("Anna", 1), Made("Mia", 7, native: true), Made("Bea", 2), Made("Theo", 8, native: true));
        _miis.Exchange();
        Assert.Equal(["0 Anna", "1 Mia", "2 Bea", "3 Theo"], Names(Dolphin));
    }

    [Fact]
    public void MiiErasedInDolphin_IsGoneInBoth_UnlessItWasChangedInTheNativeVersion()
    {
        Save(Dolphin, Made("Ann", 1), Made("Bea", 2), Made("Cleo", 3));
        _miis.Exchange();
        Save(Dolphin, null, null, Made("Cleo", 3));
        Save(Native, Made("Ann", 1), Made("Beatrice", 2), Made("Cleo", 3));
        _miis.Exchange();
        Assert.Equal(["0 Beatrice", "2 Cleo"], Names(Dolphin));
        Assert.Equal(["0 Beatrice", "2 Cleo"], Names(Native));
    }

    [Fact]
    public void MiiChangedInBoth_IsAsInDolphin()
    {
        Save(Dolphin, Made("Ann", 1));
        _miis.Exchange();
        Save(Dolphin, Made("Annie", 1));
        Save(Native, Made("Anna", 1), Made("Mira", 7, native: true));
        _miis.Exchange();
        Assert.Equal(["0 Annie", "1 Mira"], Names(Dolphin));
        Assert.Equal(["0 Annie", "1 Mira"], Names(Native));
    }

    [Fact]
    public void FullList_LosesNoMii()
    {
        var most = Enumerable.Range(1, 99).Select(i => (byte[]?)Made("Mii" + i, i)).ToArray();
        Save(Dolphin, most);
        _miis.Exchange();
        Save(Native, [.. most, Made("Mira", 200, native: true)]);
        Save(Dolphin, [.. most, Made("Last", 100)]); // the hundredth, made in Dolphin meanwhile
        var full = _files.File.ReadAllBytes(Dolphin);

        _miis.Exchange();
        Assert.Equal(full, _files.File.ReadAllBytes(Dolphin));
        Assert.Contains("99 Mira", Names(Native)); // still there, and tried again at every start

        most[4] = null; // erased in Dolphin
        Save(Dolphin, [.. most, Made("Last", 100)]);
        _miis.BringBack();
        Assert.Contains("4 Mira", Names(Dolphin));
        Assert.Contains("99 Last", Names(Dolphin));
        Assert.Equal(_files.File.ReadAllBytes(Dolphin), _files.File.ReadAllBytes(Native));
    }

    [Theory]
    [InlineData("Dolphin")]
    [InlineData("dolphin-emu")]
    [InlineData("MyDolphin")]
    [InlineData("LuminousRedux")]
    [InlineData("CTGPClassic")]
    public void RunningGame_KeepsBothListsAsTheyAre(string program)
    {
        Save(Dolphin, Made("Ann", 1));
        _miis.Exchange();
        Save(Native, Made("Ann", 1), Made("Mira", 7, native: true));
        _processes.GetProcessIds(program).Returns([42]);

        Assert.Equal(!program.Contains("dolphin", StringComparison.OrdinalIgnoreCase), _miis.BringBack()); // Mira waits for Dolphin to be closed
        _miis.Exchange();
        Assert.Equal(["0 Ann"], Names(Dolphin));
        Assert.Equal(["0 Ann", "1 Mira"], Names(Native));

        _processes.GetProcessIds(program).Returns([]);
        Assert.True(_miis.BringBack());
        Assert.Equal(["0 Ann", "1 Mira"], Names(Dolphin));
    }

    [Fact]
    public void RunningDolphin_StillGivesItsMiis_WhenNothingNewIsInTheNativeVersion()
    {
        Save(Dolphin, Made("Ann", 1));
        _miis.Exchange();
        Save(Dolphin, Made("Ann", 1), Made("Bea", 2));
        _processes.GetProcessIds("Dolphin").Returns([42]);
        _miis.Exchange();
        Assert.Equal(["0 Ann", "1 Bea"], Names(Native));
    }

    [Fact]
    public void DolphinWithoutAList_GetsTheNativeOne()
    {
        Save(Native, Made("Mira", 7, native: true));
        _miis.BringBack();
        Assert.Equal(["0 Mira"], Names(Dolphin));
        Assert.Equal(_files.File.ReadAllBytes(Dolphin), _files.File.ReadAllBytes(Native));

        // The list is gone from Dolphin's folder: nobody erased the Miis one by one, so they are put back before the launcher or the game makes an empty list there
        _files.File.Delete(Dolphin);
        _miis.BringBack();
        Assert.Equal(["0 Mira"], Names(Dolphin));
        _files.File.Delete(Dolphin);
        _miis.Exchange();
        Assert.Equal(["0 Mira"], Names(Dolphin));
        Assert.Equal(["0 Mira"], Names(Native));
        _files.File.Delete(Dolphin);
        Save(Native, Made("Mira", 7, native: true), Made("Theo", 8, native: true));
        _miis.Exchange();
        Assert.Equal(["0 Mira", "1 Theo"], Names(Dolphin));
    }

    [Fact]
    public void AnotherDolphinFolder_GetsTheMiisOfTheNativeVersion()
    {
        Save(Dolphin, Made("Ann", 1));
        _miis.Exchange();
        Save(Native, Made("Ann", 1), Made("Mira", 7, native: true));
        _miis.Exchange();

        // A new Dolphin: the launcher itself puts an empty list into its folder
        const string other = "/other/Wii/shared2/menu/FaceLib/RFL_DB.dat";
        Save(other);
        _dolphin.WiiFolderPath.Returns("/other/Wii");
        _miis.BringBack();
        Assert.Equal(["0 Ann", "1 Mira"], Names(other));
        _miis.Exchange();
        Assert.Equal(["0 Ann", "1 Mira"], Names(Native));

        // From then on that one counts: what is erased there is gone
        Save(other, null, Made("Mira", 7, native: true));
        _miis.Exchange();
        Assert.Equal(["1 Mira"], Names(Native));
        Assert.Equal(["0 Ann", "1 Mira"], Names(Dolphin));
    }

    /// <summary>Dolphin's folder was deleted, made anew or put back from a backup, all at the same place. Nobody erased the Miis one by one, so the native version still has them.</summary>
    [Fact]
    public void AnotherListAtTheSamePlace_LosesNoMii()
    {
        Save(Dolphin, Made("Ann", 1));
        _miis.Exchange();
        var backup = _files
            .Directory.GetFiles("/dolphin", "*", SearchOption.AllDirectories)
            .ToDictionary(file => file, _files.File.ReadAllBytes);
        Save(Native, Made("Ann", 1), Made("Mira", 7, native: true));
        _miis.Exchange();
        Assert.Equal(["0 Ann", "1 Mira"], Names(Dolphin));

        // Deleted, and the game, the setup or My Miis made an empty list before the launcher looked
        _files.Directory.Delete("/dolphin", true);
        Save(Dolphin);
        _startLauncher().Exchange();
        Assert.Equal(["0 Ann", "1 Mira"], Names(Dolphin));
        Assert.Equal(["0 Ann", "1 Mira"], Names(Native));

        // Deleted, and there is the list of somebody else
        _files.Directory.Delete("/dolphin", true);
        Save(Dolphin, Made("Bea", 2));
        _startLauncher().BringBack();
        Assert.Equal(["0 Bea", "1 Ann", "2 Mira"], Names(Dolphin));
        Assert.Equal(["0 Bea", "1 Ann", "2 Mira"], Names(Native));

        // From before Mira was made
        _files.Directory.Delete("/dolphin", true);
        foreach (var (file, bytes) in backup)
        {
            _files.Directory.CreateDirectory(_files.Path.GetDirectoryName(file)!);
            _files.File.WriteAllBytes(file, bytes);
        }
        _startLauncher().Exchange();
        Assert.Equal(["0 Ann", "1 Bea", "2 Mira"], Names(Dolphin));

        // From then on that one counts again: what is erased there is gone
        Save(Dolphin, null, Made("Bea", 2), Made("Mira", 7, native: true));
        _startLauncher().Exchange();
        Assert.Equal(["1 Bea", "2 Mira"], Names(Dolphin));
        Assert.Equal(["1 Bea", "2 Mira"], Names(Native));
    }

    /// <summary>My Miis or the setup looks for the list while a program is open, so it can't get the native version's yet, and makes an empty one.</summary>
    [Theory]
    [InlineData("Dolphin")]
    [InlineData("LuminousRedux")]
    [InlineData("nothing", "/dolphin/Wii")]
    [InlineData("nothing", "/dolphin")]
    public void EmptyListOfTheLauncher_LosesNoMii(string program, string? deleted = null)
    {
        var repository = new MiiRepositoryServiceService(_files, _dolphin, _miis);
        Save(Dolphin, Made("Ann", 1));
        _miis.Exchange();
        Save(Native, Made("Ann", 1), Made("Mira", 7, native: true));
        _miis.Exchange();

        if (deleted is null)
            _files.File.Delete(Dolphin);
        else
            _files.Directory.Delete(deleted, true);
        _files.Directory.CreateDirectory("/dolphin/Config"); // the setup makes the folder, but none for the NAND
        _processes.GetProcessIds(program).Returns([42]);
        Assert.False(repository.Exists());
        Assert.True(repository.ForceCreateDatabase().IsSuccess);
        Assert.Empty(Names(Dolphin));

        _processes.GetProcessIds(program).Returns([]);
        Assert.True(repository.Exists());
        Assert.Equal(["0 Ann", "1 Mira"], Names(Dolphin));
        _miis.Exchange();
        Assert.Equal(["0 Ann", "1 Mira"], Names(Native));
    }

    /// <summary>The launcher looks before it starts Dolphin. When the list is damaged or gone then, the game makes a new one, in which nobody has erased anything.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ListThatAGameMakesAnew_LosesNoMii(bool isDamaged)
    {
        Save(Dolphin, Made("Ann", 1));
        _miis.Exchange();
        Save(Native, Made("Ann", 1), Made("Mira", 7, native: true));
        _miis.BringBack();
        Assert.Equal(["0 Ann", "1 Mira"], Names(Dolphin));

        if (isDamaged)
        {
            var list = _files.File.ReadAllBytes(Dolphin);
            list[100] ^= 1;
            _files.File.WriteAllBytes(Dolphin, list);
            _files.File.SetLastWriteTimeUtc(Dolphin, _time = _time.AddSeconds(5));
        }
        else
        {
            _files.File.Delete(Dolphin);
            _processes.GetProcessIds("Dolphin").Returns([42]); // so it can't get the native version's back yet
        }
        Assert.Equal(isDamaged, _miis.BringBack());
        Save(Dolphin);

        _processes.GetProcessIds("Dolphin").Returns([]);
        _miis.Exchange();
        Assert.Equal(["0 Ann", "1 Mira"], Names(Dolphin));
        Assert.Equal(["0 Ann", "1 Mira"], Names(Native));
    }

    /// <summary>Beside an empty list, the note about the old one would say that all of its Miis were erased.</summary>
    [Fact]
    public void EmptyListOfTheLauncher_IsNotMadeWhileTheNoteOfTheOldOneIsThere()
    {
        var repository = new MiiRepositoryServiceService(_files, _dolphin, _miis);
        Save(Dolphin, Made("Ann", 1));
        _miis.Exchange();
        _files.File.Delete(Dolphin);
        var isLocked = true;
        _files.Intercept.Deleting(
            FileSystemTypes.File,
            change =>
            {
                if (isLocked && change.Path?.EndsWith(".known") == true)
                    throw new IOException("Locked");
            }
        );

        Assert.True(repository.ForceCreateDatabase().IsFailure);
        Assert.False(_files.File.Exists(Dolphin));

        isLocked = false;
        Assert.True(repository.ForceCreateDatabase().IsSuccess);
        _miis.Exchange();
        Assert.Equal(["0 Ann"], Names(Dolphin));
        Assert.Equal(["0 Ann"], Names(Native));
    }

    /// <summary>One Dolphin folder on a drive or in a cloud, and a launcher with its own native version on each computer.</summary>
    [Fact]
    public void TwoComputersWithOneDolphinFolder_KeepWhatWasErasedErased()
    {
        const string otherNative = "/data2/Native/NAND/shared2/menu/FaceLib/RFL_DB.dat";
        var otherData = Substitute.For<IApplicationDataLocation>();
        otherData.DirectoryPath.Returns("/data2");
        var other = new NativeMiis(_files, otherData, _dolphin, _processes, NullLogger<NativeMiis>.Instance);

        Save(Dolphin, Made("Ann", 1), Made("Bea", 2));
        _miis.Exchange();
        other.Exchange();
        Save(Dolphin, null, Made("Bea", 2), Made("Cleo", 3)); // on the first computer
        _miis.Exchange();
        other.Exchange();
        Assert.Equal(["1 Bea", "2 Cleo"], Names(Dolphin));
        Assert.Equal(["1 Bea", "2 Cleo"], Names(otherNative));
        Save(Dolphin, null, null, Made("Cleo", 3)); // on the other one
        other.Exchange();
        _miis.Exchange();
        Assert.Equal(["2 Cleo"], Names(Dolphin));
        Assert.Equal(["2 Cleo"], Names(Native));
    }

    /// <summary>The packs' Mii Creator looks for this file: launchers without it would undo what it saves.</summary>
    [Fact]
    public void EveryStart_LeavesTheFileThePacksLookFor()
    {
        const string given = "/data/Native/NAND/shared2/menu/FaceLib/RFL_DB.given";
        _miis.BringBack();
        Assert.False(_files.File.Exists(given)); // that was no start
        _dolphin.WiiFolderPath.Returns("/nowhere");
        _miis.Exchange();
        Assert.True(_files.File.Exists(given)); // no Dolphin

        _files.File.Delete(given);
        _dolphin.WiiFolderPath.Returns("/dolphin/Wii");
        Save(Dolphin, Made("Ann", 1));
        Save(Native, Made("Ann", 1), Made("Mira", 7, native: true));
        _processes.GetProcessIds("Dolphin").Returns([42]);
        _miis.Exchange();
        Assert.True(_files.File.Exists(given)); // an older launcher was used before, and now Dolphin is open
        _processes.GetProcessIds("Dolphin").Returns([]);
        _miis.Exchange();
        Assert.Equal(["0 Ann", "1 Mira"], Names(Dolphin));
        Assert.True(_files.File.ReadAllBytes(given).Length > 779_968);
    }

    [Fact]
    public void DamagedLists_AreNeitherWrittenNorSpread()
    {
        Save(Native, Made("Mira", 7, native: true));
        Save(Dolphin, Made("Ann", 1));
        var broken = _files.File.ReadAllBytes(Dolphin);
        broken[40] ^= 1; // its checksum is wrong now
        _files.File.WriteAllBytes(Dolphin, broken);
        _miis.Exchange();
        Assert.Equal(broken, _files.File.ReadAllBytes(Dolphin));
        Assert.Equal(["0 Mira"], Names(Native));

        Save(Dolphin, Made("Ann", 1));
        _files.File.WriteAllBytes(Native, broken);
        _miis.Exchange();
        Assert.Equal(["0 Ann"], Names(Native));
        Assert.Equal(["0 Ann"], Names(Dolphin));
        _files.File.WriteAllBytes(Native, []); // cut off while it was made
        _miis.Exchange();
        Assert.Equal(["0 Ann"], Names(Native));
    }

    /// <summary>The launcher's import could give two different Miis the same number, and other programs keep the number of a copy.</summary>
    [Fact]
    public void TwoMiisWithTheSameNumber_StayTwo()
    {
        Save(Dolphin, Made("Ann", 1), Made("Cleo", 3), Made("Dora", 3));
        var before = _files.File.ReadAllBytes(Dolphin);
        for (var start = 0; start < 3; start++)
        {
            _miis.Exchange();
            Assert.Equal(before, _files.File.ReadAllBytes(Dolphin)); // nobody changed anything
            Assert.Equal(before, _files.File.ReadAllBytes(Native));
        }

        Save(Native, Made("Ann", 1), Made("Cleo", 3), Made("Dorothy", 3));
        _miis.Exchange();
        Assert.Equal(["0 Ann", "1 Cleo", "2 Dorothy"], Names(Dolphin));
        Save(Native, Made("Ann", 1), Made("Cleopatra", 3), Made("Dorothy", 3));
        _miis.Exchange();
        Assert.Equal(["0 Ann", "1 Cleopatra", "2 Dorothy"], Names(Dolphin));

        // One erased in Dolphin, the other changed in the native version
        Save(Dolphin, Made("Ann", 1), Made("Cleopatra", 3));
        Save(Native, Made("Ann", 1), Made("Cleopatra", 3), Made("Dora", 3));
        _miis.Exchange();
        Assert.Equal(["0 Ann", "1 Cleopatra", "2 Dora"], Names(Dolphin));
        Assert.Equal(_files.File.ReadAllBytes(Dolphin), _files.File.ReadAllBytes(Native));

        // Another Dolphin folder that has one of the two already
        const string other = "/other/Wii/shared2/menu/FaceLib/RFL_DB.dat";
        Save(other, Made("Cleopatra", 3), Made("Ed", 5));
        _dolphin.WiiFolderPath.Returns("/other/Wii");
        _miis.Exchange();
        Assert.Equal(["0 Cleopatra", "1 Ed", "2 Ann", "3 Dora"], Names(other));
        Assert.Equal(["0 Cleopatra", "1 Ed", "2 Ann", "3 Dora"], Names(Native));
    }

    [Fact]
    public void ListFromAnOlderLauncher_BringsOnlyWhatTheNativeVersionMade()
    {
        // 1.12 gave Ann and Bea; since then Bea was erased in Dolphin, and Mira was made in the native version
        Save(Dolphin, Made("Ann", 1));
        Save(Native, Made("Ann", 1), Made("Bea", 2), Made("Mira", 7, native: true));
        _miis.BringBack();
        Assert.Equal(["0 Ann", "1 Mira"], Names(Dolphin));
        Assert.Equal(["0 Ann", "1 Mira"], Names(Native));
    }

    [Fact]
    public void Reading_LeavesTheNativeListAlone_WhenNothingWasMadeThere()
    {
        Save(Dolphin, Made("Ann", 1));
        _miis.Exchange();
        var given = _files.File.GetLastWriteTimeUtc(Native);
        Save(Dolphin, Made("Ann", 1), Made("Bea", 2));
        _miis.BringBack();
        _startLauncher().BringBack();
        Assert.Equal(["0 Ann"], Names(Native)); // the next start gives it Bea
        Assert.Equal(given, _files.File.GetLastWriteTimeUtc(Native));
        Assert.Equal(["0 Ann", "1 Bea"], Names(Dolphin));
    }

    /// <summary>A made-up Mii: its name and number, and which console made it.</summary>
    private static byte[] Made(string name, int number, bool native = false)
    {
        var mii = new byte[74];
        Encoding.BigEndianUnicode.GetBytes(name).CopyTo(mii, 2);
        BinaryPrimitives.WriteUInt32BigEndian(mii.AsSpan(0x18), 0x80000000 | (uint)number);
        BinaryPrimitives.WriteUInt32BigEndian(mii.AsSpan(0x1C), native ? 0xC8123456 : 0x24010203);
        return mii;
    }

    private void Save(string path, params byte[]?[] miis)
    {
        var list = new byte[779_968];
        "RNOD"u8.CopyTo(list);
        "RNHD"u8.CopyTo(list.AsSpan(0x1D00));
        list[0x1F1E0 + 500] = 77; // the parade's Miis come after the list
        for (var i = 0; i < miis.Length; i++)
            miis[i]?.CopyTo(list, 4 + 74 * i);
        BinaryPrimitives.WriteUInt16BigEndian(list.AsSpan(0x1F1DE), Crc.ComputeCrc16Ccitt(list, 0, 0x1F1DE));
        _files.Directory.CreateDirectory(_files.Path.GetDirectoryName(path)!);
        _files.File.WriteAllBytes(path, list);
        _files.File.SetLastWriteTimeUtc(path, _time = _time.AddSeconds(5));
    }

    private DateTime _time = new(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>Its Miis with their places. The checksum has to be right.</summary>
    private string[] Names(string path)
    {
        var list = _files.File.ReadAllBytes(path);
        Assert.Equal(779_968, list.Length);
        Assert.Equal(Crc.ComputeCrc16Ccitt(list, 0, 0x1F1DE), BinaryPrimitives.ReadUInt16BigEndian(list.AsSpan(0x1F1DE)));
        return Enumerable
            .Range(0, 100)
            .Where(i => list[4 + 74 * i + 0x18] != 0)
            .Select(i => $"{i} {Encoding.BigEndianUnicode.GetString(list, 4 + 74 * i + 2, 20).TrimEnd('\0')}")
            .ToArray();
    }

    private static void AssertNothingElseChanged(byte[] before, byte[] after)
    {
        for (var i = 0; i < before.Length; i++)
            if (i is < 4 or >= 4 + 74 * 100 && i is not (0x1F1DE or 0x1F1DF))
                Assert.True(before[i] == after[i], $"byte {i:X} changed");
    }
}
