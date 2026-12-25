using System.IO.Abstractions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Testably.Abstractions.Testing;
using WheelWizard.ApplicationData;
using WheelWizard.ApplicationData.Placement;
using WheelWizard.Changelog.Views;
using WheelWizard.CustomDistributions;
using WheelWizard.MiiImages.Views;
using WheelWizard.RrRooms.Views;
using WheelWizard.Settings;
using WheelWizard.Settings.Views;
using WheelWizard.Shared.Services;
using WheelWizard.Views.Shell;
using WheelWizard.Views.Shell.Controls;
using WheelWizard.Views.Shell.Navigation;
using WheelWizard.Views.Shell.Views;
using WheelWizard.Views.Themes;
using WheelWizard.WheelWizardData.Views;
using WheelWizard.WiiManagement.MiiManagement.Views;

namespace WheelWizard.UI.Test;

public class PackLookTests
{
    [AvaloniaFact]
    public void BothLooks_DefineTheSameResources()
    {
        var luminous = LoadTheme("LuminousTheme");
        var classic = LoadTheme("ClassicTheme");

        // A key that only one look has would silently show nothing, or the other pack's color, in the other look.
        Assert.NotEmpty(luminous);
        Assert.Equal(luminous.Keys.Select(key => key.ToString()).Order(), classic.Keys.Select(key => key.ToString()).Order());
        Assert.All(luminous.Keys, key => Assert.Equal(luminous[key]!.GetType(), classic[key]!.GetType()));
    }

    [Theory]
    [InlineData(1498, 938, 130)] // comes out a hair above 1498 when it is calculated back
    [InlineData(1120, 700, 96)]
    [InlineData(1400, 875, 120)]
    [InlineData(1680, 1050, 144)]
    public void PictureOfTheOldLook_HasExactlyTheWindowsPixels(int width, int height, int dpi)
    {
        var scaling = dpi / 96d;

        Assert.Equal(new PixelSize(width, height), LookReveal.PictureSize(new(width / scaling, height / scaling), scaling));
    }

