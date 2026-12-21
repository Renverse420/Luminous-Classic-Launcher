using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WheelWizard.AutoUpdating;
using WheelWizard.Branding;
using WheelWizard.CustomDistributions;
using WheelWizard.Localization;
using WheelWizard.MiiImages.Views;
using WheelWizard.Onboarding;
using WheelWizard.Onboarding.Views;
using WheelWizard.RrRooms;
using WheelWizard.RrRooms.Views;
using WheelWizard.Settings;
using WheelWizard.Settings.Types;
using WheelWizard.Settings.Views;
using WheelWizard.Shared.MessageTranslations;
using WheelWizard.Shared.Polling;
using WheelWizard.Views.Components;
using WheelWizard.Views.Dialogs;
using WheelWizard.Views.Shell.Controls;
using WheelWizard.Views.Shell.Navigation;
using WheelWizard.Views.Shell.Views;
using WheelWizard.WheelWizardData;
using WheelWizard.WheelWizardData.Views;
using WheelWizard.WiiManagement.GameLicense;
using WheelWizard.WiiManagement.MiiManagement.Domain.Mii;
using WheelWizard.WiiManagement.MiiManagement.Views;
using WheelWizard.WiiManagement.MiiManagement.Views.Editor;

namespace WheelWizard.Views.Shell;

public partial class Layout : BaseWindow, IPollingListener
{
    private INavigationService Navigation { get; }
    private readonly IAutoUpdaterSingletonService _autoUpdater;

    protected override Control InteractionContent => CompleteGrid;

    public const double WindowHeight = 876;
    public const double WindowWidth = 656;

    // so this is not really "Secret" its just ment to hold out people who are not meant to be testers
    // if you came here to find it, it will be useless to you, you can not actually download or play
    // testing builds since they are behind authentication walls.
    // but have fun with the beta button :)
    private static readonly TimeSpan PageSwapDuration = TimeSpan.FromMilliseconds(250);
    private static readonly IPageTransition RoomsPageTransition = new CompositePageTransition
    {
        PageTransitions =
        [
            new PageSlide { Duration = PageSwapDuration, Orientation = PageSlide.SlideAxis.Horizontal },
            new CrossFade { Duration = PageSwapDuration, FillMode = FillMode.None },
        ],
    };

    private bool _devSuccessStatusIconOverride;
    private IDisposable? _settingsSignalSubscription;
    private readonly TaskCompletionSource _loaded = new();

    private LiveRoomsService LiveRooms { get; }

    private DirectRoomsService DirectRooms { get; }

    private IBrandingSingletonService BrandingService { get; }

    private IGameLicenseSingletonService GameLicenseService { get; }

    private ISettingsManager SettingsService { get; }

    private ISettingsSignalBus SettingsSignalBus { get; }

    private IOnboardingService Onboarding { get; }

    private ICustomDistributionPaths PackPaths { get; }

    public Layout(
        INavigationService navigation,
        LiveRoomsService liveRooms,
        DirectRoomsService directRooms,
        IBrandingSingletonService brandingService,
        IGameLicenseSingletonService gameLicenseService,
        ISettingsManager settingsService,
        ISettingsSignalBus settingsSignalBus,
        IAutoUpdaterSingletonService autoUpdater,
        IOnboardingService onboarding,
        ICustomDistributionPaths packPaths
    )
    {
        Onboarding = onboarding;
        PackPaths = packPaths;
        Navigation = navigation;
        LiveRooms = liveRooms;
        DirectRooms = directRooms;
        BrandingService = brandingService;
        GameLicenseService = gameLicenseService;
        SettingsService = settingsService;
        SettingsSignalBus = settingsSignalBus;
        InitializeComponent();
        CompleteGrid.SizeChanged += (_, e) =>
        {
            if (ContentArea.Content is SettingsPage settingsPage)
                settingsPage.UpdateLayoutWidth(e.NewSize.Width - 64 - ContentArea.Margin.Left - ContentArea.Margin.Right);
        };
        _autoUpdater = autoUpdater;
        _autoUpdater.UpdateAvailable += OnUpdateAvailable;
        UpdateVersionBadge();

        Navigation.PageChanged += Navigation_OnPageChanged;
        foreach (var button in SidePanelButtons.Children.OfType<SidebarRadioButton>())
            button.NavigationRequested += (_, pageType) => NavigateFromSidebar(pageType);
        SidebarCurrentUserProfile.ProfileRequested += (_, _) => NavigateFromSidebar(typeof(UserProfilePage));
        UpdateSidebarProfile();

        ClampSavedWindowScaleToCurrentScreen();
        OnSettingChanged(SettingsService.SAVED_WINDOW_SCALE);
        _settingsSignalSubscription = SettingsSignalBus.Subscribe(OnSettingSignal);

        UpdateMadeByText();
        LocalizationProvider.LanguageChanged += OnLanguageChanged;

        LiveRooms.Subscribe(this);
        DirectRooms.Subscribe(this);
        GameLicenseService.Subscribe(this);
        UpdateOtherSectionVisibility();
        if (SettingsService.SIDEBAR_COLLAPSED.Get())
            _ = SetSidebarCollapsedAsync(true, animate: false);
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        Title = BrandingService.Branding.DisplayName;
        VersionTagText.Text = $"v{BrandingService.Branding.Version}";

        if (Navigation.CurrentPage is { } page)
            Navigation_OnPageChanged(this, page);
        else if (Onboarding.IsRequired)
            Navigation.NavigateTo<OnboardingPage>();
        else
            Navigation.NavigateTo<HomePage>();
        _loaded.TrySetResult();
    }

