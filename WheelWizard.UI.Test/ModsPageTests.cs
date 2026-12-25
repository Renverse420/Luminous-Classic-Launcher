using System.IO.Abstractions;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NSubstitute.Extensions;
using Testably.Abstractions.Testing;
using WheelWizard.ApplicationData;
using WheelWizard.ApplicationData.Placement;
using WheelWizard.CustomDistributions;
using WheelWizard.Mods;
using WheelWizard.Mods.GameBanana;
using WheelWizard.Mods.Presentation;
using WheelWizard.Mods.Views;
using WheelWizard.Settings;
using WheelWizard.Shared;
using WheelWizard.Shared.Downloads;
using WheelWizard.Shared.Services;
using WheelWizard.Views.Components;
using WheelWizard.Views.Dialogs;
using WheelWizard.Views.Dialogs.Base;
using WheelWizard.Views.Shell;
using WheelWizard.Views.Shell.Navigation;

namespace WheelWizard.UI.Test;

public class ModsPageTests
{
    [AvaloniaFact]
    public async Task Switch_PutsTheModIntoMyStuff_AndTakesItOutAgain()
    {
        await using var launcher = new Launcher();
        launcher.AddMod("Paper Karts", ["ma_kart-mr.szs", "Driver.szs"]);
        var page = await launcher.OpenAsync();

        Assert.Empty(launcher.InMyStuff);
        await ClickAsync(Rows(page).Single().GetVisualDescendants().OfType<ToggleCheckBox>().Single(), check: true);
        Assert.True(await UiTestWait.UntilAsync(() => launcher.InMyStuff.Length == 2));
        Assert.Equal(["Driver.szs", "ma_kart-mr.szs"], launcher.InMyStuff);
        Assert.True(await UiTestWait.UntilAsync(() => page.Mods.Single().Row.IsOn));
        Assert.Equal("1 of 1 on for Luminous Redux", page.FindControl<TextBlock>("CountText")!.Text);

        await ClickAsync(Rows(page).Single().GetVisualDescendants().OfType<ToggleCheckBox>().Single(), check: false);
        Assert.True(await UiTestWait.UntilAsync(() => launcher.InMyStuff.Length == 0));
    }

    [AvaloniaFact]
    public async Task EachPack_HasItsOwnMods()
    {
        await using var launcher = new Launcher();
        launcher.AddMod("Paper Karts", ["Driver.szs"], Packs.Luminous.Key);
        var page = await launcher.OpenAsync();
        Assert.True(page.Mods.Single().Row.IsOn);

        var settings = launcher.Get<ISettingsManager>();
        settings.Set(settings.ACTIVE_PACK, Packs.Classic.Key);

        Assert.True(await UiTestWait.UntilAsync(() => !page.Mods.Single().Row.IsOn));
        Assert.Equal("0 of 1 on for CTGP Classic", page.FindControl<TextBlock>("CountText")!.Text);
    }

    [AvaloniaFact]
    public async Task Order_DecidesWhichFileIsUsed_AndThePageSaysSo()
    {
        await using var launcher = new Launcher();
        launcher.AddMod("Lower", ["Driver.szs", "ma_kart-mr.szs"], Packs.Luminous.Key);
        launcher.AddMod("Upper", ["Driver.szs"], Packs.Luminous.Key);
        var page = await launcher.OpenAsync();

        Assert.Equal(["Upper", "Lower"], page.Mods.Select(place => place.Row.Name));
        Assert.Equal(["1 file is taken from Upper, which is further up"], page.Mods[1].Row.Notes.Select(note => note.Text));

        var down = Rows(page)[0].GetVisualDescendants().OfType<ActionButton>().Where(button => button.IsCircular).ElementAt(1);
        down.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        Assert.True(await UiTestWait.UntilAsync(() => page.Mods[0].Row.Name == "Lower"));
        Assert.Empty(page.Mods[0].Row.Notes);
        Assert.Equal("Lower", launcher.ContentOf("Driver.szs"));
    }

