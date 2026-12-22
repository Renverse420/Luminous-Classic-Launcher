using WheelWizard.Shared.Desktop.Storage;

namespace WheelWizard.Test.Shared.Desktop.Storage;

public class RedirectedFoldersTests
{
    private const string Data = @"C:\Users\Player\AppData\Roaming\LuminousClassicLauncher";

    [Fact]
    public void OrderPaths_PutsStoreAppStorageFirst()
    {
        const string real = @"C:\Users\Player\AppData\Local\Packages\Some.Browser_abc123\LocalCache\Roaming\LuminousClassicLauncher";

        Assert.Equal([real, Data], RedirectedFolders.OrderPaths(Data, @"\\?\" + real));
    }

    [Theory]
    [InlineData(@"\\?\D:\Games\Launcher", @"D:\Games\Launcher")] // a link
    [InlineData(@"\\?\C:\VTRoot\Users\Player\Launcher", @"C:\VTRoot\Users\Player\Launcher")] // a sandbox
    [InlineData(@"\\?\UNC\server\share\Launcher", @"\\server\share\Launcher")]
    public void OrderPaths_KeepsTheKnownPathFirst_Otherwise(string finalPath, string second) =>
        Assert.Equal([Data, second], RedirectedFolders.OrderPaths(Data, finalPath));

    [Fact]
    public void OrderPaths_NamesAnOrdinaryFolderOnce() => Assert.Equal([Data], RedirectedFolders.OrderPaths(Data, @"\\?\" + Data));

    [Fact]
    public void GetPaths_KeepsAFolderThatDoesNotExist()
    {
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

        Assert.Equal([missing], RedirectedFolders.GetPaths(missing));
    }
}
