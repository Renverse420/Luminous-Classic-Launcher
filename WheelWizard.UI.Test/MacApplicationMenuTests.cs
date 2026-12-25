using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using WheelWizard.CustomDistributions;
using WheelWizard.Views;

namespace WheelWizard.UI.Test;

public class MacApplicationMenuTests
{
    [AvaloniaFact]
    public void DeferredStartup_RegistersApplicationMenuBeforeVisualResourcesLoad()
    {
        var app = new App(
            Task.FromResult(PackId.Luminous),
            () => throw new InvalidOperationException("Startup should not run during initialization.")
        );
        app.Initialize();

        Assert.Equal("Luminous & Classic Launcher", app.Name);
        if (!OperatingSystem.IsMacOS())
            return;

        var menu = NativeMenu.GetMenu(app);
        Assert.NotNull(menu);
        Assert.Equal(
            new[] { "About Luminous & Classic Launcher…", "Settings…", "GitHub", "Discord" },
            menu.Items.OfType<NativeMenuItem>().Where(item => item is not NativeMenuItemSeparator).Select(item => item.Header)
        );
    }
}
