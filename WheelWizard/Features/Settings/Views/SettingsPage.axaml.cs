using Avalonia.Controls;
using Avalonia.Interactivity;
using WheelWizard.Settings;
using WheelWizard.Settings.Views;
using WheelWizard.Shared;
using WheelWizard.Views.Components;
using WheelWizard.Views.DesignTime;
using WheelWizard.Views.Dialogs;
using WheelWizard.Views.Shell.Navigation;

namespace WheelWizard.Settings.Views;

public partial class SettingsPage : UserControl, ILockedSidebarPage
{
    // Reveal the navigation by clipping; keep the settings content stationary during the shell resize.
    public void UpdateLayoutWidth(double availableWidth) => SettingsRoot.Width = availableWidth;

    private IModalFactory Popups { get; }

    private ISettingsManager SettingsService { get; }

    private ISettingsSignalBus SettingsSignalBus { get; }

    private IPageFactory Pages { get; }
    private IDisposable? _settingsSignalSubscription;
    private bool _navigationReady;

    public SettingsPage(
        IModalFactory popups,
        ISettingsManager settingsService,
        ISettingsSignalBus settingsSignalBus,
        IPageFactory pages,
        Type? initialPage = null
    )
    {
        Popups = popups;
        SettingsService = settingsService;
        SettingsSignalBus = settingsSignalBus;
        Pages = pages;
        InitializeComponent();
        VersionInfoSidebar.Content = Pages.Create<SettingsVersionInfo>();

        DevButton.IsVisible = DevelopmentMode.IsEnabled;

        var initialSettingsPage = Pages.Create(initialPage ?? typeof(WhWzSettings));
        SettingsContent.Content = initialSettingsPage;
        SetCheckedSidebarButton(initialSettingsPage);
        _navigationReady = true;
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        _settingsSignalSubscription?.Dispose();
        _settingsSignalSubscription = null;
        base.OnUnloaded(e);
    }

    private void SettingsNavigation_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_navigationReady || SettingsContent is null || SettingPages.SelectedItem is not SegmentOption radioButton)
            return;

        // Settings sub-pages stay in the nested Settings namespace.
        var settingsSubPagesNamespace = typeof(WhWzSettings).Namespace;
        var typeName = $"{settingsSubPagesNamespace}.{radioButton.Tag}";
        var type = Type.GetType(typeName);
        if (type == null || !typeof(UserControl).IsAssignableFrom(type) || SettingsContent.Content?.GetType() == type)
            return;

        SettingsContent.Content = Pages.Create(type);
    }

    private void SetCheckedSidebarButton(UserControl settingsPage)
    {
        foreach (var child in SettingPages.Items)
        {
            if (child is not SegmentOption radioButton)
                continue;

            if (radioButton.Tag?.ToString() == settingsPage.GetType().Name)
                SettingPages.SelectedItem = radioButton;
        }
    }

    private void DevButton_OnClick(object? sender, RoutedEventArgs e) => Popups.Create<DevToolWindow>().Show();

    public void HideDevelopmentFeatures()
    {
        DevButton.IsVisible = false;
        if (SettingsContent.Content is AppInfo)
            SettingsContent.Content = Pages.Create<AppInfo>();
    }
}