    [AvaloniaTheory]
    [InlineData("LuminousTheme")]
    [InlineData("ClassicTheme")]
    public void Texts_AreReadableOnTheirSurfaces(string name)
    {
        var theme = LoadTheme(name);
        foreach (var text in new[] { "TitleTextColor", "BodyTextColor", "MutedTextColor", "AccentColor" })
            Assert.True(Contrast(Solid(text), Solid("PopupSurface")) >= 4.5, $"{text} on a dialog");
        foreach (var fill in new[] { "AccentFill", "AccentPressedFill" })
        {
            // The letters stand in the middle half of a button.
            var stops = ((LinearGradientBrush)theme[fill]!).GradientStops;
            foreach (var place in new[] { 0.25, 0.75 })
                Assert.True(Contrast(Solid("AccentText"), Mix(stops[0].Color, stops[^1].Color, place)) >= 4.5, $"AccentText on {fill}");
        }
        foreach (var fill in new[] { "ToggleFill", "ToggleHoverFill" })
            Assert.True(Contrast(Solid("ToggleMark"), Solid(fill)) >= 3, $"ToggleMark on {fill}");

        Color Solid(string key) => ((ISolidColorBrush)theme[key]!).Color;
        static Color Mix(Color a, Color b, double part) =>
            Color.FromRgb((byte)(a.R + (b.R - a.R) * part), (byte)(a.G + (b.G - a.G) * part), (byte)(a.B + (b.B - a.B) * part));
        static double Contrast(Color a, Color b)
        {
            var (first, second) = (Luminance(a) + 0.05, Luminance(b) + 0.05);
            return Math.Max(first, second) / Math.Min(first, second);
        }
        static double Luminance(Color color) => 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
        static double Linear(byte value) => value <= 10 ? value / 255d / 12.92 : Math.Pow((value / 255d + 0.055) / 1.055, 2.4);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClickingAPackTile_ChangesTheWholeLook(bool animations)
    {
        using var shell = await TestShell.OpenAsync(settings => settings.ENABLE_ANIMATIONS.Set(animations, skipSave: true));
        var (window, settings) = (shell.Window, shell.Settings);
        shell.Navigation.NavigateTo<SettingsPage>();
        window.UpdateLayout();
        Assert.Equal(PackThemes.Luminous, window.ActualThemeVariant);
        var panel = window.FindControl<Border>("ContentPanel")!;
        var luminousPanel = Assert.IsAssignableFrom<ISolidColorBrush>(panel.Background).Color;
        var tiles = window.FindControl<PackSwitch>("PackToggle")!;
        var cover = window.FindControl<LookReveal>("LookReveal")!;

        Click(tiles.TileOf(Packs.Get(PackId.Classic)));
        Assert.Equal("classic", settings.ACTIVE_PACK.Get());
        Assert.Equal(PackThemes.Classic, window.ActualThemeVariant);
        Assert.NotEqual(luminousPanel, Assert.IsAssignableFrom<ISolidColorBrush>(panel.Background).Color);
        // The old look covers the window only while the new one spreads over it.
        Assert.Equal(animations, cover.IsVisible);
        Assert.True(await UiTestWait.UntilAsync(() => !cover.IsVisible));

        // Each tile keeps its own pack's look, whichever pack is selected.
        foreach (var tile in tiles.Items.OfType<PackTile>())
            Assert.All(tile.GetVisualDescendants().OfType<PackPicture>(), picture => Assert.Equal(tile.Look, picture.ActualThemeVariant));

        Click(tiles.TileOf(Packs.Get(PackId.Luminous)));
        Assert.Equal(PackThemes.Luminous, window.ActualThemeVariant);
        Assert.Equal(luminousPanel, Assert.IsAssignableFrom<ISolidColorBrush>(panel.Background).Color);
        Assert.True(await UiTestWait.UntilAsync(() => !cover.IsVisible));

        void Click(Control tile)
        {
            var middle = tile.TranslatePoint(new Rect(tile.Bounds.Size).Center, window)!.Value;
            window.MouseDown(middle, MouseButton.Left);
            window.MouseUp(middle, MouseButton.Left);
            window.UpdateLayout();
        }
    }

    [AvaloniaFact]
    public async Task TheOldLook_DoesNotComeBack_WhenTheNewOneHasSpread()
    {
        using var shell = await TestShell.OpenAsync(settings => settings.ENABLE_ANIMATIONS.Set(true, skipSave: true));
        var cover = shell.Window.FindControl<LookReveal>("LookReveal")!;
        foreach (var pack in new[] { "classic", "luminous" })
        {
            var (farthest, ended, coveredAgain) = (0d, false, false);
            cover.PropertyChanged += Watch;
            shell.Settings.ACTIVE_PACK.Set(pack, skipSave: true);
            Assert.True(cover.IsVisible);
            Assert.Equal(0, cover.Uncovered);
            Assert.True(await UiTestWait.UntilAsync(() => !cover.IsVisible));
            cover.PropertyChanged -= Watch;
            Assert.True(ended);
            Assert.False(coveredAgain);

            void Watch(object? sender, AvaloniaPropertyChangedEventArgs change)
            {
                if (change.Property != LookReveal.ProgressProperty || !cover.IsVisible)
                    return;
                farthest = Math.Max(farthest, cover.Progress);
                // The animation lets go of its value while the old look's picture is still there.
                ended |= cover.Progress < farthest;
                coveredAgain |= ended && cover.Uncovered < farthest;
            }
        }
    }

    [AvaloniaFact]
    public async Task TheLauncher_StartsInTheLookOfTheSelectedPack()
    {
        using var shell = await TestShell.OpenAsync(settings => settings.ACTIVE_PACK.Set("classic", skipSave: true));
        Assert.Equal(PackThemes.Classic, shell.Window.ActualThemeVariant);
        Assert.Equal(PackId.Classic, shell.Window.FindControl<PackSwitch>("PackToggle")!.SelectedPack?.Id);
    }

    [AvaloniaTheory]
    [InlineData("luminous")]
    [InlineData("classic")]
    public async Task EveryPage_StaysInReach_WithTheSidebarFolded(string pack)
    {
        using var shell = await TestShell.OpenAsync(settings =>
        {
            settings.ACTIVE_PACK.Set(pack, skipSave: true);
            settings.ENABLE_ANIMATIONS.Set(false, skipSave: true);
        });
        var window = shell.Window;
        var toggle = window.FindControl<Button>("SidebarToggle")!;
        var line = window.FindControl<Border>("SidebarLine")!;
        Assert.Equal(0, line.TranslatePoint(default, window)!.Value.Y);
        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        window.UpdateLayout();
        Assert.Equal(64, window.SidebarWidth);
        // Folded, the sidebar is narrower than the window's title: its edge stays clear of the letters.
        Assert.Equal(30, line.TranslatePoint(default, window)!.Value.Y);

        // A new launcher shows its sign under the small buttons, and takes room from the pages' ones
        window.FindControl<Control>("VersionTagBorder")!.IsVisible = true;
        window.FindControl<Control>("VersionUpdateIcon")!.IsVisible = true;

        Type[] pages =
        [
            typeof(HomePage),
            typeof(FriendsPage),
            typeof(RoomsPage),
            typeof(MiiListPage),
            typeof(UserProfilePage),
            typeof(ChangelogPage),
        ];
        foreach (var page in pages)
        {
            shell.Navigation.NavigateTo(page);
            Assert.Empty(PageReach.FindUnreachable(window));
            Assert.Empty(PageReach.FindHiddenScrollBars(window));
        }
        Type[] tabs = [typeof(WhWzSettings), typeof(VideoSettings), typeof(AppearanceSettings), typeof(OtherSettings), typeof(AppInfo)];
        foreach (var tab in tabs)
        {
            shell.Navigation.NavigateTo<SettingsPage>(tab);
            Assert.Empty(PageReach.FindUnreachable(window));
            Assert.Empty(PageReach.FindHiddenScrollBars(window));
        }
    }

    [AvaloniaTheory]
    [InlineData(null, false, true)]
    [InlineData("/stick/launcher", false, false)]
    [InlineData("/stick/launcher", true, true)]
    public async Task Settings_OfferAnotherDataFolder_OnlyWhereItDoesNotBreakAPortableLauncher(
        string? portableFolder,
        bool customData,
        bool offered
    )
    {
        var placement = Substitute.For<ILauncherPlacement>();
        placement.CanMakePortable.Returns(portableFolder is null);
        placement.CanInstall.Returns(portableFolder is not null);
        using var shell = await TestShell.OpenAsync(_ => { }, portableFolder, customData, placement);
        shell.Navigation.NavigateTo<SettingsPage>(typeof(WhWzSettings));
        shell.Window.UpdateLayout();
        var page = Assert.Single(shell.Window.GetVisualDescendants().OfType<WhWzSettings>());

        Assert.Equal(offered, page.FindControl<Control>("AppDataLocationRow")!.IsVisible);
        Assert.Equal(portableFolder is not null, page.FindControl<Control>("PortableOpenButton")!.IsVisible);
        Assert.Equal(portableFolder is not null, page.FindControl<Control>("InstallButton")!.IsVisible);
        Assert.Equal(portableFolder is null, page.FindControl<Control>("MakePortableButton")!.IsVisible);
        Assert.Equal(
            portableFolder is not null && !customData,
            page.FindControl<SelectableTextBlock>("PortableStatusText")!.Text!.StartsWith("Everything is in /stick/launcher.")
        );
        Assert.Empty(PageReach.FindUnreachable(shell.Window));
    }

    [AvaloniaTheory]
    [InlineData(null, false, true)]
    [InlineData(null, true, false)]
    [InlineData("/stick/launcher", true, true)]
    public async Task Settings_ResetTheDataFolder_ButNotTheOneOfAnInstalledLauncher(string? portableFolder, bool placed, bool canReset)
    {
        var placement = Substitute.For<ILauncherPlacement>();
        placement.IsPlaced.Returns(placed);
        using var shell = await TestShell.OpenAsync(_ => { }, portableFolder, customData: true, placement);
        shell.Navigation.NavigateTo<SettingsPage>(typeof(WhWzSettings));
        shell.Window.UpdateLayout();
        var page = Assert.Single(shell.Window.GetVisualDescendants().OfType<WhWzSettings>());

        Assert.Equal(canReset, page.FindControl<Control>("AppDataLocationResetButton")!.IsEnabled);
        Assert.Equal(canReset, page.FindControl<Control>("AppDataLocationStatus")!.IsVisible);
    }

    private static ResourceDictionary LoadTheme(string name) =>
        Assert.IsType<ResourceDictionary>(AvaloniaXamlLoader.Load(new Uri($"avares://WheelWizard/Views/Themes/{name}.axaml")));

    /// <summary>The real main window of a launcher that is set up, without a network.</summary>
    private sealed class TestShell : IDisposable
    {
        private readonly ServiceProvider _services;

        public Layout Window { get; }
        public ISettingsManager Settings { get; }
        public INavigationService Navigation { get; }

        private TestShell(Action<ISettingsManager> prepare, string? portableFolder, bool customData, ILauncherPlacement? placement)
        {
            var fileSystem = new MockFileSystem();
            var directory = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "launcher-ui-look");
            fileSystem.Directory.CreateDirectory(directory);
            var location = Substitute.For<IApplicationDataLocation>();
            location.DirectoryPath.Returns(directory);
            location.PortableFolderPath.Returns(portableFolder);
            location.IsCustom.Returns(customData);
            var registrations = new ServiceCollection();
            registrations.AddWheelWizardServices(location);
            registrations.AddSingleton<IFileSystem>(fileSystem);
            if (placement is not null)
                registrations.AddSingleton(placement);
            registrations.AddTransient(typeof(IApiCaller<>), typeof(ApplicationCompositionTests.OfflineApiCaller<>));
            _services = registrations.BuildServiceProvider();
            _services.GetRequiredService<ISettingsStartupInitializer>().Initialize();
            Settings = _services.GetRequiredService<ISettingsManager>();
            Settings.NAND_ROOT_PATH.Set(directory, skipSave: true);
            Settings.LOAD_PATH.Set(directory, skipSave: true);
            Settings.ONBOARDING_COMPLETED.Set(true, skipSave: true);
            prepare(Settings);
            _services.GetRequiredService<PackAppearance>().Install(Application.Current!);
            _services.GetRequiredService<MiiControlThemes>().Install(Application.Current!.Resources);
            _services.GetRequiredService<WindowAppearance>().Install(Application.Current.Resources);
            Navigation = _services.GetRequiredService<INavigationService>();
            Window = _services.GetRequiredService<Layout>();
        }

        public static async Task<TestShell> OpenAsync(
            Action<ISettingsManager> prepare,
            string? portableFolder = null,
            bool customData = false,
            ILauncherPlacement? placement = null
        )
        {
            var shell = new TestShell(prepare, portableFolder, customData, placement);
            shell.Window.Show();
            shell.Window.UpdateLayout();
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            return shell;
        }

        public void Dispose()
        {
            Window.Close();
            _services.Dispose();
            Application.Current!.RequestedThemeVariant = PackThemes.Luminous;
        }
    }
}
