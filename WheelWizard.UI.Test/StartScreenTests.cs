using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Platform;
using WheelWizard.CustomDistributions;
using WheelWizard.Views.Shell.Startup;
using WheelWizard.Views.Themes;

namespace WheelWizard.UI.Test;

public class StartScreenTests
{
    [AvaloniaTheory]
    [InlineData(PackId.Luminous)]
    [InlineData(PackId.Classic)]
    public void ShowsThePack_AndAStatusForSlowWork(PackId pack)
    {
        var window = new SplashWindow(pack);
        window.Show();

        Assert.All(Enum.GetValues<StartLayer>(), layer => Assert.NotNull(window.FindControl<Image>(layer.ToString())!.Source));
        var status = window.FindControl<Border>("StatusBorder")!;
        Assert.False(status.IsVisible);
        window.SetStatus("Moving your packs");
        Assert.True(status.IsVisible);
        window.SetStatus(null);
        Assert.False(status.IsVisible);

        window.Close();
    }

    [AvaloniaFact]
    public void EveryPack_HasItsOwnPictures()
    {
        var pictures =
            from pack in Enum.GetValues<PackId>()
            from layer in Enum.GetValues<StartLayer>()
            select Read(PackPictures.Start(pack, layer));

        Assert.Equal(6, pictures.Distinct().Count());

        static string Read(Uri address)
        {
            using var picture = AssetLoader.Open(address);
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(picture));
        }
    }
}
