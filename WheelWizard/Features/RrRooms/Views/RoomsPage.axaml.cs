using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using WheelWizard.Models.RRInfo;
using WheelWizard.RrRooms;
using WheelWizard.Shared.Polling;
using WheelWizard.Views.Shell.Navigation;

namespace WheelWizard.RrRooms.Views;

public partial class RoomsPage : UserControl, INotifyPropertyChanged, IPollingListener
{
    private INavigationService Navigation { get; }

    private LiveRoomsService LiveRooms { get; }

    private DirectRoomsService DirectRoomsService { get; }

    /// <summary>"packs" (Luminous and Classic on Retro WFC), "all" (every Retro WFC room) or "direct" (Direct Connection).</summary>
    private string _source = "packs";

    public ObservableCollection<DirectRoom> DirectRooms { get; } = [];

    public ObservableCollection<DirectSearching> DirectSearching { get; } = [];

    private string? _searchQuery;

    private readonly ObservableCollection<RrRoom> _rooms = [];

    public ObservableCollection<RrRoom> Rooms
    {
        get => _rooms;
        init
        {
            _rooms = value;
            OnPropertyChanged(nameof(Rooms));
        }
    }

    private readonly ObservableCollection<RrPlayer> _players = [];

    public ObservableCollection<RrPlayer> Players
    {
        get => _players;
        init
        {
            _players = value;
            OnPropertyChanged(nameof(Players));
        }
    }

    public RoomsPage(INavigationService navigation, LiveRoomsService liveRooms, DirectRoomsService directRooms)
    {
        Navigation = navigation;
        LiveRooms = liveRooms;
        DirectRoomsService = directRooms;
        InitializeComponent();
        DataContext = this;
        LiveRooms.Subscribe(this);
        DirectRoomsService.Subscribe(this);
        RoomSourceTabs.SelectedIndex = 0;

        OnUpdate(LiveRooms);
        OnUpdate(DirectRoomsService);
        Unloaded += RoomsPage_Unloaded;
    }

    public void OnUpdate(ObservablePollingService sender)
    {
        if (sender is DirectRoomsService direct)
        {
            ShowDirectRooms(direct);
            return;
        }

        if (sender is not LiveRoomsService liveRooms)
            return;

        Rooms.Clear();
        var shown = liveRooms.CurrentRooms.Where(room => _source == "all" || room.IsLuminousOrClassic).ToList();
        foreach (var room in shown)
            Rooms.Add(room);
        RoomsListItemCount.Text = shown.Count.ToString();
        UpdateVisibility();
    }

    private void ShowDirectRooms(DirectRoomsService direct)
    {
        DirectRooms.Clear();
        foreach (var room in direct.Current.Rooms)
            DirectRooms.Add(room);
        DirectSearching.Clear();
        foreach (var entry in direct.Current.Searching)
            DirectSearching.Add(entry);
        DirectRoomsCount.Text = DirectRooms.Count.ToString();
        DirectRoomsHeading.IsVisible = DirectRooms.Count > 0;
        DirectSearchingCount.Text = DirectSearching.Sum(entry => entry.Count).ToString();
        DirectSearchingHeading.IsVisible = DirectSearching.Count > 0;
        EmptyDirectRoomsView.Title = t(
            direct.IsReachable ? "empty_content.no_direct_rooms_title" : "empty_content.direct_rooms_unreachable_title"
        );
        EmptyDirectRoomsView.BodyText = t(direct.IsReachable ? "empty_content.no_direct_rooms" : "empty_content.direct_rooms_unreachable");
        UpdateVisibility();
    }

    private void UpdateVisibility()
    {
        if (_source == "direct")
        {
            var isEmpty = DirectRooms.Count + DirectSearching.Count == 0;
            DirectRoomsContainer.IsVisible = !isEmpty;
            EmptyDirectRoomsView.IsVisible = isEmpty;
            EmptyRoomsView.IsVisible = false;
            RoomsListViewContainer.IsVisible = false;
            PlayerListViewContainer.IsVisible = false;
            PlayerSearchField.IsVisible = false;
            return;
        }

        DirectRoomsContainer.IsVisible = false;
        EmptyDirectRoomsView.IsVisible = false;
        PlayerSearchField.IsVisible = true;
        var count = Rooms.Count;
        EmptyRoomsView.IsVisible = count == 0;
        RoomsListViewContainer.IsVisible = count != 0;
        if (count != 0)
            PerformSearch(_searchQuery);
        else
            PlayerListViewContainer.IsVisible = false;
    }

    private void RoomSourceTabs_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (RoomSourceTabs?.SelectedItem is not Control { Tag: string source } || LiveRooms is null)
            return;
        _source = source;
        OnUpdate(LiveRooms);
        if (_source == "direct")
            ShowDirectRooms(DirectRoomsService);
    }

    private void PerformSearch(string? query)
    {
        var isStringEmpty = string.IsNullOrWhiteSpace(query);
        RoomsListViewContainer.IsVisible = isStringEmpty;
        PlayerListViewContainer.IsVisible = !isStringEmpty;

        if (isStringEmpty)
            return;

        var safeQuery = query ?? string.Empty;
        Players.Clear();
        var matchingPlayers = Rooms
            .SelectMany(r => r.Players)
            .Where(p =>
                (p.Name?.Contains(safeQuery, StringComparison.OrdinalIgnoreCase) ?? false)
                || (p.FriendCode?.Contains(safeQuery, StringComparison.OrdinalIgnoreCase) ?? false)
            )
            .Distinct()
            .ToList();

        foreach (var player in matchingPlayers)
            Players.Add(player);

        PlayerListItemCount.Text = matchingPlayers.Count.ToString();
    }

    private void RoomsPage_Unloaded(object? sender, RoutedEventArgs e)
    {
        LiveRooms.Unsubscribe(this);
        DirectRoomsService.Unsubscribe(this);
    }

    private void PlayerSearchField_OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (e.Source is not TextBox textBox)
            return;
        _searchQuery = textBox.Text;
        PerformSearch(textBox.Text);
    }

    private void RoomsView_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (e.Source is not ListBox listBox)
            return;
        if (listBox.SelectedItem is not RrRoom selectedRoom)
            return;

        Navigation.NavigateTo<RoomDetailsPage>(selectedRoom);
        listBox.SelectedItem = null;
        // Deselect the item immediately after navigating. This is important
        // for a good user experience. Otherwise, the item stays selected,
        // and if you navigate back, you can't re-select the same item.
    }

    private void PlayerView_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (e.Source is not ListBox listBox)
            return;
        if (listBox.SelectedItem is not RrPlayer selectedRoom)
            return;

        var room = Rooms.FirstOrDefault(r => r.Players.Any(p => p.Equals(selectedRoom)));

        if (room is not null)
            Navigation.NavigateTo<RoomDetailsPage>(room);
        listBox.SelectedItem = null;
        // Deselect the item immediately after navigating. This is important
        // for a good user experience. Otherwise, the item stays selected,
        // and if you navigate back, you can't re-select the same item.
    }

    #region PropertyChanged

    public new event PropertyChangedEventHandler? PropertyChanged;

    protected virtual void OnPropertyChanged(string propertyName)
    {
        PropertyChanged?.Invoke(this, new(propertyName));
    }

    #endregion
}
