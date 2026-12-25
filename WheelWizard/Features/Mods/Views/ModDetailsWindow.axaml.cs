using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using WheelWizard.Mods.GameBanana;
using WheelWizard.Mods.Presentation;
using WheelWizard.Views.Dialogs.Base;
using WheelWizard.Views.Shell;

namespace WheelWizard.Mods.Views;

/// <summary>A mod on GameBanana: its pictures, its description, and its downloads with what each brings for the packs.</summary>
public partial class ModDetailsWindow : ModalContent
{
    private readonly IGameBananaMods _gameBanana;
    private readonly IModPictures _pictures;
    private readonly ModActions _actions;
    private readonly IModLibrary _library;
    private readonly OnlineMod _mod;
    private readonly CancellationTokenSource _closed = new();
    private OnlineModDetails? _details;
    private int _picture;

    public ObservableCollection<ModDownload> Downloads { get; } = [];

    public ModDetailsWindow(OnlineMod mod, IGameBananaMods gameBanana, IModPictures pictures, IModLibrary library, ModActions actions)
        : base(mod.Name)
    {
        _mod = mod;
        _gameBanana = gameBanana;
        _pictures = pictures;
        _library = library;
        _actions = actions;
        InitializeComponent();
        DataContext = this;
        IsDismissible = true;
        TitleText.Text = mod.Name;
        BylineText.Text = mod.Author;
        _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        var answer = await _gameBanana.GetAsync(_mod.Id);
        LoadingSpinner.IsVisible = false;
        if (answer.IsFailure || _closed.IsCancellationRequested)
        {
            ErrorText.Text = t("mods.offline_body");
            ErrorText.IsVisible = true;
            return;
        }

        _details = answer.Value;
        BylineText.Text = string.Join(
            " · ",
            new[]
            {
                _details.Author,
                _details.Version,
                t("mods.likes", _details.Likes),
                t("mods.download_count", _details.Downloads),
            }.Where(text => !string.IsNullOrWhiteSpace(text))
        );
        DescriptionText.Text = _details.Text.Length > 0 ? _details.Text : t("mods.no_description");
        Details.IsVisible = true;
        foreach (var file in _details.Files)
            Downloads.Add(new(file, _library.Mods.Any(mod => mod.GameBananaFile == file.Id)));
        await Task.WhenAll(ShowPictureAsync(0), LookInsideAsync());
    }

    /// <summary>One after another: some mods have dozens of downloads.</summary>
    private async Task LookInsideAsync()
    {
        foreach (var download in Downloads.ToList())
        {
            var content = await _gameBanana.GetContentAsync(download.File);
            if (_closed.IsCancellationRequested)
                return;
            download.SetContent(content);
        }
    }

    private async Task ShowPictureAsync(int index)
    {
        var pictures = _details!.PictureUrls;
        PreviousButton.IsVisible = NextButton.IsVisible = PictureCount.IsVisible = pictures.Count > 1;
        if (pictures.Count == 0)
            return;
        _picture = (index + pictures.Count) % pictures.Count;
        var shown = _picture;
        PictureCountText.Text = $"{shown + 1} / {pictures.Count}";
        var picture = await ModImages.LoadAsync(_pictures, pictures[shown], 880, _closed.Token);
        // Unless another one was asked for meanwhile. One that does not come leaves the sign behind it.
        if (shown == _picture)
            LargePicture.Source = picture;
    }

    private async void Previous_OnClick(object? sender, RoutedEventArgs e) => await ShowPictureAsync(_picture - 1);

    private async void Next_OnClick(object? sender, RoutedEventArgs e) => await ShowPictureAsync(_picture + 1);

    private async void Add_OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: ModDownload { CanAdd: true } download })
            await download.AddAsync(() => _actions.AddOnlineAsync(_details!, download.File));
    }

    private void OpenPage_OnClick(object? sender, RoutedEventArgs e) => ViewUtils.OpenLink(_details!.PageUrl);

    protected override void BeforeClose() => _closed.Cancel();
}