    public async Task WaitForInitialContentAsync(CancellationToken cancellationToken)
    {
        await _loaded.Task.WaitAsync(cancellationToken);
        LiveRooms.Start();
        DirectRooms.Start();
        var initialPageReady = Navigation.CurrentPage is HomePage home ? home.InitialContentReady : Task.CompletedTask;
        await Task.WhenAll(initialPageReady, LiveRooms.InitialUpdate).WaitAsync(cancellationToken);
        UpdateLayout();
        await Task.WhenAll(
            this.GetVisualDescendants()
                .OfType<BaseMiiImage>()
                .Where(image => image.IsEffectivelyVisible)
                .Select(image => image.WaitUntilLoadedAsync(cancellationToken))
        );
        await Dispatcher.UIThread.InvokeAsync(UpdateLayout, DispatcherPriority.Background, cancellationToken);
    }

    protected override void OnClosed(EventArgs e)
    {
        _autoUpdater.UpdateAvailable -= OnUpdateAvailable;
        Navigation.PageChanged -= Navigation_OnPageChanged;
        DetachLiveSubscriptions();
        _settingsSignalSubscription?.Dispose();
        _settingsSignalSubscription = null;
        LocalizationProvider.LanguageChanged -= OnLanguageChanged;
        base.OnClosed(e);
    }

    private void OnUpdateAvailable(object? sender, EventArgs e) => Dispatcher.UIThread.Post(UpdateVersionBadge);

    private void UpdateVersionBadge()
    {
        var available = _autoUpdater.IsUpdateAvailable;
        VersionTagBorder.Classes.Set("UpdateAvailable", available);
        VersionTagBorder.IsHitTestVisible = available;
        VersionTagBorder.Focusable = available;
        VersionUpdateIcon.IsVisible = available;
    }

