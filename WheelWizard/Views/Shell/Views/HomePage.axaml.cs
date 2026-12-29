using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using WheelWizard.Changelog.Views;
using WheelWizard.CustomDistributions;
using WheelWizard.Native;
using WheelWizard.Native.Presentation;
using WheelWizard.RrRooms;
using WheelWizard.RrRooms.Views;
using WheelWizard.Settings;
using WheelWizard.Shared.Polling;
using WheelWizard.Views.Shell.Navigation;
using WheelWizard.Views.Shell.ViewModels;
using WheelWizard.WheelWizardData.Views;
using WheelWizard.WiiManagement.GameLicense;

namespace WheelWizard.Views.Shell.Views;

/// <summary>The selected pack: its lettering over its scene, the button that plays it, and who is around.</summary>
public partial class HomePage : UserControl, IScenePage, IPollingListener
{
    private HomeViewModel Model { get; }

    private INativeBuildService Native { get; }
    private INativePresentation NativeUi { get; }
    private ISettingsManager Settings { get; }
    private LiveRoomsService LiveRooms { get; }
    private DirectRoomsService DirectRooms { get; }
    private IGameLicenseSingletonService GameLicenses { get; }
    private INavigationService Navigation { get; }

    private readonly TaskCompletionSource _initialContent = new();
    private bool _couldSwitchPack = true;

    public Task InitialContentReady => _initialContent.Task;

    /// <summary>Not while the page is busy with its pack (installing it, starting the game).</summary>
    public bool CanSwitchPack => Model.CanSwitchPack;

    public event EventHandler? CanSwitchPackChanged;

    public HomePage(
        HomeViewModel model,
        INativeBuildService native,
        INativePresentation nativeUi,
        ISettingsManager settings,
        LiveRoomsService liveRooms,
        DirectRoomsService directRooms,
        IGameLicenseSingletonService gameLicenses,
        INavigationService navigation
    )
    {
        Model = model;
        Native = native;
        NativeUi = nativeUi;
        Settings = settings;
        LiveRooms = liveRooms;
        DirectRooms = directRooms;
        GameLicenses = gameLicenses;
        Navigation = navigation;
        InitializeComponent();
        DataContext = Model;
        PlayWithRow.IsVisible = Native.IsSupported;
        NativeOption.Text = NativePlay.Name;
        RefreshPlayWith();
        RefreshCards();
    }

    public async Task SelectPackAsync(PackDefinition pack)
    {
        var switching = Model.SelectPackAsync(pack);
        // The pack is switched already; what is left is looking up its version
        RefreshPlayWith();
        RefreshCards();
        await switching;
    }

    #region Play with

    // Set while the code moves the Dolphin | Native switch, so only the player's clicks choose.
    private bool _selectingPlayWith;

    private void RefreshPlayWith()
    {
        _selectingPlayWith = true;
        PlayWithToggle.SelectedIndex = NativePlay.IsChosen(Settings, Native, Model.ActivePack) ? 1 : 0;
        _selectingPlayWith = false;
    }

    private async void PlayWithToggle_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_selectingPlayWith || PlayWithToggle.SelectedItem is not Control { Tag: string mode })
            return;
        // Native: built first when needed (asking before WiiCompiled's first download); it stays chosen only when the build is ready
        if (mode == NativePlay.Native)
            await NativeUi.ChooseNativeAsync(Model.ActivePack);
        else
            NativeUi.ChooseDolphin(Model.ActivePack);
        RefreshPlayWith();
        await Model.RefreshAsync();
    }

    #endregion

    #region Who is around

    public void OnUpdate(ObservablePollingService sender)
    {
        RefreshCards();
        _ = Model.CheckForNewsAsync();
    }

    private void RefreshCards()
    {
        var pack = Model.ActivePack;
        // On Retro WFC and on the packs' own room server
        var rooms = LiveRooms.CurrentRooms.Where(room => room.Pack?.Id == pack.Id).ToList();
        var directRooms = DirectRooms.Current.Rooms.Where(room => room.Pack?.Id == pack.Id).ToList();
        var searching = DirectRooms.Current.Searching.Where(entry => PackModes.PackOf(entry.Mode)?.Id == pack.Id).Sum(entry => entry.Count);
        var players = rooms.Sum(room => room.PlayerCount) + directRooms.Sum(room => room.Players) + searching;
        var roomCount = rooms.Count + directRooms.Count;
        PlayersCard.Title = players == 0 ? t("home.players_online.none") : t("home.players_online", count: players);
        PlayersCard.Detail = roomCount == 0 ? t("home.in_rooms.none") : t("home.in_rooms", count: roomCount);

        var friends = GameLicenses.ActiveCurrentFriends;
        var online = friends.Count(friend => friend.IsOnline);
        FriendsCard.Title = online == 0 ? t("home.friends_online.none") : t("home.friends_online", count: online);
        FriendsCard.Detail = friends.Count == 0 ? t("home.friends_total.none") : t("home.friends_total", count: friends.Count);

        DiscordCard.IsVisible = !string.IsNullOrWhiteSpace(pack.DiscordUrl);
        DiscordCard.Detail = pack.Title;
    }

    private void PlayersCard_OnClick(object? sender, RoutedEventArgs e) => Navigation.NavigateTo<RoomsPage>();

    private void FriendsCard_OnClick(object? sender, RoutedEventArgs e) => Navigation.NavigateTo<FriendsPage>();

    private void DiscordCard_OnClick(object? sender, RoutedEventArgs e)
    {
        if (Model.ActivePack.DiscordUrl is { Length: > 0 } url)
            ViewUtils.OpenLink(url);
    }

    #endregion

    protected override async void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Model.PropertyChanged += Model_OnPropertyChanged;
        LiveRooms.Subscribe(this);
        DirectRooms.Subscribe(this);
        GameLicenses.Subscribe(this);
        // Play with may have been changed in Settings > Packs
        RefreshPlayWith();
        try
        {
            await Model.RefreshAsync();
            _initialContent.TrySetResult();
        }
        catch (Exception exception)
        {
            _initialContent.TrySetException(exception);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Model.PropertyChanged -= Model_OnPropertyChanged;
        LiveRooms.Unsubscribe(this);
        DirectRooms.Unsubscribe(this);
        GameLicenses.Unsubscribe(this);
        Model.Dispose();
        base.OnDetachedFromVisualTree(e);
    }

    private void Model_OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!string.IsNullOrEmpty(Model.IconName) && this.FindResource(Model.IconName) is Geometry geometry)
            PlayButton.IconData = geometry;
        if (_couldSwitchPack == Model.CanSwitchPack)
            return;
        _couldSwitchPack = Model.CanSwitchPack;
        CanSwitchPackChanged?.Invoke(this, EventArgs.Empty);
    }

    private async void PlayButton_Click(object? sender, RoutedEventArgs e) => await Model.ExecuteMainAsync();

    private async void DolphinButton_OnClick(object? sender, RoutedEventArgs e) => await Model.LaunchDolphinAsync();

    private void WhatsNewButton_OnClick(object? sender, RoutedEventArgs e) => Navigation.NavigateTo<ChangelogPage>();

    private void RepairButton_OnClick(object? sender, RoutedEventArgs e) => Model.OpenSettings();
}
