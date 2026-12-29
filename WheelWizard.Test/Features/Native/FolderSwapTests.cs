using WheelWizard.Native;
using WheelWizard.Test.Shared;

namespace WheelWizard.Test.Features.Native;

public sealed class FolderSwapTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("folder-swap-").FullName;

    private string Target => Path.Combine(_root, "Luminous");
    private string Fresh => Target + ".new";

    public FolderSwapTests()
    {
        Put("Luminous/game.exe", "old game");
        Put("Luminous/gone.dll", "old");
        Put("Luminous/wii_bootstrap/file.bin", "old");
        Put("Luminous/UserData/Config.toml", "the player's");
        Put("Luminous.new/game.exe", "new game");
        Put("Luminous.new/added.dll", "new");
        Put("Luminous.new/wii_bootstrap/file.bin", "new");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Put(string path, string text)
    {
        var file = Path.Combine([_root, .. path.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    private string[] Files() =>
        [
            .. Directory
                .GetFiles(Target, "*", SearchOption.AllDirectories)
                .Order(StringComparer.Ordinal)
                .Select(file => $"{Path.GetRelativePath(Target, file).Replace('\\', '/')}: {File.ReadAllText(file)}"),
        ];

    [Fact]
    public async Task TheNewFiles_TakeThePlaceOfTheOldOnes_ButNotOfTheSettings()
    {
        Put("Luminous.old/leftover.dll", "from another time");
        await FolderSwap.ReplaceAsync(Target, Fresh, keep: "UserData");
        Assert.Equal(
            ["UserData/Config.toml: the player's", "added.dll: new", "game.exe: new game", "wii_bootstrap/file.bin: new"],
            Files()
        );
        Assert.Empty(Directory.GetFileSystemEntries(Fresh));
        Assert.False(Directory.Exists(Target + ".old"));
    }

    [Fact]
    public async Task WithoutAnOldFolder_ItIsMade()
    {
        var target = Path.Combine(_root, "Classic");
        await FolderSwap.ReplaceAsync(target, Fresh, keep: "UserData");
        Assert.Equal("new game", File.ReadAllText(Path.Combine(target, "game.exe")));
    }

    /// <summary>On Windows a file that another program holds can't be moved: then the old game must be whole, whichever file it is.</summary>
    [WindowsTheory]
    [InlineData("Luminous/gone.dll")]
    [InlineData("Luminous/wii_bootstrap/file.bin")]
    [InlineData("Luminous.new/game.exe")]
    public async Task WhenAFileIsHeld_EverythingStaysAsItWas(string held)
    {
        var before = Files();
        using (File.Open(Path.Combine([_root, .. held.Split('/')]), FileMode.Open, FileAccess.Read, FileShare.Read))
            await Assert.ThrowsAnyAsync<Exception>(() => FolderSwap.ReplaceAsync(Target, Fresh, keep: "UserData"));
        Assert.Equal(before, Files());
        Assert.Equal(3, Directory.GetFiles(Fresh, "*", SearchOption.AllDirectories).Length);

        await FolderSwap.ReplaceAsync(Target, Fresh, keep: "UserData");
        Assert.Contains("game.exe: new game", Files());
    }

    [WindowsFact]
    public async Task WhenAFileIsHeldForAMoment_ItIsTriedAgain()
    {
        var held = File.Open(Path.Combine(Fresh, "game.exe"), FileMode.Open, FileAccess.Read, FileShare.Read);
        var letGo = Task.Delay(400).ContinueWith(_ => held.Dispose());
        await FolderSwap.ReplaceAsync(Target, Fresh, keep: "UserData");
        await letGo;
        Assert.Contains("game.exe: new game", Files());
    }
}