    [AvaloniaTheory]
    [InlineData(MyStuffMode.FromPack, null, false)]
    [InlineData(MyStuffMode.Off, "is off in the game", true)]
    [InlineData(MyStuffMode.Ctgp, "from the CTGP folder", true)]
    [InlineData(null, "Start Luminous Redux once", false)]
    public async Task Banner_SaysWhenTheGameWouldNotShowTheMods(MyStuffMode? mode, string? text, bool canTurnOn)
    {
        await using var launcher = new Launcher();
        launcher.Setting.Read(Arg.Any<PackDefinition>()).Returns(mode);
        launcher.AddMod("Paper Karts", ["Driver.szs"], Packs.Luminous.Key);
        var page = await launcher.OpenAsync();

        Assert.Equal(text is not null, page.FindControl<Control>("SettingBanner")!.IsVisible);
        Assert.Contains(text ?? "", page.FindControl<TextBlock>("SettingText")!.Text);
        var turnOn = page.FindControl<ActionButton>("TurnOnButton")!;
        Assert.Equal(canTurnOn, turnOn.IsVisible);
        if (!canTurnOn)
            return;

        launcher
            .Setting.TurnOn(Packs.Luminous)
            .Returns(_ =>
            {
                launcher.Setting.Read(Arg.Any<PackDefinition>()).Returns(MyStuffMode.FromPack);
                return OperationResult.Ok();
            });
        turnOn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.True(await UiTestWait.UntilAsync(() => !page.FindControl<Control>("SettingBanner")!.IsVisible));
        launcher.Prompts.Received(1).Tell("My Stuff is on in Luminous Redux");
    }

    [AvaloniaFact]
    public async Task GameBanana_AddsAModFromItsDetails()
    {
        await using var launcher = new Launcher();
        var page = await launcher.OpenAsync();
        Assert.True(page.FindControl<Control>("EmptyInstalledView")!.IsVisible);
        page.FindControl<SegmentedControl>("Tabs")!.SelectedIndex = 1;
        Assert.True(await UiTestWait.UntilAsync(() => page.Online.Count == 1));
        Assert.False(page.Online[0].IsAdded);

        var details = await launcher.OpenDetailsAsync(page);
        Assert.Equal(
            [
                (true, "Characters and karts · 1\u00A0file\n1 file is left out: My Stuff can't use it"),
                (false, "Only tracks, and the packs have their own."),
                (false, "GameBanana's virus scan found something in it"),
                (true, "What it brings shows after the download."),
            ],
            details.Downloads.Select(download => (download.CanAdd, download.Verdict))
        );
        // A window's X had an empty bubble over it.
        Assert.Null(
            ToolTip.GetTip(details.GetVisualDescendants().OfType<ActionButton>().Single(button => button.Classes.Contains("ModalClose")))
        );
        launcher.UpdateLayout();
        Click(details.GetVisualDescendants().OfType<ActionButton>().First(button => button.DataContext == details.Downloads[0]));

        Assert.True(await UiTestWait.UntilAsync(() => details.Downloads[0].ButtonText == "Added"));
        Assert.False(details.Downloads[0].CanAdd);
        launcher.Prompts.Received(1).Tell("Paper Karts is on for Luminous Redux");
        Assert.Equal(["Driver.szs"], launcher.InMyStuff);
        Assert.True(await UiTestWait.UntilAsync(() => page.Mods.Count == 1 && page.Online[0].IsAdded));
        Assert.True(page.Mods[0].Row.IsOn);

        // Opened again, it knows the download.
        details.Close();
        Assert.False((await launcher.OpenDetailsAsync(page)).Downloads[0].CanAdd);
    }

