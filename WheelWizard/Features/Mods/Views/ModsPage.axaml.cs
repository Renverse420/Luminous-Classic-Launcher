using System.Collections.ObjectModel;
using System.IO.Abstractions;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using WheelWizard.CustomDistributions;
using WheelWizard.Mods.GameBanana;
using WheelWizard.Mods.Presentation;
using WheelWizard.Settings;
using WheelWizard.Shared.Desktop.Storage;
using WheelWizard.Views.Components;
using WheelWizard.Views.Shell;

namespace WheelWizard.Mods.Views;

/// <summary>The player's mods for the pack that is selected, and GameBanana's to choose from. Mods work through the pack's My Stuff folder.</summary>
public partial class ModsPage : UserControl
{
    private static readonly TimeSpan SearchDelay = TimeSpan.FromMilliseconds(450);

    private readonly IModLibrary _library;
    private readonly IModPlacer _placer;
    private readonly IMyStuffSetting _setting;
    private readonly IGameBananaMods _gameBanana;
    private readonly IModPictures _pictures;
    private readonly ModActions _actions;
    private readonly ICustomDistributionPaths _paths;
    private readonly ISettingsManager _settings;
    private readonly IFilePickerService _picker;
    private readonly IFileSystem _files;
    private readonly IDisposable _packChanges;
    private readonly Dictionary<string, Bitmap?> _modPictures = [];

    private int _refresh;
    private CancellationTokenSource _online = new();
    private int _onlinePage;
    private bool _hasMoreOnline;
    private bool _isLoadingOnline;

    public ObservableCollection<ModPlace> Mods { get; } = [];
    public ObservableCollection<OnlineModCard> Online { get; } = [];

    public ModsPage(
        IModLibrary library,
        IModPlacer placer,
        IMyStuffSetting setting,
        IGameBananaMods gameBanana,
        IModPictures pictures,
        ModActions actions,
        ICustomDistributionPaths paths,
        ISettingsManager settings,
        ISettingsSignalBus signals,
        IFilePickerService picker,
        IFileSystem files
    )
    {
        _library = library;
        _placer = placer;
        _setting = setting;
        _gameBanana = gameBanana;
        _pictures = pictures;
        _actions = actions;
        _paths = paths;
        _settings = settings;
        _picker = picker;
        _files = files;
        InitializeComponent();
        DataContext = this;
        foreach (var order in Enum.GetValues<ModOrder>())
            OrderDropdown.Items.Add(new DropdownItem { Tag = order, Content = t($"mods.order_{order.ToString().ToLowerInvariant()}") });
        OrderDropdown.SelectedIndex = 0;
        Tabs.SelectedIndex = 0;
        AddHandler(DragDrop.DragEnterEvent, (_, e) => DropSign.IsVisible = e.DataTransfer.Contains(DataFormat.File));
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => DropSign.IsVisible = false);
        AddHandler(DragDrop.DropEvent, Page_OnDrop);

