using WheelWizard.Native;
using WheelWizard.Test.Shared;

namespace WheelWizard.Test.Features.Native;

public sealed class FolderSwapTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("folder-swap-").FullName;

    private string Target => Path.Combine(_root, "Luminous");
    private string Fresh => Target + ".new";

    private const string Marker = "build.json";

    // The names in a real build: the marker comes before most of the others in the alphabet
    private static readonly string[] OldGame =
    [
        "SDL3.dll: old",
        "UserData/Config.toml: the player's",
        "build.json: old",
        "game.exe: old",
        "gone.dll: old",
        "wii_bootstrap/file.bin: old",
    ];
    private static readonly string[] NewGame =
    [
        "SDL3.dll: new",
        "UserData/Config.toml: the player's",
        "added.dll: new",
        "build.json: new",
        "game.exe: new",
        "wii_bootstrap/file.bin: new",
    ];

    public FolderSwapTests()
    {
        foreach (var file in OldGame.Select(line => line.Split(": ")))
            Put("Luminous/" + file[0], file[1]);
        foreach (var file in NewGame.Select(line => line.Split(": ")).Where(file => !file[0].StartsWith("UserData")))
            Put("Luminous.new/" + file[0], file[1]);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Put(string path, string text)
    {
        var file = Path.Combine([_root, .. path.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    private string At(string path) => Path.Combine([_root, .. path.Split('/')]);

    private string[] Files() =>
        [
            .. Directory
                .GetFiles(Target, "*", SearchOption.AllDirectories)
                .Select(file => $"{Path.GetRelativePath(Target, file).Replace('\\', '/')}: {File.ReadAllText(file)}")
                .Order(StringComparer.Ordinal),
        ];

    private IEnumerable<string?> Folders() => Directory.GetDirectories(_root).Select(Path.GetFileName).Order(StringComparer.Ordinal);

    private Task Replace(int pause = 2) =>
        FolderSwap.ReplaceAsync(Target, Fresh, keep: "UserData", Marker, pause: TimeSpan.FromMilliseconds(pause));

    [Fact]
    public async Task TheNewFiles_TakeThePlaceOfTheOldOnes_ButNotOfTheSettings()
    {
        Put("Luminous.old-20261229000000000/leftover.dll", "from another time");
        await Replace();
        Assert.Equal(NewGame, Files());
        Assert.Empty(Directory.GetFileSystemEntries(Fresh));
        Assert.Equal(["Luminous", "Luminous.new"], Folders());
    }

    [Fact]
    public async Task WithoutAnOldFolder_ItIsMade()
    {
        var target = Path.Combine(_root, "Classic");
        await FolderSwap.ReplaceAsync(target, Fresh, keep: "UserData", Marker);
        Assert.Equal("new", File.ReadAllText(Path.Combine(target, "game.exe")));
    }

    /// <summary>On Windows a file that another program holds can't be moved: then the old game must be whole, whichever file it is.</summary>
    [WindowsTheory]
    [InlineData("Luminous/build.json")]
    [InlineData("Luminous/gone.dll")]
    [InlineData("Luminous/wii_bootstrap/file.bin")]
    [InlineData("Luminous.new/game.exe")]
    [InlineData("Luminous.new/build.json")]
    public async Task WhenAFileIsHeld_EverythingStaysAsItWas(string held)
    {
        using (File.Open(At(held), FileMode.Open, FileAccess.Read, FileShare.Read))
            await Assert.ThrowsAnyAsync<Exception>(() => Replace());
        Assert.Equal(OldGame, Files());
        Assert.Equal(["Luminous", "Luminous.new"], Folders());
        Assert.Equal(5, Directory.GetFiles(Fresh, "*", SearchOption.AllDirectories).Length);

        await Replace();
        Assert.Equal(NewGame, Files());
    }

    [WindowsFact]
    public async Task WhenAFileIsHeldForAMoment_ItIsTriedAgain()
    {
        var held = File.Open(Path.Combine(Fresh, "game.exe"), FileMode.Open, FileAccess.Read, FileShare.Read);
        var letGo = Task.Delay(400).ContinueWith(_ => held.Dispose());
        await FolderSwap.ReplaceAsync(Target, Fresh, keep: "UserData", Marker);
        await letGo;
        Assert.Equal(NewGame, Files());
    }

    /// <summary>
    /// A virus scanner that holds one new file and opens another one as soon as it is in its place: the way in is closed, and then the way back too.
    /// Whatever happens, the folder is never taken for a game while it is half of one. When both let go in time, the new one is in.
    /// </summary>
    [WindowsTheory]
    [InlineData(60, 120, true)]
    [InlineData(120, 60, true)]
    [InlineData(5000, 5000, false)]
    public async Task WhenTwoFilesAreHeld_ItIsOneGameOrTheOther(int holdNew, int holdMoved, bool inTime)
    {
        var stop = new CancellationTokenSource();
        var last = File.Open(Path.Combine(Fresh, "wii_bootstrap", "file.bin"), FileMode.Open, FileAccess.Read, FileShare.Read);
        _ = Task.Delay(holdNew, stop.Token).ContinueWith(_ => last.Dispose());
        var scanner = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    await using var game = File.Open(At("Luminous/game.exe"), FileMode.Open, FileAccess.Read, FileShare.Read);
                    if (await new StreamReader(game).ReadToEndAsync(stop.Token) == "new")
                    {
                        await Task.Delay(holdMoved, stop.Token);
                        return;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException) { }
                await Task.Yield();
            }
        });
        var isReplaced = true;
        try
        {
            await Replace(pause: 15);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            isReplaced = false;
        }
        Assert.Equal(inTime, isReplaced);
        if (File.Exists(At("Luminous/" + Marker))) // so it counts as a game
            Assert.Equal(isReplaced ? NewGame : OldGame, Files());
        await stop.CancelAsync();
        last.Dispose();
        await scanner;

        FolderSwap.Recover(Target, Marker);
        var files = Files();
        if (isReplaced)
            Assert.Equal(NewGame, files);
        else // a new file more doesn't matter
            Assert.Equal(OldGame, files.Where(file => file != "added.dll: new"));
    }

    /// <summary>A virus scanner takes a new file away while another one is held: without it there is no new game, so the old one stays.</summary>
    [WindowsFact]
    public async Task WhenANewFileIsTakenAway_TheOldGameStays()
    {
        using (File.Open(Path.Combine(Fresh, "wii_bootstrap", "file.bin"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var swap = Replace(pause: 15);
            for (var isTaken = false; !isTaken; await Task.Yield())
                foreach (var game in new[] { At("Luminous.new/game.exe"), At("Luminous/game.exe") }) // wherever it is at that moment
                    try
                    {
                        if (isTaken || File.ReadAllText(game) != "new")
                            continue;
                        File.Delete(game);
                        isTaken = true;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            var gone = await Assert.ThrowsAsync<FileNotFoundException>(() => swap);
            Assert.Equal("game.exe is gone. A virus scanner may have taken it away.", gone.Message);
        }
        Assert.Equal(OldGame, Files());
        Assert.Equal(["Luminous", "Luminous.new"], Folders());
    }

    /// <summary>
    /// On a drive that has no place for a file's attributes (exFAT), macOS keeps them in "._name" beside it and moves that one along by itself. So the
    /// swap must not touch it: on this drive it is an ordinary file, and stays where it is.
    /// </summary>
    [MacFact]
    public async Task WhatMacOSKeepsBesideAFile_IsLeftToMacOS()
    {
        Put("Luminous/._build.json", "macOS'");
        Put("Luminous.new/._game.exe", "macOS'");
        await Replace();
        Assert.Equal(NewGame, Files().Where(file => !file.StartsWith("._")));
        Assert.True(File.Exists(At("Luminous.new/._game.exe")));
    }

    // ---------------------------------------------------------------- the launcher was closed in the middle

    private const string Waiting = "Luminous.old-20261229120000000";

    private void MoveTo(string folder, params string[] names)
    {
        Directory.CreateDirectory(At(folder));
        foreach (var name in names)
            if (Directory.Exists(At("Luminous/" + name)))
                Directory.Move(At("Luminous/" + name), At(folder + "/" + name));
            else
                File.Move(At("Luminous/" + name), At(folder + "/" + name));
    }

    [Fact]
    public void ClosedWhileTheOldFilesLeave_TheyComeBack()
    {
        MoveTo(Waiting, "build.json", "SDL3.dll");
        Assert.True(FolderSwap.Recover(Target, Marker));
        Assert.Equal(OldGame, Files());
        Assert.Equal(["Luminous", "Luminous.new"], Folders());
    }

    /// <summary>A file of the old game is held for so long that it can't come back: then no new swap begins, or the old game would wait in two places.</summary>
    [WindowsFact]
    public async Task WhileTheOldGameCannotComeBack_NothingNewBegins()
    {
        MoveTo(Waiting, "build.json", "SDL3.dll", "gone.dll");
        using (File.Open(At(Waiting + "/gone.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.False(FolderSwap.Recover(Target, Marker));
            await Assert.ThrowsAsync<IOException>(() => Replace());
            Assert.Equal(["Luminous", "Luminous.new", Waiting], Folders());
            Assert.False(File.Exists(At("Luminous/" + Marker)));
        }
        Assert.True(FolderSwap.Recover(Target, Marker));
        Assert.Equal(OldGame, Files());
        await Replace();
        Assert.Equal(NewGame, Files());
    }

    [Fact]
    public void ClosedWhileTheNewFilesArrive_TheOldOnesComeBack()
    {
        MoveTo(Waiting, "build.json", "SDL3.dll", "game.exe", "gone.dll", "wii_bootstrap");
        File.Move(At("Luminous.new/game.exe"), At("Luminous/game.exe"));
        Directory.Move(At("Luminous.new/wii_bootstrap"), At("Luminous/wii_bootstrap"));
        FolderSwap.Recover(Target, Marker);
        Assert.Equal(OldGame, Files());
        FolderSwap.Recover(Target, Marker);
        Assert.Equal(OldGame, Files());
    }

    [Fact]
    public async Task ClosedWhenAllNewFilesWereThere_TheyStay()
    {
        MoveTo(Waiting, "build.json", "SDL3.dll", "game.exe", "gone.dll", "wii_bootstrap");
        foreach (var file in NewGame.Select(line => line.Split(": ")[0]).Where(file => !file.StartsWith("UserData")))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(At("Luminous/" + file))!);
            File.Copy(At("Luminous.new/" + file), At("Luminous/" + file));
        }
        FolderSwap.Recover(Target, Marker);
        Assert.Equal(NewGame, Files());
        await Replace(); // and the next one clears up
        Assert.Equal(["Luminous", "Luminous.new"], Folders());
    }

    [Fact]
    public void WhereNothingWaits_NothingHappens()
    {
        FolderSwap.Recover(Target, Marker);
        Assert.Equal(OldGame, Files());
        File.Delete(At("Luminous/build.json"));
        FolderSwap.Recover(Target, Marker);
        FolderSwap.Recover(Path.Combine(_root, "Classic"), Marker);
        FolderSwap.Recover(Path.Combine(_root, "not", "there"), Marker);
        Assert.Equal(["Luminous", "Luminous.new"], Folders());
    }
}