    private async void VersionTag_OnClick(object? sender, RoutedEventArgs e) => await _autoUpdater.ShowAvailableUpdateAsync();

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        UpdateMadeByText();
        UpdatePlayerAndRoomCount();
    }

    private void UpdateMadeByText()
    {
        // GPL-3.0: this launcher is Wheel Wizard's code with Luminous Redux and CTGP Classic in place of Retro Rewind.
        MadeBy.Text = "Based on Wheel Wizard\nby Patchzy and WantToBeeMe";
        UpdateDiscordLinks();
    }

    private void OnSettingSignal(SettingChangedSignal signal) => OnSettingChanged(signal.Setting);

    private void OnSettingChanged(Setting setting)
    {
        // Note that this method will also be called whenever the setting changes
        if (setting == SettingsService.WINDOW_SCALE || setting == SettingsService.SAVED_WINDOW_SCALE)
        {
            var scaleFactor = GetUsableWindowScale(SettingsService.WINDOW_SCALE.Value);
            CompleteGrid.Resources["SettingsRowGap"] = 2d / scaleFactor;
            Height = WindowHeight * scaleFactor;
            // Reserve native chrome inside the existing window height, outside content scaling.
            var contentHeight = WindowHeight - 30 / scaleFactor;
            Width = WindowWidth * scaleFactor;
            CompleteGrid.RenderTransform = new ScaleTransform(scaleFactor, scaleFactor);
            var marginXCorrection = ((scaleFactor * WindowWidth) - WindowWidth) / 2f;
            var marginYCorrection = ((scaleFactor * contentHeight) - contentHeight) / 2f;
            CompleteGrid.Margin = new(marginXCorrection, marginYCorrection);
            //ExtendClientAreaToDecorationsHint = scaleFactor <= 1.2f;
            return;
        }
    }

    private void ClampSavedWindowScaleToCurrentScreen()
    {
        var savedScale = SettingsService.Get<double>(SettingsService.SAVED_WINDOW_SCALE);
        var usableScale = GetUsableWindowScale(savedScale);
        if (!savedScale.Equals(usableScale))
            SettingsService.Set(SettingsService.SAVED_WINDOW_SCALE, usableScale);
    }

    private double GetUsableWindowScale(double requestedScale) =>
        ViewUtils.GetUsableWindowScale(requestedScale, new Size(WindowWidth, WindowHeight), this);

    private void Navigation_OnPageChanged(object? sender, UserControl page) => NavigateToPage(page);

    /// <summary>
    /// The current page may ask before letting you go (see <see cref="INavigationGuard"/>); until it does, the
    /// sidebar keeps showing the page you're on.
    /// </summary>
    private void NavigateFromSidebar(Type pageType)
    {
        Navigation.NavigateTo(pageType);
        if (Navigation.CurrentPage is { } current && current.GetType() != pageType)
            UpdateSidebarSelection(current);
    }

    private bool _closeConfirmed;
    private bool _closePromptOpen;
    private int _closeGuards;
    private int _closeBlocks;

    /// <summary>While guarded, closing the window asks before abandoning the running work.</summary>
    public void SetCloseGuarded(bool guarded) => _closeGuards = Math.Max(0, _closeGuards + (guarded ? 1 : -1));

    /// <summary>While blocked, the user cannot close the window at all, for work that must not be cut off halfway.</summary>
    public void SetCloseBlocked(bool blocked) => _closeBlocks = Math.Max(0, _closeBlocks + (blocked ? 1 : -1));

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        if (_closeBlocks > 0 && !e.IsProgrammatic && e.CloseReason == WindowCloseReason.WindowClosing)
        {
            e.Cancel = true;
            base.OnClosing(e);
            return;
        }

        var confirm = GetCloseConfirmation(e);
        if (confirm == null)
        {
            base.OnClosing(e);
            return;
        }

        e.Cancel = true;
        base.OnClosing(e);
        if (_closePromptOpen)
            return;
        _closePromptOpen = true;
        try
        {
            if (!await confirm())
                return;
            _closeConfirmed = true;
            Close();
        }
        finally
        {
            _closePromptOpen = false;
        }
    }

    private Func<Task<bool>>? GetCloseConfirmation(WindowClosingEventArgs e)
    {
        if (_closeConfirmed)
            return null;
        var setup = _closeGuards > 0 && !e.IsProgrammatic && e.CloseReason == WindowCloseReason.WindowClosing;
        var page = Navigation.CurrentPage is INavigationGuard { HasUnsavedWork: true } guard ? guard : null;
        if (!setup && page == null)
            return null;
        return async () => (!setup || await ConfirmQuitDuringSetupAsync()) && (page == null || await page.ConfirmLeaveAsync());
    }

    private static Task<bool> ConfirmQuitDuringSetupAsync() =>
        new YesNoWindow()
            .SetMainText(t("question.quit_during_setup.title"))
            .SetExtraText(t("question.quit_during_setup.extra"))
            .SetButtonText(t("action.quit"), t("action.keep_installing"))
            .SetButtonTones(ActionButtonTone.Danger, ActionButtonTone.Secondary)
            .AwaitAnswer();

    public void NavigateToPage(UserControl page)
    {
        var oldPage = ContentArea.Content as Control;
        var isRoomsToDetails = oldPage is RoomsPage && page is RoomDetailsPage;
        var isDetailsToRooms = oldPage is RoomDetailsPage && page is RoomsPage;
        var isMiisToEditor = oldPage is MiiListPage && page is MiiEditorPage;
        var isEditorToMiis = oldPage is MiiEditorPage && page is MiiListPage;

        ContentArea.PageTransition = isRoomsToDetails || isDetailsToRooms || isMiisToEditor || isEditorToMiis ? RoomsPageTransition : null;
        ContentArea.IsTransitionReversed = isDetailsToRooms || isEditorToMiis;
        if (page is SettingsPage settingsPage)
            settingsPage.UpdateLayoutWidth(
                (CompleteGrid.Bounds.Width > 0 ? CompleteGrid.Bounds.Width : WindowWidth)
                    - 64
                    - ContentArea.Margin.Left
                    - ContentArea.Margin.Right
            );
        ContentArea.Content = page;
        UpdateSidebarSelection(page);
        _ = LockSidebarAsync(page is ILockedSidebarPage);
        // A page that has to be finished first keeps the rest of the app visible but out of reach.
        var blocking = page is IBlockingPage;
        SidebarGrid.IsEnabled = !blocking;
        SidebarGrid.Opacity = blocking ? 0.35 : 1;
    }

    private void UpdateSidebarSelection(UserControl page)
    {
        // Update the IsChecked state of the SidebarRadioButtons
        foreach (var child in SidePanelButtons.Children)
        {
            if (child is not SidebarRadioButton button)
                continue;

            var buttonPageType = button.PageType;
            button.IsChecked = buttonPageType == page.GetType();

            // TODO: make a better way to have these type of exceptions
            if (button.PageType == typeof(RoomsPage) && typeof(RoomDetailsPage) == page.GetType())
                button.IsChecked = true;
            if (button.PageType == typeof(MiiListPage) && page is MiiEditorPage)
                button.IsChecked = true;
        }
    }

    public void OnUpdate(ObservablePollingService sender)
    {
        switch (sender)
        {
            case LiveRoomsService liveRooms:
                UpdatePlayerAndRoomCount(liveRooms);
                break;
            case DirectRoomsService:
                UpdatePlayerAndRoomCount(LiveRooms);
                break;
        }
    }

    public void UpdateFriendCount()
    {
        var friends = GameLicenseService.ActiveCurrentFriends;
        var onlineCount = friends.Count(friend => friend.IsOnline);
        FriendsButton.BoxText = $"{onlineCount}/{friends.Count}";
        FriendsButton.BoxTip = onlineCount == 0 ? t("hover.friends_online.none") : t("hover.friends_online", count: onlineCount);
    }

    /// <summary>
    /// The Mii that keeps you company on loading popups: the current license's (as shown in the sidebar), or null with
    /// animations or loading popup Miis turned off.
    /// </summary>
    public Mii? LoadingCompanionMii =>
        SettingsService.ENABLE_ANIMATIONS.Get() && SettingsService.LOADING_MIIS.Get() ? SidebarCurrentUserProfile.Mii : null;

    public void UpdateSidebarProfile()
    {
        GameLicenseService.RefreshOnlineStatus();
        GameLicenseService.LoadLicense();
        var user = GameLicenseService.ActiveUser;
        SidebarCurrentUserProfile.DisplayProfile(user.NameOfMii, user.FriendCode, user.Mii);
    }

    public void DetachLiveSubscriptions()
    {
        LiveRooms.Unsubscribe(this);
        DirectRooms.Unsubscribe(this);
        GameLicenseService.Unsubscribe(this);
    }

    public void UpdatePlayerAndRoomCount() => UpdatePlayerAndRoomCount(LiveRooms);

    public void UpdatePlayerAndRoomCount(LiveRoomsService sender)
    {
        // The packs' players: their Retro WFC rooms and the Direct Connection rooms.
        var playerCount = sender.PackPlayerCount + DirectRooms.PlayerCount;
        RoomsButton.BoxText = playerCount.ToString();
        RoomsButton.BoxTip = playerCount == 0 ? t("hover.players_online.none") : t("hover.players_online", count: playerCount);
        UpdateFriendCount();
    }

    private void TopBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    private void TitleLabel_OnPointerPressed(object? sender, PointerPressedEventArgs e) { }

    private void UpdateOtherSectionVisibility() => OtherSectionText.IsVisible = false;

    public void HideDevelopmentFeatures()
    {
        UpdateOtherSectionVisibility();
        if (ContentArea.Content is SettingsPage settingsPage)
            settingsPage.HideDevelopmentFeatures();
    }

    private void SidebarInfoButton_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        SidebarInfoContextMenu.Open();
        e.Handled = true;
    }

    private void SidebarSettingsButton_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        Navigation.NavigateTo<SettingsPage>();
        e.Handled = true;
    }

    private void SidebarProfileBlock_OnPointerEntered(object? sender, PointerEventArgs e)
    {
        SidebarProfileBlock.Background = GetResourceBrush("Neutral800");
        SidebarProfileBlock.BorderBrush = GetResourceBrush("Brand400");
        SidebarProfileHoverEffect.IsVisible = true;
    }

    private void SidebarProfileBlock_OnPointerExited(object? sender, PointerEventArgs e)
    {
        SidebarProfileBlock.Background = Brushes.Transparent;
        SidebarProfileBlock.BorderBrush = GetResourceBrush("Neutral600");
        SidebarProfileHoverEffect.IsVisible = false;
    }

    private void SidebarProfileBlock_OnPointerMoved(object? sender, PointerEventArgs e)
    {
        var position = e.GetPosition(sender as Control);
        SidebarProfileHoverEffect.Margin = new(
            position.X - (SidebarProfileHoverEffect.Width / 2),
            position.Y - (SidebarProfileHoverEffect.Height / 2),
            0,
            0
        );
    }

    private static IBrush GetResourceBrush(string resourceName) =>
        new SolidColorBrush((Color)Application.Current!.FindResource(resourceName)!);

    /// <summary>The Discord of the pack Home has selected; its buttons only show when the pack has one.</summary>
    private string? ActiveDiscordUrl => PackPaths.ActivePack.DiscordUrl;

    public void UpdateDiscordLinks()
    {
        var hasDiscord = !string.IsNullOrWhiteSpace(ActiveDiscordUrl);
        DiscordMenuItem.IsVisible = hasDiscord;
        SupportUsButton.Text = $"{PackPaths.ActivePack.Title} Discord";
        SupportUsButton.IsVisible = hasDiscord && !_sidebarCollapsed;
        CollapsedSupportMenuItem.IsVisible = hasDiscord && _sidebarCollapsed;
    }

    private void Discord_Click(object? sender, RoutedEventArgs e)
    {
        if (ActiveDiscordUrl is { } url)
            ViewUtils.OpenLink(url);
    }

    private void Github_Click(object? sender, RoutedEventArgs e) => ViewUtils.OpenLink(BrandingService.Branding.RepositoryUrl.ToString());

    private void Upstream_Click(object? sender, RoutedEventArgs e) => ViewUtils.OpenLink(BrandingService.Branding.UpstreamUrl.ToString());

    private void Support_Click(object? sender, RoutedEventArgs e) => Discord_Click(sender, e);

    private void SupportUs_OnClick(object? sender, RoutedEventArgs e) => Discord_Click(sender, e);

    public bool CompleteContentEnabled => InteractionContent.IsEnabled;

    public void ShowAppInfo() => Navigation.NavigateTo<SettingsPage>(typeof(AppInfo));

    public void ShowSettings() => Navigation.NavigateTo<SettingsPage>();

    public void OpenCommunityLink(string link) =>
        ViewUtils.OpenLink(
            link switch
            {
                "github" => BrandingService.Branding.RepositoryUrl.ToString(),
                "discord" or "support" => ActiveDiscordUrl ?? BrandingService.Branding.RepositoryUrl.ToString(),
                _ => throw new ArgumentOutOfRangeException(nameof(link)),
            }
        );

    private void About_Click(object? sender, RoutedEventArgs e) => Navigation.NavigateTo<SettingsPage>(typeof(AppInfo));

    private void CloseSnackbar_OnClick(object? sender, RoutedEventArgs e)
    {
        Snackbar.Classes.Remove("show");
        Snackbar.IsVisible = false;
    }

    public void ShowSnackbar(string message, ViewUtils.SnackbarType type)
    {
        Snackbar.Classes.Clear();

        SnackbarText.Text = message;
        Snackbar.Classes.Add("show");
        Snackbar.Classes.Add(type.ToString().ToLower());
    }
}
