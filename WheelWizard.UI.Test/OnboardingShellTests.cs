using System.IO.Abstractions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Testably.Abstractions.Testing;
using WheelWizard.ApplicationData;
using WheelWizard.DiscImages;
using WheelWizard.DolphinInstaller;
using WheelWizard.MiiImages.Views;
using WheelWizard.Onboarding;
using WheelWizard.Onboarding.Views;
using WheelWizard.Settings;
using WheelWizard.Settings.Types;
using WheelWizard.Shared.Desktop.Storage;
using WheelWizard.Shared.Services;
using WheelWizard.Views.Components;
using WheelWizard.Views.Shell;
using WheelWizard.Views.Shell.Navigation;
using WheelWizard.Views.Shell.Views;

namespace WheelWizard.UI.Test;

public class OnboardingShellTests
{
    [AvaloniaFact]
    public async Task DataLocation_ComesFirst_ThenThePackChoice()
    {
        var onboarding = Substitute.For<IOnboardingService>();
        var fileSystem = new MockFileSystem();
        var folder = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "launcher-data");
        fileSystem.Directory.CreateDirectory(folder);
        var location = Substitute.For<IApplicationDataLocation>();
        location.DirectoryPath.Returns(folder);
        var relocation = Substitute.For<IApplicationDataRelocation>();
        var settings = Substitute.For<ISettingsManager>();
        var activePack = new WhWzSetting<string>("ActivePack", "luminous");
        settings.ACTIVE_PACK.Returns(activePack);
        var page = new OnboardingPage(
            onboarding,
            Substitute.For<IManagedDolphinService>(),
            Substitute.For<IFilePickerService>(),
            fileSystem,
            Substitute.For<IDiscImageService>(),
            Substitute.For<INavigationService>(),
            settings,
            location,
            relocation,
            NullLogger<OnboardingPage>.Instance
        );

        using var window = new UiTestWindow { Content = page };
        window.Show();
        Assert.True(page.FindControl<StackPanel>("DataLocationPanel")!.IsVisible);
        Assert.Equal(folder, page.FindControl<SelectableTextBlock>("DataFolderText")!.Text);
        Assert.False(page.FindControl<ActionButton>("BackButton")!.IsVisible);
        AssertStep(1);

        page.FindControl<ActionButton>("DataLocationChangeButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await relocation.Received(1).ChangeAsync(Arg.Any<Action<bool>>());

        page.FindControl<ActionButton>("DataLocationContinueButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.False(page.FindControl<StackPanel>("DataLocationPanel")!.IsVisible);
        var choices = page.FindControl<StackPanel>("ChoicePanel")!;
        Assert.True(choices.IsVisible);
        AssertStep(2);

        // The second tile is CTGP Classic: picking it makes Classic the pack Home starts with.
        choices.Children.OfType<Button>().ElementAt(1).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        settings.Received().Set(activePack, "classic");

        void AssertStep(int number)
        {
            var bars = page.FindControl<Grid>("StepBars")!.Children;
            Assert.Equal($"Step {number} of {bars.Count}", page.FindControl<TextBlock>("StepText")!.Text);
            Assert.Equal(number, bars.Count(bar => bar.Classes.Contains("Reached")));
        }
    }

    [AvaloniaFact]
    public async Task FreshInstall_OpensOnboarding_WithTheRestOfTheAppOutOfReach()
    {
        var fileSystem = new MockFileSystem();
        var directory = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "launcher-ui-onboarding");
        fileSystem.Directory.CreateDirectory(directory);
        var location = Substitute.For<IApplicationDataLocation>();
        location.DirectoryPath.Returns(directory);
        var registrations = new ServiceCollection();
        registrations.AddWheelWizardServices(location);
        registrations.AddSingleton<IFileSystem>(fileSystem);
        registrations.AddTransient(typeof(IApiCaller<>), typeof(ApplicationCompositionTests.OfflineApiCaller<>));
        using var services = registrations.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true }
        );
        services.GetRequiredService<ISettingsStartupInitializer>().Initialize();
        var settings = services.GetRequiredService<ISettingsManager>();
        settings.NAND_ROOT_PATH.Set(directory, skipSave: true);
        settings.LOAD_PATH.Set(directory, skipSave: true);
        services.GetRequiredService<MiiControlThemes>().Install(Application.Current!.Resources);
        services.GetRequiredService<WindowAppearance>().Install(Application.Current.Resources);

        var window = services.GetRequiredService<Layout>();
        try
        {
            window.Show();
            window.UpdateLayout();
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);

            var navigation = services.GetRequiredService<INavigationService>();
            Assert.IsType<OnboardingPage>(navigation.CurrentPage);
            Assert.False(window.FindControl<Grid>("SidebarGrid")!.IsEnabled);
            Assert.Empty(PageReach.FindUnreachable(window));
            Assert.Empty(PageReach.FindHiddenScrollBars(window));

            navigation.NavigateTo<HomePage>();
            Assert.IsType<OnboardingPage>(navigation.CurrentPage);
        }
        finally
        {
            services.GetRequiredService<INavigationService>().IsLocked = false;
            window.Close();
        }
    }
}
