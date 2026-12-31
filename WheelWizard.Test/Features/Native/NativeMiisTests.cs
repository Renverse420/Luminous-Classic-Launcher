using System.Buffers.Binary;
using System.IO.Abstractions;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Testably.Abstractions.Testing;
using WheelWizard.ApplicationData;
using WheelWizard.Dolphin.Paths;
using WheelWizard.Native;
using WheelWizard.Shared.Binary;
using WheelWizard.Shared.Processes;
using WheelWizard.Test.Shared.IO;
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
        var files = TwoStepSwaps.Of<IFileSystem>(_files, SwapHalf);
        _startLauncher = () => new(files, data, _dolphin, _processes, NullLogger<NativeMiis>.Instance);
        _miis = _startLauncher();
        _files.Intercept.Event(change =>
        {
            if (!_isWatched)
                return;
            _steps++;
            if (_steps >= _stopAt || _locked is not null && change.Path?.Replace('\\', '/').Contains(_locked) == true)
            {
                _isRefused = true;
                throw new IOException("Refused");
            }
            if (change.ChangeType != WatcherChangeTypes.Created || change.Path?.EndsWith(".tmp") != true)
                _written++;
        });
    }

    /// <summary>The launcher can be stopped in the middle of a swap as well: a Mac has only made the backup by then, and on Windows none of the two files has the name.</summary>
    private void SwapHalf(string path, string backup)
    {
        if (!_isWatched || ++_steps < _stopAt)
            return;
        _isWatched = false;
        if (_isWindows)
            _files.File.Move(path, backup, true);
        else
            _files.File.Copy(path, backup, true);
        (_isWatched, _isRefused) = (true, true);
        throw new IOException("Stopped");
    }

    private bool _isWatched;
    private bool _isWindows;
    private string? _locked;
    private int _stopAt = int.MaxValue;
    private int _steps;
    private int _written;
    private bool _isRefused;

    /// <summary>An exchange by a launcher that was started for it. It is stopped at this step, or it can't write where the path has this in it.</summary>
    /// <returns>How many changes it made to files.</returns>
    private int Exchange(string? locked = null, int stopAt = int.MaxValue)
    {
        (_isWatched, _locked, _stopAt, _steps, _written, _isRefused) = (true, locked, stopAt, 0, 0, false);
        _startLauncher().Exchange();
        _isWatched = false;
        _time = _time.AddSeconds(5);
        return _written;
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
        var backup = Backup();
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
        Restore(backup);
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
            Damage(Dolphin);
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

    /// <summary>The launcher is stopped at each step of an exchange, or a file can't be written for some time. What is changed afterwards counts all the same.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(null, true)]
    [InlineData(".known")]
    [InlineData(".given")]
    [InlineData(Dolphin)]
    [InlineData(Native)]
    [InlineData("/dolphin/")]
    [InlineData("/data/")]
    public void ExchangeThatFails_NeitherLosesNorUndoesAnything(string? locked, bool isWindows = false)
    {
        foreach (var next in (string[])["", Native, Dolphin])
            for (var step = 1; new NativeMiisTests { _isWindows = isWindows }.FailsAndGoesOn(locked, step, next) && locked is null; step++)
            { }
    }

    private bool FailsAndGoesOn(string? locked, int step, string next)
    {
        Save(Dolphin, Made("Ann", 1), Made("Bea", 2), Made("Cleo", 3), Made("Dora", 4), Made("Fay", 6), Made("Fred", 6)); // two with the same number
        Exchange();
        Save(
            Native,
            Made("Anna", 1),
            Made("Bea", 2),
            Made("Cleo", 3),
            Made("Dora", 4),
            Made("Fay", 6),
            Made("Freddy", 6),
            Made("Mira", 7, native: true)
        );
        Save(Dolphin, Made("Ann", 1), Made("Beatrice", 2), null, Made("Dora", 4), Made("Fay", 6), Made("Fred", 6), Made("Ed", 5));
        Exchange(locked, locked is null ? step : int.MaxValue);
        var isRefused = _isRefused;
        if (locked is not null)
        {
            Assert.True(isRefused);
            Exchange(locked);
            Assert.Equal(0, Exchange(locked)); // not again at every start
        }

        string[] expected = ["Anna", "Beatrice", "Dora", "Ed", "Fay", "Freddy", "Mira"];
        if (next.Length > 0 && !_files.File.Exists(next))
            next = ""; // it has no name, and before a game is started the launcher gives it that
        if (next == Native)
        {
            Rename(Native, "Anna", "Annabel");
            Rename(Native, "Mira", "Mia");
            Rename(Native, "Dora", "Dorothy");
            Rename(Native, "Freddy", "Frederick");
            expected = ["Annabel", "Beatrice", "Dorothy", "Ed", "Fay", "Frederick", "Mia"];
        }
        else if (next == Dolphin)
        {
            Rename(Dolphin, "Ann", "Annie"); // when the native version's isn't there yet, it was changed in both
            Rename(Dolphin, "Anna", "Annie");
            Rename(Dolphin, "Beatrice", "Bee");
            Rename(Dolphin, "Fay", "Faye");
            expected = ["Annie", "Bee", "Dora", "Ed", "Faye", "Freddy", Rename(Dolphin, "Mira", "Mia") ? "Mia" : "Mira"];
        }
        Exchange();
        Assert.Equal(expected, Names(Dolphin).Select(name => name.Split(' ')[1]).Order());
        Assert.Equal(Names(Dolphin), Names(Native));
        Assert.Equal(0, Exchange());
        return isRefused;
    }

    /// <summary>On Windows, when the launcher was stopped while it swapped a list: the old one is the backup by then, and the new one is still beside it.</summary>
    [Fact]
    public void ListWithoutAName_GetsItFromTheLauncher_AndUntilThenNothingCountsAsErased()
    {
        Save(Dolphin, Made("Ann", 1), Made("Bea", 2));
        Exchange();
        TakeNameAway(Dolphin, Made("Annie", 1), Made("Bea", 2), Made("Cleo", 3));
        Exchange();
        Assert.Equal(["0 Annie", "1 Bea", "2 Cleo"], Names(Dolphin));
        Assert.Equal(["0 Annie", "1 Bea", "2 Cleo"], Names(Native));

        // It can't get the name now, and a game makes another list
        TakeNameAway(Dolphin, Made("Dora", 4));
        Exchange(locked: Dolphin);
        Save(Dolphin, Made("Ed", 5));
        Exchange();
        Assert.Equal(["0 Ed", "1 Annie", "2 Bea", "3 Cleo"], Names(Dolphin));

        // The list was deleted, and what is beside it is a leftover from before the last exchange
        TakeNameAway(Dolphin, Made("Fay", 6));
        _files.File.SetLastWriteTimeUtc(Dolphin + ".tmp", DateTime.UnixEpoch);
        Exchange();
        Assert.Equal(["0 Ed", "1 Annie", "2 Bea", "3 Cleo"], Names(Dolphin));

        // The native version's has no name either, and it is the only one that is left
        TakeNameAway(Native, Made("Ed", 5), Made("Annie", 1), Made("Bea", 2), Made("Cleo", 3));
        _files.File.Delete(Dolphin);
        _files.File.Delete(Dolphin + ".tmp");
        _startLauncher().BringBack();
        Assert.Equal(["0 Ed", "1 Annie", "2 Bea", "3 Cleo"], Names(Dolphin));

        // Dolphin is open already. My Miis finds the list, and a game that didn't makes another one
        TakeNameAway(Dolphin, Made("Ed", 5), Made("Gus", 7));
        _processes.GetProcessIds("Dolphin").Returns([42]);
        Assert.False(_startLauncher().BringBack());
        Assert.Equal(["0 Ed", "1 Gus"], Names(Dolphin));
        Save(Dolphin, Made("Hal", 8));
        _processes.GetProcessIds("Dolphin").Returns([]);
        Exchange();
        Assert.Equal(["0 Hal", "1 Ed", "2 Annie", "3 Bea", "4 Cleo"], Names(Dolphin));
    }

    /// <summary>My Miis was stopped while it saved, and there is no native version. When Dolphin is open, its game may have found no list and make another one.</summary>
    [Theory]
    [InlineData("nothing")]
    [InlineData("Dolphin")]
    public void ListWithoutAName_GetsItWithoutANativeVersionToo(string program)
    {
        var known = Path.ChangeExtension(Dolphin, ".known");
        Save(Dolphin, Made("Ann", 1));
        _files.File.WriteAllBytes(known, new byte[32]); // of another computer with this folder, which has a native version
        TakeNameAway(Dolphin, Made("Ann", 1), Made("Bea", 2));
        _processes.GetProcessIds(program).Returns([42]);

        Assert.True(new MiiRepositoryServiceService(_files, _dolphin, _miis).Exists());
        Assert.Equal(["0 Ann", "1 Bea"], Names(Dolphin));
        Assert.Equal(program == "nothing", _files.File.Exists(known));
        Assert.False(_files.Directory.Exists("/data"));

        // The first start of one: a game that is open in Dolphin and found no list makes another one, so they aren't the same then
        TakeNameAway(Dolphin, Made("Ann", 1), Made("Cleo", 3));
        Exchange();
        Assert.Equal(["0 Ann", "1 Cleo"], Names(Dolphin));
        Assert.Equal(program == "nothing", _files.File.Exists(Native));
        Assert.Equal(program == "nothing", _files.File.Exists(known));
    }

    private void TakeNameAway(string path, params byte[]?[] next)
    {
        Save(path + ".tmp", next);
        _files.File.SetLastWriteTimeUtc(path + ".tmp", DateTime.UtcNow.AddYears(1));
        _files.File.Move(path, path + ".bak", true);
    }

    /// <summary>Launchers up to 1.12 only copied Dolphin's list. When that one is damaged now, their copy is all there is.</summary>
    [Fact]
    public void CopyOfAnOlderLauncher_IsKept_WhenDolphinsListIsDamaged()
    {
        Save(Native, Made("Ann", 1), Made("Bea", 2));
        Save(Dolphin, Made("Ann", 1), Made("Bea", 2));
        Damage(Dolphin);
        _miis.BringBack();
        Save(Dolphin, Made("Cleo", 3)); // the game made a new one
        Exchange();
        Assert.Equal(["0 Cleo", "1 Ann", "2 Bea"], Names(Dolphin));
        Assert.Equal(["0 Cleo", "1 Ann", "2 Bea"], Names(Native));
    }

    [Fact]
    public void MiiChangedBack_IsNotTakenForTheOldOne()
    {
        Save(Dolphin, Made("Ann", 1));
        Exchange();
        foreach (
            var (list, name) in ((string, string)[])
                [(Native, "Anna"), (Dolphin, "Ann"), (Native, "Anna"), (Native, "Ann"), (Dolphin, "Anna")]
        )
        {
            Save(list, Made(name, 1));
            Exchange();
            Assert.Equal(["0 " + name], Names(Dolphin));
            Assert.Equal(["0 " + name], Names(Native));
        }
    }

    /// <summary>From a backup, or from another folder. The native version knows which versions it has had.</summary>
    [Fact]
    public void OlderVersionInAnotherList_DoesNotComeBack_AndAnUnknownOneStaysBesideIt()
    {
        Save(Dolphin, Made("Ann", 1));
        Exchange();
        var first = Backup();
        Save(Dolphin, Made("Annie", 1));
        var second = Backup(); // the launcher hasn't seen that one
        Save(Dolphin, Made("Anna", 1));
        Exchange();

        Restore(first);
        Exchange();
        Assert.Equal(["0 Anna"], Names(Dolphin));
        Assert.Equal(["0 Anna"], Names(Native));

        const string other = "/other/Wii/shared2/menu/FaceLib/RFL_DB.dat";
        Save(other, Made("Ann", 1), Made("Ed", 5));
        _dolphin.WiiFolderPath.Returns("/other/Wii");
        Exchange();
        Assert.Equal(["0 Anna", "1 Ed"], Names(other));

        _dolphin.WiiFolderPath.Returns("/dolphin/Wii");
        Restore(second);
        for (var start = 0; start < 3; start++)
        {
            Exchange();
            Assert.Equal(["0 Annie", "1 Anna", "2 Ed"], Names(Dolphin)); // nobody can tell which one is the newer
            Assert.Equal(["0 Annie", "1 Anna", "2 Ed"], Names(Native));
        }
        Assert.Equal(0, Exchange());
    }

    private Dictionary<string, byte[]> Backup() =>
        _files.Directory.GetFiles("/dolphin", "*", SearchOption.AllDirectories).ToDictionary(file => file, _files.File.ReadAllBytes);

    private void Restore(Dictionary<string, byte[]> backup)
    {
        _files.Directory.Delete("/dolphin", true);
        foreach (var (file, bytes) in backup)
        {
            _files.Directory.CreateDirectory(_files.Path.GetDirectoryName(file)!);
            _files.File.WriteAllBytes(file, bytes);
            _files.File.SetLastWriteTimeUtc(file, _time = _time.AddSeconds(5));
        }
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

        // A third one, without a native version, looks before it starts Dolphin; and the game makes a new list
        var thirdData = Substitute.For<IApplicationDataLocation>();
        thirdData.DirectoryPath.Returns("/data3");
        Damage(Dolphin);
        new NativeMiis(_files, thirdData, _dolphin, _processes, NullLogger<NativeMiis>.Instance).BringBack();
        Save(Dolphin, Made("Dora", 4));
        _miis.Exchange();
        Assert.Equal(["0 Dora", "1 Cleo"], Names(Dolphin));
        Assert.Equal(["0 Dora", "1 Cleo"], Names(Native));
    }

    /// <summary>A game starts after this, so nothing may get out of it, whatever it is.</summary>
    [Fact]
    public void AFaultThatNobodyThoughtOf_KeepsNoGameFromStarting()
    {
        Save(Dolphin, Made("Ann", 1));
        _miis.Exchange();
        Save(Native, Made("Anna", 1));

        _processes.GetProcessIds(Arg.Any<string>()).Returns(_ => throw new InvalidOperationException("Nobody thought of this"));
        _miis.Exchange();
        Assert.True(_miis.BringBack());
        _processes.GetProcessIds(Arg.Any<string>()).Returns([]);
        _miis.Exchange();

        Assert.Equal(["0 Anna"], Names(Dolphin));
    }

    /// <summary>The disk is full, a folder is write-protected or the launcher ends, at every single step of an exchange: what was changed or made stays, what was erased is gone.</summary>
    [Theory]
    [MemberData(nameof(BrokenSteps))]
    public void NoChangeIsUndone_WhereverAnExchangeBreaksOff(int step, bool isAlways, string? file)
    {
        Save(Dolphin, Made("Ann", 1), Made("Bea", 2), Made("Cleo", 3), Made("Dora", 4));
        _miis.Exchange();
        _miis.Exchange();
        Save(Native, Made("Anna", 1), Made("Bea", 2), Made("Cleo", 3), Made("Dora", 4), Made("Mira", 7, native: true)); // in the native version
        Save(Dolphin, Made("Ann", 1), Made("Beatrice", 2), null, Made("Dora", 4), Made("Ed", 5)); // in Dolphin

        var writes = 0;
        var isBroken = true;
        _files.Intercept.Event(
            _ =>
            {
                if (++writes == step || isAlways && writes > step)
                    throw new IOException("No space left");
            },
            change =>
                isBroken
                && change.FileSystemType == FileSystemTypes.File
                && (file is null || change.Path?.EndsWith(file) == true || change.OldPath?.EndsWith(file) == true)
        );
        for (var start = 0; start < 3; start++)
        {
            _startLauncher().Exchange();
            _startLauncher().BringBack();
        }

        // Then the player goes on in both, before the next exchange is a whole one
        isBroken = false;
        Change(Native, 4, "Dorothy");
        Change(Dolphin, 2, "Bee");
        Change(Dolphin, 5, null);
        _startLauncher().Exchange();
        if (file == ".known.tmp" && Names(Dolphin).Any(name => name.EndsWith(" Ed"))) // nothing tells that Dolphin's list had him: he comes back, once
        {
            Change(Dolphin, 5, null);
            _startLauncher().Exchange();
        }
        string[] expected = ["Anna", "Bee", "Dorothy", "Mira"];
        Assert.Equal(expected, Names(Dolphin).Select(name => name.Split(' ')[1]).Order());
        Assert.Equal(expected, Names(Native).Select(name => name.Split(' ')[1]).Order());

        // And then there is peace: nothing is written any more
        var now = _files
            .Directory.GetFiles("/", "*", SearchOption.AllDirectories)
            .ToDictionary(path => path, _files.File.GetLastWriteTimeUtc);
        _startLauncher().Exchange();
        _startLauncher().BringBack();
        Assert.Equal(
            now,
            _files.Directory.GetFiles("/", "*", SearchOption.AllDirectories).ToDictionary(path => path, _files.File.GetLastWriteTimeUtc)
        );
    }

    public static TheoryData<int, bool, string?> BrokenSteps()
    {
        var steps = new TheoryData<int, bool, string?>();
        for (var step = 1; step <= 14; step++)
        {
            steps.Add(step, false, null);
            steps.Add(step, true, null);
        }
        foreach (var file in new[] { ".known.tmp", ".given.tmp", ".known", ".given" })
            steps.Add(1, true, file);
        return steps;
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
        Assert.NotEmpty(_files.File.ReadAllBytes(given));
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

    /// <summary>The Mii with this number gets another name, or is erased.</summary>
    private void Change(string path, int number, string? name)
    {
        var list = _files.File.ReadAllBytes(path);
        var id = Made("", number).AsSpan(0x18, 8).ToArray();
        for (var i = 0; i < 100; i++)
            if (list.AsSpan(4 + 74 * i + 0x18, 8).SequenceEqual(id))
                (name is null ? new byte[74] : Made(name, number)).CopyTo(list, 4 + 74 * i);
        BinaryPrimitives.WriteUInt16BigEndian(list.AsSpan(0x1F1DE), Crc.ComputeCrc16Ccitt(list, 0, 0x1F1DE));
        _files.File.WriteAllBytes(path, list);
        _files.File.SetLastWriteTimeUtc(path, _time = _time.AddSeconds(5));
    }

    private DateTime _time = new(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc);

    private void Damage(string path)
    {
        var list = _files.File.ReadAllBytes(path);
        list[100] ^= 1; // its checksum is wrong now
        _files.File.WriteAllBytes(path, list);
        _files.File.SetLastWriteTimeUtc(path, _time = _time.AddSeconds(5));
    }

    /// <summary>As a player does it: everything else in the list stays as it is.</summary>
    /// <returns>Whether that Mii was there.</returns>
    private bool Rename(string path, string from, string to)
    {
        var list = _files.File.ReadAllBytes(path);
        var place = Array.FindIndex(Enumerable.Range(0, 100).ToArray(), i => NameAt(list, i) == from);
        if (place < 0)
            return false;
        Encoding.BigEndianUnicode.GetBytes(to.PadRight(10, '\0')).CopyTo(list, 4 + 74 * place + 2);
        BinaryPrimitives.WriteUInt16BigEndian(list.AsSpan(0x1F1DE), Crc.ComputeCrc16Ccitt(list, 0, 0x1F1DE));
        _files.File.WriteAllBytes(path, list);
        _files.File.SetLastWriteTimeUtc(path, _time = _time.AddSeconds(5));
        return true;
    }

    private static string NameAt(byte[] list, int place) => Encoding.BigEndianUnicode.GetString(list, 4 + 74 * place + 2, 20).TrimEnd('\0');

    /// <summary>Its Miis with their places. The checksum has to be right.</summary>
    private string[] Names(string path)
    {
        var list = _files.File.ReadAllBytes(path);
        Assert.Equal(779_968, list.Length);
        Assert.Equal(Crc.ComputeCrc16Ccitt(list, 0, 0x1F1DE), BinaryPrimitives.ReadUInt16BigEndian(list.AsSpan(0x1F1DE)));
        return Enumerable.Range(0, 100).Where(i => list[4 + 74 * i + 0x18] != 0).Select(i => $"{i} {NameAt(list, i)}").ToArray();
    }

    private static void AssertNothingElseChanged(byte[] before, byte[] after)
    {
        for (var i = 0; i < before.Length; i++)
            if (i is < 4 or >= 4 + 74 * 100 && i is not (0x1F1DE or 0x1F1DF))
                Assert.True(before[i] == after[i], $"byte {i:X} changed");
    }
}
