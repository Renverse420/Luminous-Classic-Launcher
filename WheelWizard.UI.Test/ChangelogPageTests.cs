using System.IO.Abstractions;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Testably.Abstractions.Testing;
using WheelWizard.ApplicationData;
using WheelWizard.Changelog;
using WheelWizard.Changelog.Views;
using WheelWizard.CustomDistributions;
using WheelWizard.Settings;
using WheelWizard.Shared;
using WheelWizard.Shared.Services;
using WheelWizard.Views.Components;
using WheelWizard.Views.Shell;
using WheelWizard.Views.Shell.Controls;
using WheelWizard.Views.Shell.Navigation;
using WheelWizard.Views.Shell.Views;
using static WheelWizard.Shared.OperationError;
using static WheelWizard.Shared.OperationResult;

namespace WheelWizard.UI.Test;

public class ChangelogPageTests
{
    private const string Luminous = "Beta 154\n- More free memory\n\nBeta 153\n- Boxes\n- Bombs\n\nBeta 152\n- Fixed\n";
    private const string Classic = "v5 Beta 42\n- More free memory\n\nv5 Beta 41\n- Boxes\n";

    [AvaloniaFact]
    public async Task Page_ShowsTheSelectedPacksList()
    {
        await using var launcher = new Launcher();
        launcher.Install(Packs.Luminous, "Beta 154", Luminous);
        launcher.Install(Packs.Classic, "v5 Beta 42", Classic);
        var page = await launcher.OpenAsync();

        Assert.Equal(["Beta 154", "Beta 153", "Beta 152"], page.Betas.Select(beta => beta.Name));
        Assert.Equal(["Boxes", "Bombs"], page.Betas[1].Changes.Select(change => change.Text));
        Assert.Equal("Luminous Redux · Beta 154 installed", page.FindControl<TextBlock>("PackText")!.Text);
        Assert.Contains("More free memory", ShownTexts(page));
        Assert.Equal(["Installed"], ShownMarks(page));

        var settings = launcher.Get<ISettingsManager>();
        settings.Set(settings.ACTIVE_PACK, Packs.Classic.Key);

        Assert.True(await UiTestWait.UntilAsync(() => page.Betas.Count == 2));
        Assert.Equal(["v5 Beta 42", "v5 Beta 41"], page.Betas.Select(beta => beta.Name));
        Assert.Equal("CTGP Classic · v5 Beta 42 installed", page.FindControl<TextBlock>("PackText")!.Text);
    }

    [AvaloniaFact]
    public async Task NewerBetas_ComeOnTop_AndAreMarked()
    {
        await using var launcher = new Launcher();
        launcher.Install(Packs.Luminous, "Beta 152", "Beta 152\n- Fixed\n");
        launcher.Publish(Packs.Luminous, 154, Luminous);
        var page = await launcher.OpenAsync();

        Assert.True(await UiTestWait.UntilAsync(() => page.Betas.Count == 3));
        launcher.UpdateLayout();
        Assert.Equal(["Beta 154", "Beta 153", "Beta 152"], page.Betas.Select(beta => beta.Name));
        Assert.Equal([(true, false), (true, false), (false, true)], page.Betas.Select(beta => (beta.IsNew, beta.IsInstalled)));
        Assert.Equal(["Not installed yet", "Not installed yet", "Installed"], ShownMarks(page));
    }

    [AvaloniaFact]
    public async Task WithoutThePack_TheListComesFromTheInternet_WhenThereIsOne()
    {
        await using var launcher = new Launcher();
        launcher.GoOffline();
        var page = await launcher.OpenAsync();
        var problem = page.FindControl<Control>("ProblemView")!;

        Assert.True(await UiTestWait.UntilAsync(() => problem.IsVisible));
        Assert.Empty(page.Betas);
        Assert.False(page.FindControl<Control>("LoadingSpinner")!.IsVisible);
        Assert.Equal("Luminous Redux isn't installed yet", page.FindControl<TextBlock>("PackText")!.Text);

        launcher.Publish(Packs.Luminous, 154, Luminous);
        problem.GetVisualDescendants().OfType<ActionButton>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        Assert.True(await UiTestWait.UntilAsync(() => page.Betas.Count == 3 && !problem.IsVisible));
        launcher.UpdateLayout();
        Assert.Empty(ShownMarks(page));
    }

    [AvaloniaFact]
    public async Task Page_HasAButtonInTheSidebar_AndALinkOnHome()
    {
        await using var launcher = new Launcher();
        var window = launcher.Show();
        var navigation = launcher.Get<INavigationService>();
        var sidebar = window.FindControl<StackPanel>("SidePanelButtons")!.Children.OfType<SidebarRadioButton>().ToList();
        var button = sidebar.Single(one => one.PageType == typeof(ChangelogPage));
        Assert.Equal("Changelog", button.Text);

        Assert.True(await UiTestWait.UntilAsync(() => navigation.CurrentPage is HomePage { IsLoaded: true }));
        ((HomePage)navigation.CurrentPage!).FindControl<Button>("WhatsNewButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        Assert.True(await UiTestWait.UntilAsync(() => navigation.CurrentPage is ChangelogPage));
        Assert.True(button.IsChecked);
    }

    [AvaloniaFact]
    public async Task LongList_CanBeReadToItsEnd()
    {
        await using var launcher = new Launcher();
        var many = string.Concat(Enumerable.Range(1, 150).Reverse().Select(beta => $"Beta {beta}\n- One\n- Two\n- Three\n"));
        launcher.Install(Packs.Luminous, "Beta 150", many);
        var page = await launcher.OpenAsync();

        Assert.True(await UiTestWait.UntilAsync(() => page.Betas.Count == 150));
        launcher.UpdateLayout();
        var list = page.FindControl<ScrollViewer>("BetaList")!;
        Assert.True(list.Extent.Height > list.Viewport.Height * 10);
        Assert.Empty(PageReach.FindUnreachable(launcher.Show()));
        Assert.Empty(PageReach.FindHiddenScrollBars(launcher.Show()));

        // The mouse wheel, over the cards
        var window = launcher.Show();
        window.MouseWheel(list.TranslatePoint(new(list.Bounds.Width / 2, list.Bounds.Height / 2), window)!.Value, new Vector(0, -2));
        Assert.True(await UiTestWait.UntilAsync(() => list.Offset.Y > 0));

        list.ScrollToEnd();
        launcher.UpdateLayout();
        var last = page.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "Beta 1");
        Assert.True(last.TranslatePoint(new(0, last.Bounds.Height), list)!.Value.Y < list.Bounds.Height);
    }