    [AvaloniaFact]
    public async Task Versions_AreChosenBeforeAModIsAdded()
    {
        await using var launcher = new Launcher();
        launcher
            .Installer.UnpackAsync(default!, default!)
            .ReturnsForAnyArgs(_ =>
                launcher.Unpack("Copper", [("Copper", ["Driver.szs"]), ("Silver", ["Driver.szs"]), ("Music", ["n_Circuit32_n.brstm"])])
            );
        await launcher.OpenAsync();
        var actions = launcher.Get<ModActions>();

        // Closing the question leaves nothing behind.
        var adding = actions.AddLocalAsync("/copper.zip");
        (await launcher.WaitForAsync<ModVersionsWindow>()).Close();
        await adding.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(launcher.Library.Mods);
        Assert.Empty(launcher.Files.Directory.GetDirectories(launcher.Library.FolderPath));

        adding = actions.AddLocalAsync("/copper.zip");
        var question = await launcher.WaitForAsync<ModVersionsWindow>();
        var toggles = question.GetVisualDescendants().OfType<ToggleCheckBox>().ToList();
        Assert.Equal([true, false, true], toggles.Select(toggle => toggle.IsChecked == true));
        toggles[1].IsChecked = true;
        // The same file can't come from both.
        Assert.Equal([false, true, true], toggles.Select(toggle => toggle.IsChecked == true));
        toggles[1].IsChecked = toggles[2].IsChecked = false;
        var use = question.FindControl<ActionButton>("UseButton")!;
        Assert.False(use.IsEnabled);
        toggles[1].IsChecked = true;
        Click(use);

        await adding.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(["Driver.szs"], launcher.InMyStuff);
        Assert.Equal("Silver", launcher.ContentOf("Driver.szs"));
    }

    [AvaloniaFact]
    public async Task Search_AsksOnceTypingStops_AndFailuresCanBeTriedAgain()
    {
        await using var launcher = new Launcher();
        var page = await launcher.OpenAsync();
        page.FindControl<SegmentedControl>("Tabs")!.SelectedIndex = 1;
        Assert.True(await UiTestWait.UntilAsync(() => page.Online.Count == 1));
        launcher.GameBanana.ClearReceivedCalls();
        launcher
            .GameBanana.FindAsync("paper", ModOrder.Newest, 1)
            .Returns(Task.FromResult<OperationResult<OnlineModList>>(new OperationError { Message = "offline" }));

        var search = page.FindControl<InputField>("SearchField")!;
        foreach (var typed in new[] { "p", "pa", "paper" })
            search.Text = typed;

        var retry = page.FindControl<ActionButton>("RetryButton")!;
        Assert.True(await UiTestWait.UntilAsync(() => page.FindControl<Control>("OnlineMessage")!.IsVisible));
        Assert.True(retry.IsVisible);
        // Long enough for a search that was not stopped to come as well
        await Task.Delay(700);
        await launcher.GameBanana.Received(1).FindAsync(Arg.Any<string>(), Arg.Any<ModOrder>(), Arg.Any<int>());

        launcher
            .GameBanana.FindAsync("paper", ModOrder.Newest, 1)
            .Returns(Task.FromResult<OperationResult<OnlineModList>>(new OnlineModList([], false)));
        Click(retry);
        Assert.True(await UiTestWait.UntilAsync(() => !retry.IsVisible));
        Assert.Equal("No mods found", page.FindControl<EmptyPageInfo>("OnlineMessageInfo")!.Title);
    }

    [AvaloniaFact]
    public async Task Delete_AsksFirst()
    {
        await using var launcher = new Launcher();
        var mod = launcher.AddMod("Paper Karts", ["Driver.szs"], Packs.Luminous.Key);
        var page = await launcher.OpenAsync();
        launcher.Get<IModPlacer>().Place(Packs.Luminous);
        Assert.Equal(["Driver.szs"], launcher.InMyStuff);

        foreach (var isSure in new[] { false, true })
        {
            var deleting = launcher.Get<ModActions>().DeleteAsync(mod);
            var question = await launcher.WaitForAsync<YesNoWindow>();
            Click(question.FindControl<ActionButton>(isSure ? "YesButton" : "NoButton")!);
            await deleting.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(isSure ? 0 : 1, launcher.InMyStuff.Length);
        }

        Assert.True(await UiTestWait.UntilAsync(() => page.Mods.Count == 0));
        Assert.False(launcher.Files.Directory.Exists(launcher.Library.GetFolderPath(mod)));
        Assert.True(page.FindControl<Control>("EmptyInstalledView")!.IsVisible);
    }

