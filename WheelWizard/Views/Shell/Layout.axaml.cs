using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WheelWizard.AutoUpdating;
using WheelWizard.Branding;
using WheelWizard.CustomCharacters;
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
using WheelWizard.Views.Themes;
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

    public const double WindowHeight = 700;
    public const double WindowWidth = 1120;

    /// <summary>The title bar keeps its height at every window scale.</summary>
    private const double TitleBarHeight = 30;

    private static readonly TimeSpan PageSwapDuration = TimeSpan.FromMilliseconds(250);
    private static readonly IPageTransition RoomsPageTransition = new CompositePageTransition
    {
        PageTransitions =
        [
            new PageSlide { Duration = PageSwapDuration, Orientation = PageSlide.SlideAxis.Horizontal },
            new CrossFade { Duration = PageSwapDuration, FillMode = FillMode.None },
        ],
    };

    /// <summary>A new page rises into its place; the one before is gone at once, so two pages never lie on top of each other.</summary>
    private static readonly Animation PageEntrance = new()
    {
        Duration = TimeSpan.FromMilliseconds(200),
        Easing = new CubicEaseOut(),
        Children =
        {
            new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 0d), new Setter(TranslateTransform.YProperty, 10d) } },
            new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 1d), new Setter(TranslateTransform.YProperty, 0d) } },
        },
    };

    private CancellationTokenSource? _pageEntrance;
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

    private PackAppearance Appearance { get; }

    private ICustomCharactersService CustomCharacters { get; }

    private IEnumerable<SidebarRadioButton> NavigationButtons =>
        SidePanelButtons.Children.OfType<SidebarRadioButton>().Append(SettingsButton);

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
        ICustomDistributionPaths packPaths,
        PackAppearance appearance,
        ICustomCharactersService customCharacters
    )
    {
        Onboarding = onboarding;
        PackPaths = packPaths;
        Appearance = appearance;
        CustomCharacters = customCharacters;
        Navigation = navigation;
        LiveRooms = liveRooms;
        DirectRooms = directRooms;
        BrandingService = brandingService;
        GameLicenseService = gameLicenseService;
        SettingsService = settingsService;
        SettingsSignalBus = settingsSignalBus;
        InitializeComponent();
        ShowActivePack();
        Appearance.Changing += Appearance_OnChanging;
        _autoUpdater = autoUpdater;
        _autoUpdater.UpdateAvailable += OnUpdateAvailable;
        UpdateVersionBadge();

        Navigation.PageChanged += Navigation_OnPageChanged;
        foreach (var button in NavigationButtons)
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
        if (SettingsService.SIDEBAR_COLLAPSED.Get())
            _ = SetSidebarCollapsedAsync(true, animate: false);
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        Title = BrandingService.Branding.DisplayName;
        VersionTagText.Text = $"v{BrandingService.Branding.Version}";
        PlaceSidebarLine();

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
        Appearance.Changing -= Appearance_OnChanging;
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
        ArrangeSidebarFooter();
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
            ApplyWindowScale(GetUsableWindowScale(SettingsService.WINDOW_SCALE.Value));
        else if (setting == SettingsService.ACTIVE_PACK)
            OnActivePackChanged();
    }

    private void ApplyWindowScale(double scale)
    {
        CompleteGrid.Resources["SettingsRowGap"] = 2d / scale;
        Height = WindowHeight * scale;
        Width = WindowWidth * scale;
        // Reserve native chrome inside the existing window height, outside content scaling.
        var contentHeight = WindowHeight - TitleBarHeight / scale;
        CompleteGrid.RenderTransform = new ScaleTransform(scale, scale);
        CompleteGrid.Margin = new Thickness((scale - 1) * WindowWidth / 2, (scale - 1) * contentHeight / 2);
        // The sidebar's shade reaches up to the window's edge, behind the title bar.
        SidebarBackground.Margin = new Thickness(0, -TitleBarHeight / scale, 0, 0);
        _windowScale = scale;
        PlaceSidebarLine();
    }

    #region The selected pack

    // Set while the code moves the switch (which starts on its first tile), so only the player's clicks change the pack.
    private bool _showingPack = true;

    private void ShowActivePack()
    {
        _showingPack = true;
        PackToggle.SelectedPack = PackPaths.ActivePack;
        _showingPack = false;
    }

    private async void PackToggle_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_showingPack || PackToggle.SelectedPack is not { } pack)
            return;
        // Home checks the pack's version right away, and keeps the one it is busy with
        if (ContentArea.Content is HomePage home)
            await home.SelectPackAsync(pack);
        else
            SettingsService.ACTIVE_PACK.Set(pack.Key);
        ShowActivePack();
    }

    private void Home_OnCanSwitchPackChanged(object? sender, EventArgs e) => UpdatePackToggle();

    private void UpdatePackToggle() => PackToggle.IsEnabled = ContentArea.Content is not HomePage { CanSwitchPack: false };

    private void OnActivePackChanged()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(OnActivePackChanged);
            return;
        }

        ShowActivePack();
        // Each pack has its own save, and its own Discord.
        UpdateSidebarProfile();
        UpdateDiscordLinks();
        if (Navigation.CurrentPage is FriendsPage or UserProfilePage)
            Navigation.NavigateTo(Navigation.CurrentPage.GetType());
    }

    /// <summary>The pack's look spreads over the window from its tile.</summary>
    private void Appearance_OnChanging(object? sender, EventArgs e)
    {
        if (!IsVisible || WindowState == WindowState.Minimized || !SettingsService.ENABLE_ANIMATIONS.Get())
            return;
        var tile = PackToggle.TileOf(PackPaths.ActivePack);
        var origin = tile.TranslatePoint(new Rect(tile.Bounds.Size).Center, WindowContent);
        LookReveal.Cover(WindowContent, origin ?? default);
    }

    #endregion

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
        var slides = isRoomsToDetails || isDetailsToRooms || isMiisToEditor || isEditorToMiis;

        ContentArea.PageTransition = slides ? RoomsPageTransition : null;
        ContentArea.IsTransitionReversed = isDetailsToRooms || isEditorToMiis;
        if (oldPage is HomePage oldHome)
            oldHome.CanSwitchPackChanged -= Home_OnCanSwitchPackChanged;
        ContentPanel.Classes.Set("scene", page is IScenePage);
        Backdrop.Softness = page is IScenePage ? 0 : 1;
        ContentArea.Content = page;
        if (page is HomePage home)
            home.CanSwitchPackChanged += Home_OnCanSwitchPackChanged;
        UpdatePackToggle();
        UpdateSidebarSelection(page);
        _ = LockSidebarAsync(page is ILockedSidebarPage);
        // A page that has to be finished first keeps the rest of the app visible but out of reach.
        var blocking = page is IBlockingPage;
        SidebarGrid.IsEnabled = !blocking;
        SidebarGrid.Opacity = blocking ? 0.35 : 1;

        _pageEntrance?.Cancel();
        if (slides || oldPage is null || !SettingsService.ENABLE_ANIMATIONS.Get())
            return;
        _pageEntrance = new CancellationTokenSource();
        _ = PageEntrance.RunAsync(ContentArea, _pageEntrance.Token);
    }

    private void UpdateSidebarSelection(UserControl page)
    {
        // The pages reached from another one count as that one.
        var shown = page switch
        {
            RoomDetailsPage => typeof(RoomsPage),
            MiiEditorPage => typeof(MiiListPage),
            _ => page.GetType(),
        };
        foreach (var button in NavigationButtons)
            button.IsChecked = button.PageType == shown;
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
        UpdateFriendCount();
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

    public void HideDevelopmentFeatures()
    {
        if (ContentArea.Content is SettingsPage settingsPage)
            settingsPage.HideDevelopmentFeatures();
    }

    private void SidebarInfoButton_OnClick(object? sender, RoutedEventArgs e) => SidebarInfoContextMenu.Open(SidebarInfoButton);

    /// <summary>The Discord of the selected pack; its buttons only show when the pack has one.</summary>
    private string? ActiveDiscordUrl => PackPaths.ActivePack.DiscordUrl;

    public void UpdateDiscordLinks()
    {
        var hasDiscord = !string.IsNullOrWhiteSpace(ActiveDiscordUrl);
        var title = $"{PackPaths.ActivePack.Title} Discord";
        DiscordMenuItem.IsVisible = hasDiscord;
        DiscordMenuItem.Header = title;
        SidebarDiscordButton.IsVisible = hasDiscord;
        ToolTip.SetTip(SidebarDiscordButton, title);
        AutomationProperties.SetName(SidebarDiscordButton, title);
    }

    private void Discord_Click(object? sender, RoutedEventArgs e)
    {
        if (ActiveDiscordUrl is { } url)
            ViewUtils.OpenLink(url);
    }

    private void Github_Click(object? sender, RoutedEventArgs e) => ViewUtils.OpenLink(BrandingService.Branding.RepositoryUrl.ToString());

    private void Upstream_Click(object? sender, RoutedEventArgs e) => ViewUtils.OpenLink(BrandingService.Branding.UpstreamUrl.ToString());

    public bool CompleteContentEnabled => InteractionContent.IsEnabled;

    public void ShowAppInfo() => Navigation.NavigateTo<SettingsPage>(typeof(AppInfo));

    public void ShowSettings() => Navigation.NavigateTo<SettingsPage>();

    public void OpenCommunityLink(string link) =>
        ViewUtils.OpenLink(
            link switch
            {
                "github" => BrandingService.Branding.RepositoryUrl.ToString(),
                "discord" => ActiveDiscordUrl ?? BrandingService.Branding.RepositoryUrl.ToString(),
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
