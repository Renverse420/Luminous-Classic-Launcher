using WheelWizard.Shared.Platform;
using WheelWizard.Views.Shell;

namespace WheelWizard.Test.Views.Shell;

public class FolderOpeningTests
{
    [Fact]
    public void Explain_NamesTheProgramThatIsolatesTheLauncher()
    {
        Assert.Contains("Store app Some.Browser", FolderOpening.Explain(new("Some.Browser", true, [])));
        Assert.Contains("Comodo runs it in a sandbox", FolderOpening.Explain(new("Comodo", false, [])));
        Assert.Contains("Most likely an antivirus or another program", FolderOpening.Explain(new(null, false, [])));
    }

    [Fact]
    public void DescribeForSupport_ListsLibraries_AndLeavesTheUsersNameOut()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var folder = Path.Combine(home, "AppData", "LuminousClassicLauncher");

        var text = FolderOpening.DescribeForSupport(folder, new(null, false, ["hook64.dll (Some Company)"]));

        Assert.Contains("hook64.dll (Some Company)", text);
        Assert.Contains("not recognized", text);
        Assert.DoesNotContain(home, text);
    }
}