    private static IEnumerable<string?> ShownTexts(Control page) =>
        page.GetVisualDescendants().OfType<TextBlock>().Where(text => text.IsEffectivelyVisible).Select(text => text.Text);

    private static IEnumerable<string?> ShownMarks(Control page) =>
        page.GetVisualDescendants().OfType<StatusBadge>().Where(badge => badge.IsEffectivelyVisible).Select(badge => badge.Text);

    /// <summary>The launcher's window with made-up packs, and a releases page of its own.</summary>
    private sealed class Launcher : IAsyncDisposable, IRemoteZip
    {
        private readonly ServiceProvider _services;
        private readonly MockFileSystem _files = new();
        private readonly IPackReleaseService _releases = Substitute.For<IPackReleaseService>();
        private readonly Dictionary<string, string> _lists = [];
        private Layout? _window;

        public Launcher()
        {
            var directory = _files.Path.Combine(_files.Path.GetTempPath(), "launcher-ui-changelog");
            _files.Directory.CreateDirectory(directory);
            var location = Substitute.For<IApplicationDataLocation>();
            location.DirectoryPath.Returns(directory);
            var registrations = new ServiceCollection();
            registrations.AddWheelWizardServices(location);
            registrations.AddSingleton<IFileSystem>(_files);
            registrations.AddTransient(typeof(IApiCaller<>), typeof(ApplicationCompositionTests.OfflineApiCaller<>));
            registrations.AddSingleton(_releases);
            registrations.AddSingleton<IRemoteZip>(this);
            _services = registrations.BuildServiceProvider();
            Get<ISettingsStartupInitializer>().Initialize();
            var settings = Get<ISettingsManager>();
            settings.NAND_ROOT_PATH.Set(directory, skipSave: true);
            settings.LOAD_PATH.Set(directory, skipSave: true);
            settings.ONBOARDING_COMPLETED.Set(true, skipSave: true);
            Answer(Packs.Luminous, Ok<IReadOnlyList<PackRelease>>([]));
            Answer(Packs.Classic, Ok<IReadOnlyList<PackRelease>>([]));
        }

        public T Get<T>()
            where T : notnull => _services.GetRequiredService<T>();

        public void Install(PackDefinition pack, string beta, string changelog)
        {
            var version = Get<ICustomDistributionPaths>().GetVersionFilePath(pack);
            var folder = _files.Path.GetDirectoryName(version)!;
            _files.Directory.CreateDirectory(folder);
            _files.File.WriteAllText(version, $"{beta.Split(' ')[^1]}\n{beta}");
            _files.File.WriteAllText(_files.Path.Combine(folder, "Changelog.txt"), changelog);
        }

        public void Publish(PackDefinition pack, int beta, string changelog)
        {
            var zip = new PackReleaseAsset($"{pack.Key}-{beta}.zip", "https://github.test/pack.zip", 1_000_000, null);
            _lists[zip.Name] = changelog;
            Answer(pack, Ok<IReadOnlyList<PackRelease>>([new(beta, "tag", zip, [])]));
        }

        public void GoOffline() => Answer(Packs.Luminous, Fail("offline"));

        private void Answer(PackDefinition pack, OperationResult<IReadOnlyList<PackRelease>> answer) =>
            _releases.GetReleasesAsync(pack, Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(answer));

        public Task<OperationResult<byte[]?>> ReadFileAsync(PackReleaseAsset zip, string name, CancellationToken cancellationToken) =>
            Task.FromResult(Ok<byte[]?>(Encoding.UTF8.GetBytes(_lists[zip.Name])));

        public Layout Show()
        {
            if (_window is null)
            {
                _window = Get<Layout>();
                _window.Show();
            }
            return _window;
        }

        public async Task<ChangelogPage> OpenAsync()
        {
            Show();
            Get<INavigationService>().NavigateTo<ChangelogPage>();
            var page = (ChangelogPage)Get<INavigationService>().CurrentPage!;
            var text = page.FindControl<TextBlock>("PackText")!;
            Assert.True(await UiTestWait.UntilAsync(() => page.IsLoaded && !string.IsNullOrEmpty(text.Text)));
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            UpdateLayout();
            return page;
        }

        public void UpdateLayout() => _window!.UpdateLayout();

        public async ValueTask DisposeAsync()
        {
            _window?.Close();
            await _services.DisposeAsync();
        }
    }
}