    [AvaloniaFact]
    public async Task QuickChanges_DoNotUndoEachOther()
    {
        await using var launcher = new Launcher();
        var mod = launcher.Unpack("Copper", [("Copper", ["Driver.szs"]), ("Silver", ["Driver.szs"])]).Value;
        launcher.Library.Add(mod);
        await launcher.OpenAsync();
        var actions = launcher.Get<ModActions>();

        // Each from a click on the row as it was at first: the page only shows a change once the files are in place.
        await actions.SwitchAsync(mod, Packs.Luminous, true);
        await actions.SwitchAsync(mod, Packs.Classic, true);
        var choosing = actions.ChooseVersionAsync(mod);
        var question = await launcher.WaitForAsync<ModVersionsWindow>();
        question.GetVisualDescendants().OfType<ToggleCheckBox>().ElementAt(1).IsChecked = true;
        Click(question.FindControl<ActionButton>("UseButton")!);
        await choosing.WaitAsync(TimeSpan.FromSeconds(5));
        await actions.SwitchAsync(mod, Packs.Classic, false);

        var now = launcher.Library.Mods.Single();
        Assert.Equal([Packs.Luminous.Key], now.OnFor);
        Assert.Equal("Silver", now.Parts.Single(part => part.Chosen).Name);
        Assert.Equal("Silver", launcher.ContentOf("Driver.szs"));
    }

    [AvaloniaFact]
    public async Task Switch_ShowsTheOtherPack_AlsoRightAfterAClick()
    {
        await using var launcher = new Launcher();
        launcher.AddMod("Paper Karts", ["Driver.szs"]);
        var page = await launcher.OpenAsync();
        var toggle = Rows(page).Single().GetVisualDescendants().OfType<ToggleCheckBox>().Single();

        // What a click does to the switch itself, at once. The rest is still on its way when the player changes the pack.
        toggle.SetCurrentValue(ToggleCheckBox.IsCheckedProperty, true);
        var settings = launcher.Get<ISettingsManager>();
        settings.Set(settings.ACTIVE_PACK, Packs.Classic.Key);

        Assert.True(await UiTestWait.UntilAsync(() => page.Mods.Single().Row.Pack == Packs.Classic));
        Assert.True(await UiTestWait.UntilAsync(() => toggle.IsChecked == false));
    }

    [AvaloniaFact]
    public async Task Order_CanBeChanged_WhileTheFirstPageLoads()
    {
        await using var launcher = new Launcher();
        var newest = new TaskCompletionSource<OperationResult<OnlineModList>>();
        launcher.GameBanana.FindAsync(Arg.Any<string?>(), ModOrder.Newest, 1).Returns(newest.Task);
        launcher
            .GameBanana.FindAsync(Arg.Any<string?>(), ModOrder.MostDownloaded, 1)
            .Returns(Task.FromResult<OperationResult<OnlineModList>>(new OnlineModList([new(8, "Classic Karts", "Pip", null, 0)], false)));
        var page = await launcher.OpenAsync();
        page.FindControl<SegmentedControl>("Tabs")!.SelectedIndex = 1;

        page.FindControl<Dropdown>("OrderDropdown")!.SelectedIndex = (int)ModOrder.MostDownloaded;
        Assert.True(await UiTestWait.UntilAsync(() => page.Online.Count == 1));
        newest.SetResult(new OnlineModList([new(7, "Paper Karts", "Mira", null, 3)], false));
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);

