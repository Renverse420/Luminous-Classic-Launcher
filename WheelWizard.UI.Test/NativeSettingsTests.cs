using System.IO.Abstractions;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NSubstitute.Extensions;
using Testably.Abstractions.Testing;
using WheelWizard.ApplicationData;
using WheelWizard.CustomDistributions;
using WheelWizard.Native;
using WheelWizard.Native.Presentation;
using WheelWizard.Settings;
using WheelWizard.Settings.Views;
using WheelWizard.Shared;
using WheelWizard.Shared.Services;
using WheelWizard.Views.Components;
using WheelWizard.Views.Dialogs;
using WheelWizard.Views.Dialogs.Base;
using WheelWizard.Views.Shell;
using WheelWizard.Views.Shell.Navigation;
using static WheelWizard.Shared.OperationError;
using static WheelWizard.Shared.OperationResult;

namespace WheelWizard.UI.Test;

/// <summary>
/// NVIDIA DLSS, the native version's frame rate and the pack's save in Settings > Packs. The native version's service is a stand-in: only Windows and
/// macOS have the real one, and most computers no such card.
/// </summary>
public class NativeSettingsTests
{
    [AvaloniaTheory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    [InlineData(false, true, true)] // a portable launcher on another computer: it can be switched off there, too
    public async Task Switch_IsOnlyThere_ForWhoCanUseIt(bool hasCard, bool isOn, bool isShown)
    {
        await using var launcher = new Launcher(hasCard, isOn);
        launcher.Open<OtherSettings>();
        Assert.Equal(isShown, launcher.Switch is not null);
        Assert.Equal(isShown && isOn, launcher.Switch?.IsChecked == true);
        Assert.Equal(isShown && !hasCard, launcher.Texts().Any(text => text.StartsWith("No NVIDIA RTX card was found")));
        Assert.Empty(PageReach.FindUnreachable(launcher.Window));
        Assert.Empty(PageReach.FindHiddenScrollBars(launcher.Window));

        launcher.Open<AppInfo>();
        Assert.Equal(isShown, launcher.Texts().Contains("Native builds: NVIDIA DLSS"));
        Assert.Empty(PageReach.FindUnreachable(launcher.Window));
    }

    [AvaloniaFact]
    public async Task SwitchingOn_SaysWhatHappens_AndDownloadsOnlyAfterAYes()
    {
        await using var launcher = new Launcher(hasCard: true);
        launcher.Open<OtherSettings>();

        launcher.Switch!.IsChecked = true;
        var question = await launcher.WaitForAsync<YesNoWindow>();
        var text = question.FindControl<SelectableTextBlock>("ExtraTextBlock")!.Text!;
        // From whom, how much, who may say yes, and what the game's own settings do
        Assert.All(
            ["NVIDIA's files", "66 MB", "adult", "F10", "turn it off", "Resolution setting does nothing"],
            part => Assert.Contains(part, text)
        );
        Assert.All(["Frame generation is off", "RTX 40 or 50", "60 Hz"], part => Assert.Contains(part, text));
        Assert.Equal(NvidiaDlssRelease.Pinned.LicenseUrl, question.FindControl<ActionButton>("LinkButton")!.Tag);
        Assert.True(question.FindControl<ActionButton>("LinkButton")!.IsVisible);
        Click(question.FindControl<ActionButton>("NoButton")!);

        Assert.True(await UiTestWait.UntilAsync(() => launcher.Switch is { IsChecked: false }));
        await launcher.Native.DidNotReceiveWithAnyArgs().GetDlssFilesAsync(default!);
        Assert.False(launcher.IsOn);

        await launcher.SwitchOnAsync();
        Assert.True(await UiTestWait.UntilAsync(() => launcher.IsOn));
        Assert.True(await UiTestWait.UntilAsync(() => launcher.Switch is { IsChecked: true }));
        await launcher.Native.ReceivedWithAnyArgs(1).GetDlssFilesAsync(default!);
    }

    [AvaloniaTheory]
    [InlineData("dolphin", "dolphin", true)] // as for everybody who has picked nothing
    [InlineData("native", "dolphin", false)]
    [InlineData("dolphin", "native", false)]
    public async Task WhoPlaysInDolphin_HearsThatDlssIsNotThere(string luminous, string classic, bool isTold)
    {
        await using var launcher = new Launcher(hasCard: true);
        var settings = launcher.Get<ISettingsManager>();
        settings.LUMINOUS_PLAY_WITH.Set(luminous, skipSave: true);
        settings.CLASSIC_PLAY_WITH.Set(classic, skipSave: true);
        launcher.Open<OtherSettings>();
        Assert.DoesNotContain(launcher.Texts(), text => text.Contains("Play starts Dolphin now"));

        launcher.Switch!.IsChecked = true;
        var question = await launcher.WaitForAsync<YesNoWindow>();
        Assert.Equal(isTold, question.FindControl<SelectableTextBlock>("ExtraTextBlock")!.Text!.Contains("Play starts Dolphin now"));
        Click(question.FindControl<ActionButton>("YesButton")!);

        // Afterwards it stands next to the switch, until Play starts a native version
        Assert.True(await UiTestWait.UntilAsync(() => launcher.Switch is { IsChecked: true } && !launcher.Window.Modals.HasModals));
        Assert.Equal(isTold, launcher.Texts().Any(text => text.Contains("Play starts Dolphin now")));
        settings.LUMINOUS_PLAY_WITH.Set("native", skipSave: true);
        launcher.Open<OtherSettings>();
        Assert.DoesNotContain(launcher.Texts(), text => text.Contains("Play starts Dolphin now"));
    }

    [AvaloniaFact]
    public async Task FailedDownload_LeavesDlssOff()
    {
        await using var launcher = new Launcher(hasCard: true);
        launcher.Native.Configure().GetDlssFilesAsync(default!).ReturnsForAnyArgs(Fail("Download interrupted."));
        launcher.Open<OtherSettings>();
        await launcher.SwitchOnAsync();

        var message = await launcher.WaitForAsync<MessageBoxWindow>();
        Assert.Contains("Download interrupted.", launcher.Texts(message));
        Assert.True(await UiTestWait.UntilAsync(() => launcher.Switch is { IsChecked: false }));
        Assert.False(launcher.IsOn);
    }

    [AvaloniaFact]
    public async Task CancelledDownload_LeavesDlssOff_WithoutAnError()
    {
        await using var launcher = new Launcher(hasCard: true);
        launcher
            .Native.Configure()
            .GetDlssFilesAsync(default!)
            .ReturnsForAnyArgs(async call =>
            {
                var operation = call.Arg<DistributionOperation>();
                operation.Report(new(Message: "Downloading nvngx_dlss.dll from NVIDIA", CanCancel: true));
                await Task.Delay(Timeout.Infinite, operation.CancellationToken).ContinueWith(_ => { }, TaskScheduler.Default);
                return (OperationResult)Fail("Distribution download was cancelled.");
            });
        launcher.Open<OtherSettings>();
        await launcher.SwitchOnAsync();
        var progress = await launcher.WaitForAsync<ProgressWindow>();
        var cancel = progress.FindControl<ActionButton>("CancelButton")!;
        Assert.True(await UiTestWait.UntilAsync(() => cancel is { IsVisible: true, IsEnabled: true }));
        Click(cancel);

        Assert.True(await UiTestWait.UntilAsync(() => launcher.Switch is { IsChecked: false }));
        Assert.False(launcher.IsOn);
        Assert.IsNotType<MessageBoxWindow>(launcher.Window.Modals.TopModal);
    }

    [AvaloniaFact]
    public async Task SwitchingOff_AsksNothing_ButStaysOnUnderARunningGame()
    {
        await using var launcher = new Launcher(hasCard: true, isOn: true);
        launcher.Native.Configure().RemoveDlssFilesAsync().Returns(Fail("The native version of Luminous Redux is running."));
        launcher.Open<OtherSettings>();
        launcher.Switch!.IsChecked = false;
        var message = await launcher.WaitForAsync<MessageBoxWindow>();
        Assert.True(await UiTestWait.UntilAsync(() => launcher.Switch is { IsChecked: true }));
        Assert.True(launcher.IsOn);
        message.Close();
        Assert.True(await UiTestWait.UntilAsync(() => !launcher.Window.Modals.HasModals));

        launcher.LetFilesBeRemoved();
        launcher.Switch!.IsChecked = false;
        Assert.True(await UiTestWait.UntilAsync(() => !launcher.IsOn && launcher.Switch is { IsChecked: false }));
        Assert.False(launcher.Window.Modals.HasModals);
    }

    [AvaloniaTheory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public async Task FirstBuild_NamesDlss_ToWhoCanUseItAndHasNot(bool hasCard, bool isOn, bool isNamed)
    {
        await using var launcher = new Launcher(hasCard, isOn);
        launcher.Native.DownloadMegabytes.Returns(294);
        launcher.Open<OtherSettings>();
        var building = launcher.Get<INativePresentation>().BuildAsync(Packs.Luminous);
        var question = await launcher.WaitForAsync<YesNoWindow>();
        var text = question.FindControl<SelectableTextBlock>("ExtraTextBlock")!.Text!;
        Assert.Contains("294 MB", text);
        Assert.Equal(isNamed, text.Contains("DLSS"));
        Assert.Equal(isNamed, text.Contains("switch it on in Settings > Packs"));
        Click(question.FindControl<ActionButton>("NoButton")!);
        Assert.False(await building.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeletingTheNativeVersions_NamesNvidiasFiles_WhenTheyAreThere(bool isOn)
    {
        await using var launcher = new Launcher(hasCard: true, isOn);
        launcher.Open<OtherSettings>();
        Assert.Equal(isOn, launcher.Texts().Any(text => text.Contains("NVIDIA's DLSS files and the extracted disc.")));
        Assert.Equal(!isOn, launcher.Texts().Any(text => text.Contains("native builds, WiiCompiled and the extracted disc.")));
    }

    /// <summary>The game's own setting, for each pack whose native version can do it; what was picked in the game stands there, too.</summary>
    [AvaloniaFact]
    public async Task FrameRate_IsSetForEachPack()
    {
        await using var launcher = new Launcher(hasCard: false);
        launcher.Open<OtherSettings>();
        Assert.Null(launcher.FrameRate("Luminous")); // not built

        launcher.Native.GetFrameRate(Packs.Luminous).Returns(NativeFrameRate.OfTheGame);
        launcher.Native.GetFrameRate(Packs.Classic).Returns(144u);
        launcher.Native.SetFrameRate(default!, default).ReturnsForAnyArgs(Ok());
        launcher.Open<OtherSettings>();
        Assert.Equal((2, "Off (60 FPS)"), (launcher.FrameRate("Luminous")!.ItemCount, launcher.FrameRate("Luminous")!.SelectedItem));
        Assert.Equal((3, "144 FPS"), (launcher.FrameRate("Classic")!.ItemCount, launcher.FrameRate("Classic")!.SelectedItem));
        Assert.Empty(PageReach.FindUnreachable(launcher.Window));
        launcher.Native.DidNotReceiveWithAnyArgs().SetFrameRate(default!, default);

        launcher.FrameRate("Luminous")!.SelectedIndex = 1;
        launcher.Native.Received(1).SetFrameRate(Packs.Luminous, NativeFrameRate.OfTheScreen);
        launcher.FrameRate("Classic")!.SelectedIndex = 0;
        launcher.Native.Received(1).SetFrameRate(Packs.Classic, NativeFrameRate.OfTheGame);
        Assert.False(launcher.Window.Modals.HasModals);
    }

    [AvaloniaFact]
    public async Task FrameRateThatCantBeSaved_SaysSo()
    {
        await using var launcher = new Launcher(hasCard: false);
        launcher.Native.GetFrameRate(Packs.Luminous).Returns(NativeFrameRate.OfTheGame);
        launcher.Native.SetFrameRate(default!, default).ReturnsForAnyArgs(Fail("The disk is full."));
        launcher.Open<OtherSettings>();
        launcher.FrameRate("Luminous")!.SelectedIndex = 1;
        Assert.Contains("The disk is full.", launcher.Texts(await launcher.WaitForAsync<MessageBoxWindow>()));
    }

    /// <summary>The betas up to 174 and v5 Beta 62 have four saves to choose from, newer ones have one.</summary>
    [AvaloniaFact]
    public async Task Save_IsOnlyThere_WhereThereIsSomethingToChoose()
    {
        await using var launcher = new Launcher(hasCard: false);
        launcher.Get<ISettingsManager>().LUMINOUS_SAVE_CHOICE.Set(3, skipSave: true);
        launcher.Open<OtherSettings>();
        Assert.Null(launcher.Save("Luminous")); // not installed

        launcher.PutXml(Packs.Luminous, "On", "On+OptSave", "On+CTGPCSave", "On+LumSave");
        launcher.PutXml(Packs.Classic, "On");
        launcher.Open<OtherSettings>();
        Assert.Equal((4, "On+CTGPCSave"), (launcher.Save("Luminous")!.ItemCount, launcher.Save("Luminous")!.SelectedItem));
        Assert.Null(launcher.Save("Classic"));
        Assert.Empty(PageReach.FindUnreachable(launcher.Window));

        launcher.PutXml(Packs.Luminous, "On");
        launcher.Open<OtherSettings>();
        Assert.Null(launcher.Save("Luminous"));
        Assert.Empty(PageReach.FindUnreachable(launcher.Window));
    }

    private static void Click(Button button)
    {
        Assert.True(button.IsEffectivelyEnabled);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private sealed class Launcher : IAsyncDisposable
    {
        private readonly ServiceProvider _services;
        private bool _hasFiles;

        public INativeBuildService Native { get; } = Substitute.For<INativeBuildService>();
        public Layout Window { get; }

        public Launcher(bool hasCard, bool isOn = false)
        {
            var files = new MockFileSystem();
            var directory = files.Path.Combine(files.Path.GetTempPath(), "launcher-ui-native");
            files.Directory.CreateDirectory(directory);
            var location = Substitute.For<IApplicationDataLocation>();
            location.DirectoryPath.Returns(directory);
            var registrations = new ServiceCollection();
            registrations.AddWheelWizardServices(location);
            registrations.AddSingleton<IFileSystem>(files);
            registrations.AddTransient(typeof(IApiCaller<>), typeof(ApplicationCompositionTests.OfflineApiCaller<>));
            registrations.AddSingleton(Native);
            _services = registrations.BuildServiceProvider();
            Get<ISettingsStartupInitializer>().Initialize();
            var settings = Get<ISettingsManager>();
            settings.NAND_ROOT_PATH.Set(directory, skipSave: true);
            settings.LOAD_PATH.Set(directory, skipSave: true);
            settings.ONBOARDING_COMPLETED.Set(true, skipSave: true);
            settings.NATIVE_DLSS.Set(isOn, skipSave: true);

            _hasFiles = isOn;
            Native.IsSupported.Returns(true);
            Native.FolderPath.Returns(files.Path.Combine(directory, "Native"));
            Native.GetStatus(default!).ReturnsForAnyArgs(new NativeBuildStatus(NativeBuildState.NotBuilt, "Not built yet."));
            Native.GetFrameRate(default!).ReturnsForAnyArgs((uint?)null);
            Native.CanUseDlss.Returns(hasCard);
            Native.UsesDlss.Returns(_ => IsOn);
            Native.HasDlssFiles.Returns(_ => _hasFiles);
            Native
                .GetDlssFilesAsync(default!)
                .ReturnsForAnyArgs(_ =>
                {
                    _hasFiles = true;
                    return Ok();
                });
            LetFilesBeRemoved();
            Window = Get<Layout>();
            Window.Show();
        }

        public T Get<T>()
            where T : notnull => _services.GetRequiredService<T>();

        public bool IsOn => Get<ISettingsManager>().NATIVE_DLSS.Value;

        public ToggleCheckBox? Switch =>
            Window.GetVisualDescendants().OfType<ToggleCheckBox>().SingleOrDefault(toggle => toggle.Name == "DlssSwitch");

        public Dropdown? FrameRate(string pack) =>
            Window.GetVisualDescendants().OfType<Dropdown>().SingleOrDefault(dropdown => dropdown.Name == "FrameRate" + pack);

        public Dropdown? Save(string pack) =>
            Window.GetVisualDescendants().OfType<Dropdown>().SingleOrDefault(dropdown => dropdown.Name == "Save" + pack);

        public void PutXml(PackDefinition pack, params string[] choices)
        {
            var file = Get<ICustomDistributionPaths>().GetXmlFilePath(pack);
            var files = Get<IFileSystem>();
            files.Directory.CreateDirectory(files.Path.GetDirectoryName(file)!);
            var lines = string.Concat(choices.Select(choice => $"""<choice name="{choice}"/>"""));
            files.File.WriteAllText(
                file,
                $"""<wiidisc><options><section name="A"><option name="B">{lines}</option></section></options></wiidisc>"""
            );
        }

        public void LetFilesBeRemoved() =>
            Native
                .Configure()
                .RemoveDlssFilesAsync()
                .Returns(_ =>
                {
                    _hasFiles = false;
                    return Ok();
                });

        public void Open<TPage>()
        {
            Get<INavigationService>().NavigateTo<SettingsPage>(typeof(TPage));
            Window.UpdateLayout();
        }

        public async Task SwitchOnAsync()
        {
            Assert.True(await UiTestWait.UntilAsync(() => !Window.Modals.HasModals));
            Switch!.IsChecked = true;
            Click((await WaitForAsync<YesNoWindow>()).FindControl<ActionButton>("YesButton")!);
        }

        public List<string> Texts(Control? place = null) =>
            [
                .. (place ?? Window)
                    .GetVisualDescendants()
                    .OfType<TextBlock>()
                    .Where(text => text.IsEffectivelyVisible)
                    .Select(text => text.Text ?? ""),
            ];

        public async Task<T> WaitForAsync<T>()
            where T : ModalContent
        {
            Assert.True(await UiTestWait.UntilAsync(() => Window.Modals.TopModal is T));
            Window.UpdateLayout();
            return (T)Window.Modals.TopModal!;
        }

        public async ValueTask DisposeAsync()
        {
            Window.Close();
            await _services.DisposeAsync();
        }
    }
}
