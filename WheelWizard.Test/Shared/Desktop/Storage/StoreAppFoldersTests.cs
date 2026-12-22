using WheelWizard.Shared.Desktop.Storage;

namespace WheelWizard.Test.Shared.Desktop.Storage;

public class StoreAppFoldersTests
{
    private const string Data = @"C:\Users\Player\AppData\Roaming\LuminousClassicLauncher";

    [Fact]
    public void ChoosePath_UsesTheRealPlace_WhenAStoreAppRedirectsIt()
    {
        const string real = @"C:\Users\Player\AppData\Local\Packages\Some.Browser_abc123\LocalCache\Roaming\LuminousClassicLauncher";

        Assert.Equal(real, StoreAppFolders.ChoosePath(Data, @"\\?\" + real));
    }

    [Theory]
    [InlineData(@"\\?\C:\Users\Player\AppData\Roaming\LuminousClassicLauncher")]
    [InlineData(@"\\?\D:\Games\Launcher")]
    [InlineData(@"\\?\UNC\server\share\Launcher")]
    public void ChoosePath_KeepsTheKnownPath_Otherwise(string finalPath) => Assert.Equal(Data, StoreAppFolders.ChoosePath(Data, finalPath));

    [Fact]
    public void GetVisiblePath_KeepsAFolderThatDoesNotExist()
    {
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

        Assert.Equal(missing, StoreAppFolders.GetVisiblePath(missing));
    }
}