        Assert.Equal(["Classic Karts"], page.Online.Select(card => card.Name));
    }

    [AvaloniaFact]
    public async Task Add_WorksOnce_AndNothingUnexpectedClosesTheLauncher()
    {
        await using var launcher = new Launcher();
        var installing = new TaskCompletionSource<OperationResult<InstalledMod>>();
        launcher.GameBanana.Configure().InstallAsync(default!, default!, default, default).ReturnsForAnyArgs(installing.Task);
        var page = await launcher.OpenAsync();
        page.FindControl<SegmentedControl>("Tabs")!.SelectedIndex = 1;
        Assert.True(await UiTestWait.UntilAsync(() => page.Online.Count == 1));
        var details = await launcher.OpenDetailsAsync(page);

        Click(details.GetVisualDescendants().OfType<ActionButton>().First(button => button.DataContext == details.Downloads[0]));
        Assert.False(details.Downloads[0].CanAdd);

        installing.SetException(new InvalidOperationException("Something nobody thought of"));
        var message = await launcher.WaitForAsync<MessageBoxWindow>();
        Assert.False(details.Downloads[0].CanAdd);
        message.Close();
        Assert.True(await UiTestWait.UntilAsync(() => details.Downloads[0].CanAdd));
        Assert.Empty(launcher.Library.Mods);
    }

    [AvaloniaFact]
    public async Task WhatCountsForBothPacks_ChangesBothFolders()
    {
        await using var launcher = new Launcher();
        var mod = launcher.AddMod("Paper Karts", ["Driver.szs"], Packs.Luminous.Key, Packs.Classic.Key);
        await launcher.OpenAsync();
        var actions = launcher.Get<ModActions>();

        await actions.MoveAsync(mod, 0);
        Assert.Equal([1, 1], Packs.All.Select(pack => launcher.FilesIn(pack).Length));

        var deleting = actions.DeleteAsync(mod);
        Click((await launcher.WaitForAsync<YesNoWindow>()).FindControl<ActionButton>("YesButton")!);
        await deleting.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal([0, 0], Packs.All.Select(pack => launcher.FilesIn(pack).Length));
    }

    [AvaloniaFact]
    public async Task OpenGame_KeepsItsFiles_AndItsSettings()
    {
        await using var launcher = new Launcher();
        launcher.AddMod("Paper Karts", ["Driver.szs"]);
        launcher.Game.IsGameRunning.Returns(true);
        var page = await launcher.OpenAsync();

        await ClickAsync(Rows(page).Single().GetVisualDescendants().OfType<ToggleCheckBox>().Single(), check: true);
        Assert.True(await UiTestWait.UntilAsync(() => page.Mods.Single().Row.IsOn));
        launcher.Prompts.Received(1).Tell("The game is open, so this works from its next start", true);
        Assert.Empty(launcher.InMyStuff);

        launcher.Get<ModActions>().TurnOnInGame();
        launcher.Prompts.Received(1).Tell("Close the game first, then try again", true);
        launcher.Setting.DidNotReceiveWithAnyArgs().TurnOn(default!);
    }

    [AvaloniaFact]
    public async Task Cancelled_AtTheLastMoment_LeavesNothingBehind()
    {
        await using var launcher = new Launcher();
        await launcher.OpenAsync();
        var unpacked = new TaskCompletionSource<OperationResult<InstalledMod>>();
        launcher.Installer.UnpackAsync(default!, default!).ReturnsForAnyArgs(unpacked.Task);

        var adding = launcher.Get<ModActions>().AddLocalAsync("/copper.zip");
        Click((await launcher.WaitForAsync<ProgressWindow>()).FindControl<ActionButton>("CancelButton")!);
        unpacked.SetResult(launcher.Unpack("Copper", [("Copper", ["Driver.szs"])]));
        await adding.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Empty(launcher.Library.Mods);
        Assert.Empty(launcher.Files.Directory.GetDirectories(launcher.Library.FolderPath));
    }

    [AvaloniaFact]
    public async Task Switch_GoesBack_WhenTheListCannotBeSaved()
    {
        await using var launcher = new Launcher();
        launcher.AddMod("Paper Karts", ["Driver.szs"]);
        var page = await launcher.OpenAsync();
        var toggle = Rows(page).Single().GetVisualDescendants().OfType<ToggleCheckBox>().Single();
        launcher.Files.Intercept.Event(
            _ => throw new IOException("The drive is gone."),
            change => change.Path?.Contains("mods.json") == true
        );

        await ClickAsync(toggle, check: true);
        (await launcher.WaitForAsync<MessageBoxWindow>()).Close();

        Assert.True(await UiTestWait.UntilAsync(() => toggle.IsChecked == false));
        Assert.Empty(launcher.InMyStuff);
    }

    [AvaloniaFact]
    public async Task UnreadableList_IsLeftAlone()
    {
        await using var launcher = new Launcher();
        launcher.Files.Directory.CreateDirectory(launcher.Library.FolderPath);
        launcher.Files.File.WriteAllText(launcher.ListPath, "not a list");
        var page = await launcher.OpenAsync();
        Assert.True(page.FindControl<Control>("SettingBanner")!.IsVisible);
        Assert.Contains("can't be read", page.FindControl<TextBlock>("SettingText")!.Text);

        launcher.Installer.UnpackAsync(default!, default!).ReturnsForAnyArgs(_ => launcher.Unpack("Copper", [("Copper", ["Driver.szs"])]));
        var adding = launcher.Get<ModActions>().AddLocalAsync("/copper.zip");
        (await launcher.WaitForAsync<MessageBoxWindow>()).Close();
        await adding.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("not a list", launcher.Files.File.ReadAllText(launcher.ListPath));
        Assert.Empty(launcher.Files.Directory.GetDirectories(launcher.Library.FolderPath));
        Assert.Empty(launcher.InMyStuff);
    }

    [AvaloniaFact]
    public async Task NextPage_CanBeAskedForAgain()
    {
        await using var launcher = new Launcher();
        OnlineMod Mod(int id) => new(id, $"Mod {id}", "Mira", null, 0);
        launcher.GameBanana.FindAsync(null, ModOrder.Newest, 1).ReturnsForAnyArgs(Answer(new([Mod(1), Mod(2)], true)));
        launcher
            .GameBanana.FindAsync(Arg.Any<string?>(), Arg.Any<ModOrder>(), 2)
            .Returns(Task.FromResult<OperationResult<OnlineModList>>(new OperationError { Message = "offline" }));
        var page = await launcher.OpenAsync();
        page.FindControl<SegmentedControl>("Tabs")!.SelectedIndex = 1;

        // Two mods don't fill the page, so the next ones are asked for at once.
        var more = page.FindControl<ActionButton>("RetryMoreButton")!;
        Assert.True(await UiTestWait.UntilAsync(() => more.IsVisible));
        Assert.Equal(2, page.Online.Count);
        Assert.False(page.FindControl<Control>("OnlineMessage")!.IsVisible);

        // Mod 2 again: another mod came in between.
        launcher.GameBanana.FindAsync(Arg.Any<string?>(), Arg.Any<ModOrder>(), 2).Returns(Answer(new([Mod(2), Mod(3)], false)));
        Click(more);
        Assert.True(await UiTestWait.UntilAsync(() => page.Online.Count == 3));
        Assert.False(more.IsVisible);

        static Task<OperationResult<OnlineModList>> Answer(OnlineModList list) => Task.FromResult<OperationResult<OnlineModList>>(list);
    }

    private static List<Border> Rows(ModsPage page) =>
        page.GetVisualDescendants().OfType<Border>().Where(border => border.Classes.Contains("ModCard")).ToList();

    private static void Click(Button button)
    {
        Assert.True(button.IsEffectivelyEnabled);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static async Task ClickAsync(ToggleCheckBox toggle, bool check)
    {
        toggle.IsChecked = check;
        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Yield();
    }

    /// <summary>The launcher's own services on a drive in memory. GameBanana, the unpacking and the game's setting are made up.</summary>
    private sealed class Launcher : IAsyncDisposable
    {
        private readonly ServiceProvider _services;
        private Layout? _window;

        public MockFileSystem Files { get; } = new();
        public IGameBananaMods GameBanana { get; } = Substitute.For<IGameBananaMods>();
        public IModInstaller Installer { get; } = Substitute.For<IModInstaller>();
        public IMyStuffSetting Setting { get; } = Substitute.For<IMyStuffSetting>();
        public IModPrompts Prompts { get; } = Substitute.For<IModPrompts>();

        // Not this computer's: a Dolphin that happens to run here would change the outcome.
        public ILauncherPlacement Game { get; } = Substitute.For<ILauncherPlacement>();
        public IModLibrary Library => Get<IModLibrary>();

        public Launcher()
        {
            var directory = Files.Path.Combine(Files.Path.GetTempPath(), "launcher-ui-mods");
            Files.Directory.CreateDirectory(directory);
            var location = Substitute.For<IApplicationDataLocation>();
            location.DirectoryPath.Returns(directory);
            var registrations = new ServiceCollection();
            registrations.AddWheelWizardServices(location);
            registrations.AddSingleton<IFileSystem>(Files);
            registrations.AddTransient(typeof(IApiCaller<>), typeof(ApplicationCompositionTests.OfflineApiCaller<>));
            registrations.AddSingleton(GameBanana);
            registrations.AddSingleton(Installer);
            registrations.AddSingleton(Setting);
            registrations.AddSingleton(Prompts);
            registrations.AddSingleton(Game);
            registrations.AddSingleton(Substitute.For<IModPictures>());
            _services = registrations.BuildServiceProvider();
            Get<ISettingsStartupInitializer>().Initialize();
            var settings = Get<ISettingsManager>();
            settings.NAND_ROOT_PATH.Set(directory, skipSave: true);
            settings.LOAD_PATH.Set(directory, skipSave: true);
            settings.ONBOARDING_COMPLETED.Set(true, skipSave: true);
            Setting.Read(Arg.Any<PackDefinition>()).Returns(MyStuffMode.FromPack);

            foreach (var pack in Packs.All)
            {
                var binaries = Files.Path.Combine(Get<ICustomDistributionPaths>().GetMyStuffFolderPath(pack), "..", "Binaries");
                Files.Directory.CreateDirectory(binaries);
                Files.File.WriteAllText(Files.Path.Combine(binaries, "Version.txt"), "150\nBeta 150");
            }

            OnlineModFile[] downloads =
            [
                new(1, "karts.zip", null, 2_000_000, null, true),
                new(2, "track.zip", null, 2_000_000, null, true),
                new(3, "virus.zip", null, 2_000_000, null, false),
                new(4, "unknown.zip", null, 2_000_000, null, true),
            ];
            GameBanana
                .FindAsync(Arg.Any<string?>(), Arg.Any<ModOrder>(), Arg.Any<int>())
                .Returns(
                    Task.FromResult<OperationResult<OnlineModList>>(new OnlineModList([new(7, "Paper Karts", "Mira", null, 3)], false))
                );
            GameBanana
                .GetAsync(7)
                .Returns(
                    Task.FromResult<OperationResult<OnlineModDetails>>(
                        new OnlineModDetails(7, "Paper Karts", "Mira", "1.0", "Karts of paper.", [], 3, 9, downloads)
                    )
                );
            GameBanana.GetContentAsync(downloads[0]).Returns(ModContent.Read(["Driver.szs", "mr.brres"]));
            GameBanana.GetContentAsync(downloads[1]).Returns(ModContent.Read(["castle_course.szs"]));
            GameBanana.GetContentAsync(downloads[2]).Returns(ModContent.Read(["Driver.szs"]));
            GameBanana.GetContentAsync(downloads[3]).Returns((ModContent?)null);
            GameBanana
                .InstallAsync(default!, default!, default, default)
                .ReturnsForAnyArgs(call => Unpack("Paper Karts", [("Main folder", ["Driver.szs"])], 7, call.ArgAt<OnlineModFile>(1).Id));
        }

        public T Get<T>()
            where T : notnull => _services.GetRequiredService<T>();

        public string ListPath => Files.Path.Combine(Library.FolderPath, "mods.json");

        public string[] InMyStuff => FilesIn(Packs.Luminous);

        public string[] FilesIn(PackDefinition pack)
        {
            var folder = Get<ICustomDistributionPaths>().GetMyStuffFolderPath(pack);
            return Files.Directory.Exists(folder)
                ? [.. Files.Directory.GetFiles(folder).Select(file => Files.Path.GetFileName(file)).Order(StringComparer.OrdinalIgnoreCase)]
                : [];
        }

        public string ContentOf(string name) => Files.File.ReadAllText(Files.Path.Combine(MyStuff, name));

        private string MyStuff => Get<ICustomDistributionPaths>().GetMyStuffFolderPath(Packs.Luminous);

        public InstalledMod AddMod(string name, string[] names, params string[] on)
        {
            var mod = Unpack(name, [(name, names)]).Value with { OnFor = on };
            Assert.True(Library.Add(mod).IsSuccess);
            return mod;
        }

        /// <summary>What <see cref="IModInstaller"/> would have made: files that say which part they are from.</summary>
        public OperationResult<InstalledMod> Unpack(
            string name,
            (string Name, string[] Files)[] parts,
            int? id = null,
            int? download = null
        )
        {
            var mod = new InstalledMod
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = name,
                GameBananaId = id,
                GameBananaFile = download,
                Parts = [.. parts.Select((part, index) => new InstalledModPart($"{index}", part.Name, part.Name != "Silver", part.Files))],
            };
            foreach (var part in mod.Parts)
            {
                var folder = Files.Path.Combine(Library.GetFolderPath(mod), part.Folder);
                Files.Directory.CreateDirectory(folder);
                foreach (var file in part.Files)
                    Files.File.WriteAllText(Files.Path.Combine(folder, file), part.Name);
            }

            return mod;
        }

        public async Task<ModsPage> OpenAsync()
        {
            _window = Get<Layout>();
            _window.Show();
            Get<INavigationService>().NavigateTo<ModsPage>();
            var page = (ModsPage)Get<INavigationService>().CurrentPage!;
            Assert.True(await UiTestWait.UntilAsync(() => page.Mods.Count == Library.Mods.Count && page.IsLoaded));
            // The count is written after the rows, in the same go.
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            Assert.True(await UiTestWait.UntilAsync(() => page.FindControl<Control>("InstalledList")!.IsVisible == Library.Mods.Count > 0));
            _window.UpdateLayout();
            return page;
        }

        public void UpdateLayout() => _window!.UpdateLayout();

        public async Task<ModDetailsWindow> OpenDetailsAsync(ModsPage page)
        {
            UpdateLayout();
            var tile = page.GetVisualDescendants().OfType<Button>().Single(button => button.Classes.Contains("ModTile"));
            // The page can be used again once the last window has faded out.
            Assert.True(await UiTestWait.UntilAsync(() => tile.IsEffectivelyEnabled));
            Click(tile);
            var details = await WaitForAsync<ModDetailsWindow>();
            Assert.True(
                await UiTestWait.UntilAsync(
                    () => details.Downloads.Count == 4 && details.Downloads.All(download => download.Verdict != "Looking inside...")
                )
            );
            return details;
        }

        public async Task<T> WaitForAsync<T>()
            where T : ModalContent
        {
            Assert.True(await UiTestWait.UntilAsync(() => _window!.Modals.TopModal is T));
            UpdateLayout();
            return (T)_window!.Modals.TopModal!;
        }

        public async ValueTask DisposeAsync()
        {
            _window?.Close();
            await _services.DisposeAsync();
        }
    }
}