        _library.Changed += Library_OnChanged;
        _packChanges = signals.Subscribe(signal =>
        {
            if (signal.Setting == _settings.ACTIVE_PACK)
                Dispatcher.UIThread.Post(() => _ = RefreshAsync());
        });
        Unloaded += (_, _) =>
        {
            _library.Changed -= Library_OnChanged;
            _packChanges.Dispose();
            _online.Cancel();
            // Not seen anymore, and too large to wait for the garbage collector
            foreach (var card in Online)
            {
                var picture = card.Picture;
                card.Picture = null;
                picture?.Dispose();
            }
        };
        _ = RefreshAsync();
    }

    private void Library_OnChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(() => _ = RefreshAsync());

    #region My mods

    private async Task RefreshAsync()
    {
        var refresh = ++_refresh;
        var pack = _paths.ActivePack;
        var (rows, mode, isInstalled) = await Task.Run(() =>
        {
            var plan = _placer.GetPlan(pack);
            var mods = _library.Mods;
            var made = mods.Select((mod, index) => ModRow.Create(mod, pack, plan, PictureOf(mod), index == 0, index == mods.Count - 1))
                .ToList();
            return (made, _setting.Read(pack), _paths.ReadVersion(pack) is not null);
        });
        // A later change is on its way already.
        if (refresh != _refresh)
            return;

        for (var index = 0; index < rows.Count; index++)
        {
            var known = Mods.FirstOrDefault(place => place.Row.Mod.Id == rows[index].Mod.Id);
            if (known is null)
                Mods.Insert(index, new(rows[index]));
            else if (Mods.IndexOf(known) is var at && at != index)
                Mods.Move(at, index);
            known?.Show(rows[index]);
        }

        while (Mods.Count > rows.Count)
            Mods.RemoveAt(Mods.Count - 1);
        foreach (var card in Online)
            card.IsAdded = IsAdded(card.Mod);

        var on = rows.Count(row => row.IsOn);
        CountText.Text =
            rows.Count == 0
                ? ""
                : t(
                    "mods.count_on",
                    new
                    {
                        on,
                        all = rows.Count,
                        pack = pack.Title,
                    }
                );
        EmptyInstalledView.IsVisible = rows.Count == 0;
        InstalledList.IsVisible = rows.Count > 0;
        FolderButton.IsEnabled = isInstalled;
        ShowBanner(pack, on, mode, isInstalled);
    }

    /// <summary>Says when no mod can show up in the game, and why.</summary>
    private void ShowBanner(PackDefinition pack, int on, MyStuffMode? mode, bool isInstalled)
    {
        var text =
            _library.IsUnreadable ? "mods.list_unreadable"
            : on == 0 ? null
            : !isInstalled ? "mods.banner_not_installed"
            : mode switch
            {
                MyStuffMode.FromPack => null,
                MyStuffMode.Off => "mods.banner_off",
                null => "mods.banner_unknown",
                _ => "mods.banner_ctgp",
            };
        SettingBanner.IsVisible = text is not null;
        SettingText.Text = text is null
            ? ""
            : t(text, new { pack = pack.Title, file = _files.Path.Combine(_library.FolderPath, "mods.json") });
        TurnOnButton.IsVisible = text is "mods.banner_off" or "mods.banner_ctgp";
    }

    private Bitmap? PictureOf(InstalledMod mod)
    {
        lock (_modPictures)
        {
            if (!_modPictures.TryGetValue(mod.Id, out var picture))
            {
                var path = _files.Path.Combine(_library.GetFolderPath(mod), ModActions.PictureName);
                try
                {
                    picture = _files.File.Exists(path) ? ModImages.Decode(_files.File.ReadAllBytes(path), 200) : null;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    picture = null;
                }

                _modPictures[mod.Id] = picture;
            }

            return picture;
        }
    }

    private static InstalledMod? ModOf(object? sender) => (sender as Control)?.DataContext is ModRow row ? row.Mod : null;

    private async void Switch_OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not ToggleCheckBox { DataContext: ModRow row } toggle)
            return;
        var isOn = toggle.IsChecked == true;
        if (!await _actions.SwitchAsync(row.Mod, row.Pack, isOn))
            toggle.SetCurrentValue(ToggleCheckBox.IsCheckedProperty, !isOn);
    }

    private async void MoveUp_OnClick(object? sender, RoutedEventArgs e) => await MoveAsync(sender, -1);

    private async void MoveDown_OnClick(object? sender, RoutedEventArgs e) => await MoveAsync(sender, 1);

    private async void MoveToTop_OnClick(object? sender, RoutedEventArgs e) => await MoveAsync(sender, -Mods.Count);

    private async Task MoveAsync(object? sender, int steps)
    {
        if (ModOf(sender) is { } mod)
            await _actions.MoveAsync(mod, steps);
    }

    private async void Versions_OnClick(object? sender, RoutedEventArgs e)
    {
        if (ModOf(sender) is { } mod)
            await _actions.ChooseVersionAsync(mod);
    }

    private async void Delete_OnClick(object? sender, RoutedEventArgs e)
    {
        if (ModOf(sender) is { } mod)
            await _actions.DeleteAsync(mod);
    }

    private void OpenPage_OnClick(object? sender, RoutedEventArgs e)
    {
        if (ModOf(sender) is { GameBananaId: { } id })
            ViewUtils.OpenLink($"https://gamebanana.com/mods/{id}");
    }

    private void OpenFiles_OnClick(object? sender, RoutedEventArgs e)
    {
        if (ModOf(sender) is { } mod)
            _picker.OpenFolder(_library.GetFolderPath(mod));
    }

    private void Folder_OnClick(object? sender, RoutedEventArgs e)
    {
        var folder = _paths.GetMyStuffFolderPath(_paths.ActivePack);
        _files.Directory.CreateDirectory(folder);
        _picker.OpenFolder(folder);
    }

    private async void TurnOn_OnClick(object? sender, RoutedEventArgs e)
    {
        _actions.TurnOnInGame();
        await RefreshAsync();
    }

    private async void AddFile_OnClick(object? sender, RoutedEventArgs e)
    {
        var types = new FilePickerFileType(t("mods.file_type"))
        {
            Patterns = ["*.zip", "*.7z", "*.rar", "*.szs", "*.brstm", "*.brsar", "*.thp", "*.arc"],
        };
        if (await _picker.OpenSingleFileAsync(t("mods.add_file"), [types]) is { Length: > 0 } file)
            await _actions.AddLocalAsync(file);
    }

    /// <summary>Archives, folders or files, dropped anywhere on the page</summary>
    private async void Page_OnDrop(object? sender, DragEventArgs e)
    {
        DropSign.IsVisible = false;
        // Read now: what is dropped is gone after this.
        var dropped = e.DataTransfer.TryGetFiles()?.Select(item => item.TryGetLocalPath()).OfType<string>().ToList() ?? [];
        if (dropped.Count == 0)
            return;
        Tabs.SelectedIndex = 0;
        foreach (var source in dropped)
            await _actions.AddLocalAsync(source);
    }

    private async void AddFolder_OnClick(object? sender, RoutedEventArgs e)
    {
        var folders = await _picker.SelectFolderAsync(t("mods.add_folder"));
        if (folders.FirstOrDefault()?.TryGetLocalPath() is { Length: > 0 } folder)
            await _actions.AddLocalAsync(folder);
    }

    #endregion

    #region GameBanana

    private void Browse_OnClick(object? sender, RoutedEventArgs e) => Tabs.SelectedIndex = 1;

    private async void Tabs_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        var isOnline = Tabs.SelectedIndex == 1;
        InstalledView.IsVisible = InstalledTools.IsVisible = CountText.IsVisible = !isOnline;
        OnlineView.IsVisible = OnlineTools.IsVisible = isOnline;
        if (isOnline && _onlinePage == 0)
            await FindAsync();
    }

    private async void Order_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        // Also while the first page is on its way: it would come in the old order.
        if (OnlineView.IsVisible)
            await FindAsync();
    }

    private async void Search_OnTextChanged(object? sender, TextChangedEventArgs e) => await FindAsync(SearchDelay);

    private async void Retry_OnClick(object? sender, RoutedEventArgs e) => await FindAsync();

    private async void RetryMore_OnClick(object? sender, RoutedEventArgs e) => await LoadPageAsync(_onlinePage + 1, _online.Token);

    private async void OnlineList_OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (_hasMoreOnline && !_isLoadingOnline && OnlineList.Offset.Y + OnlineList.Viewport.Height > OnlineList.Extent.Height - 400)
            await LoadPageAsync(_onlinePage + 1, _online.Token);
    }

    /// <summary>Starts over, with what is searched for and the order now.</summary>
    private async Task FindAsync(TimeSpan delay = default)
    {
        var current = StartOver();
        try
        {
            await Task.Delay(delay, current);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        Online.Clear();
        OnlineList.Offset = default;
        _onlinePage = 0;
        // GameBanana sorts what it finds by itself.
        OrderDropdown.IsVisible = string.IsNullOrWhiteSpace(SearchField.Text);
        await LoadPageAsync(1, current);
    }

    /// <summary>Ends what still runs. In one go, not with CancelAsync: with two searches in quick succession, the first would go on.</summary>
    private CancellationToken StartOver()
    {
        _online.Cancel();
        _online = new();
        return _online.Token;
    }

    private async Task LoadPageAsync(int page, CancellationToken current)
    {
        _isLoadingOnline = true;
        OnlineMessage.IsVisible = RetryMoreButton.IsVisible = false;
        OnlineSpinner.IsVisible = true;
        var order = (OrderDropdown.SelectedItem as Control)?.Tag is ModOrder chosen ? chosen : ModOrder.Newest;
        var found = await _gameBanana.FindAsync(SearchField.Text, order, page);
        if (current.IsCancellationRequested)
            return;

        _isLoadingOnline = false;
        OnlineSpinner.IsVisible = false;
        _hasMoreOnline = found is { IsSuccess: true, Value.HasMore: true };
        if (found.IsSuccess)
        {
            _onlinePage = page;
            // The next page can bring a mod again when another one came in between.
            foreach (var mod in found.Value.Mods.Where(mod => Online.All(card => card.Mod.Id != mod.Id)))
            {
                var card = new OnlineModCard(mod) { IsAdded = IsAdded(mod) };
                Online.Add(card);
                if (mod.PictureUrl is { } url)
                    _ = LoadPictureAsync(card, url, current);
            }
        }

        // A page of nothing but mods that are left out
        if (Online.Count == 0 && _hasMoreOnline && page < 5)
        {
            await LoadPageAsync(page + 1, current);
            return;
        }

        OnlineMessage.IsVisible = Online.Count == 0;
        RetryButton.IsVisible = found.IsFailure;
        RetryMoreButton.IsVisible = found.IsFailure && Online.Count > 0;
        OnlineMessageInfo.Title = t(found.IsFailure ? "mods.offline_title" : "mods.nothing_found_title");
        OnlineMessageInfo.BodyText = t(found.IsFailure ? "mods.offline_body" : "mods.nothing_found_body");
    }

    private async Task LoadPictureAsync(OnlineModCard card, string url, CancellationToken current)
    {
        var picture = await ModImages.LoadAsync(_pictures, url, 420, current);
        if (picture is not null && !current.IsCancellationRequested)
            card.Picture = picture;
    }

    private void OnlineMod_OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: OnlineModCard card })
            new ModDetailsWindow(card.Mod, _gameBanana, _pictures, _library, _actions).Show();
    }

    private bool IsAdded(OnlineMod mod) => _library.Mods.Any(installed => installed.GameBananaId == mod.Id);

    #endregion
}
