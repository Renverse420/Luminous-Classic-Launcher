using System.IO.Abstractions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Testably.Abstractions.Testing;
using WheelWizard.ApplicationData;
using WheelWizard.CustomDistributions;
using WheelWizard.MiiImages.Views;
using WheelWizard.Models.Enums;
using WheelWizard.Settings;
using WheelWizard.Shared.Services;
using WheelWizard.Views;
using WheelWizard.Views.Shell;
using WheelWizard.WiiManagement.GameLicense;
using WheelWizard.WiiManagement.GameLicense.Domain;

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

    /// <summary>macOS draws the menu bar in its own font, which has none of the game's symbols: they were boxes there.</summary>
    [AvaloniaFact]
    public void Profiles_HaveTheirNamesWithoutTheGamesSymbols()
    {
        const MarioKartWiiEnums.Regions region = MarioKartWiiEnums.Regions.Europe;
        var licenses = Substitute.For<IGameLicenseSingletonService>();
        licenses
            .GetRegionLicenses()
            .Returns(
                [
                    new(region, 0, "\uf03cMira\u2461\u246a\u2462", "0000-0000-0001"),
                    new(region, 1, "Zoë ゆい", "0000-0000-0002"),
                    new(region, 2, "", "0000-0000-0003"),
                    new(region, 3, "\uf060", "0000-0000-0004"), // a symbol that is blank in the game
                ]
            );
        licenses.ActiveCurrentFriends.Returns([]);
        licenses.ActiveUser.Returns(
            new LicenseProfile
            {
                FriendCode = "0000-0000-0001",
                Mii = null,
                Vr = 5000,
                Br = 5000,
                RegionId = 0,
                TotalRaceCount = 0,
                TotalWinCount = 0,
            }
        );
        var fileSystem = new MockFileSystem();
        var directory = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "launcher-ui-mac-menu");
        fileSystem.Directory.CreateDirectory(directory);
        var location = Substitute.For<IApplicationDataLocation>();
        location.DirectoryPath.Returns(directory);
        var registrations = new ServiceCollection();
        registrations.AddWheelWizardServices(location);
        registrations.AddSingleton<IFileSystem>(fileSystem);
        registrations.AddSingleton(licenses);
        registrations.AddTransient(typeof(IApiCaller<>), typeof(ApplicationCompositionTests.OfflineApiCaller<>));
        using var services = registrations.BuildServiceProvider();
        services.GetRequiredService<ISettingsStartupInitializer>().Initialize();
        var settings = services.GetRequiredService<ISettingsManager>();
        settings.NAND_ROOT_PATH.Set(directory, skipSave: true);
        settings.LOAD_PATH.Set(directory, skipSave: true);
        settings.GAME_REGION.Set(region, skipSave: true);
        services.GetRequiredService<MiiControlThemes>().Install(Application.Current!.Resources);
        services.GetRequiredService<WindowAppearance>().Install(Application.Current.Resources);

        var window = services.GetRequiredService<Layout>();
        try
        {
            var menu = new NativeMenu();
            typeof(Layout)
                .GetMethod("PopulateMacProfiles", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(window, [menu]);

            Assert.Equal(
                ["(A)Mira1:2 (0000-0000-0001)", "Zoë ゆい (0000-0000-0002)", "Profile 3 (0000-0000-0003)", "Profile 4 (0000-0000-0004)"],
                menu.Items.OfType<NativeMenuItem>().Select(item => item.Header)
            );
        }
        finally
        {
            window.Close();
        }
    }
}
