using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using WheelWizard.CustomDistributions;
using WheelWizard.Settings;
using WheelWizard.TrackUpdates;

namespace WheelWizard.Changelog.Views;

/// <summary>What changed in every beta of the selected pack, the newest first: the game's own Changelog, readable without starting it.</summary>
public partial class ChangelogPage : UserControl
{
    // All 130 betas at once would hold up the window for more than half a second
    private const int BetasAtOnce = 6;

    private readonly IPackChangelogService _changelogs;
    private readonly ICustomDistributionPaths _paths;
    private CancellationTokenSource _loading = new();

    public ObservableCollection<ChangelogCard> Betas { get; } = [];

    public ChangelogPage(
        IPackChangelogService changelogs,
        ICustomDistributionPaths paths,
        ISettingsManager settings,
        ISettingsSignalBus signals
    )
    {
        _changelogs = changelogs;
        _paths = paths;
        InitializeComponent();
        DataContext = this;
        var packChanges = signals.Subscribe(signal =>
        {
            if (signal.Setting == settings.ACTIVE_PACK)
                Dispatcher.UIThread.Post(() => _ = RefreshAsync());
        });
        Unloaded += (_, _) =>
        {
            packChanges.Dispose();
            _loading.Cancel();
        };
        _ = RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        _loading.Cancel();
        _loading = new();
        var loading = _loading.Token;
        var pack = _paths.ActivePack;
        // The betas that are out, but not on this computer yet
        var newer = _changelogs.GetNewerAsync(pack, loading);

        var installed = await Task.Run(() => _changelogs.GetInstalled(pack));
        if (loading.IsCancellationRequested)
            return;
        PackText.Text = installed.Installed is { } beta
            ? t("changelog.installed", new { pack = pack.Title, beta = TrackUpdate.WithBeta(beta.Name, installed.InstalledTracks) })
            : t("changelog.not_installed", new { pack = pack.Title });
        ProblemView.IsVisible = false;
        LoadingSpinner.IsVisible = installed.Betas.Count == 0;
        BetaList.Offset = default;
        await ShowAsync(installed, loading);

        var answer = await newer;
        if (loading.IsCancellationRequested)
            return;
        LoadingSpinner.IsVisible = false;
        if (answer is { IsSuccess: true, Value: { } list })
            await ShowAsync(list, loading);
        if (!loading.IsCancellationRequested)
            ProblemView.IsVisible = Betas.Count == 0;
    }

    private async Task ShowAsync(PackChangelog changelog, CancellationToken loading)
    {
        var cards = changelog.Betas.Select(beta => new ChangelogCard(changelog, beta)).ToList();
        // Newer betas come on top of what is there already
        var newer = Betas.Count == 0 ? 0 : cards.FindIndex(card => card.LooksLike(Betas[0]));
        if (newer < 0 || cards.Count - newer < Betas.Count || !Betas.Zip(cards.Skip(newer)).All(pair => pair.First.LooksLike(pair.Second)))
        {
            Betas.Clear();
            newer = 0;
        }
        for (var index = 0; index < newer; index++)
            Betas.Insert(index, cards[index]);

        while (Betas.Count < cards.Count && !loading.IsCancellationRequested)
        {
            foreach (var card in cards.Skip(Betas.Count).Take(BetasAtOnce).ToList())
                Betas.Add(card);
            // The window draws and answers in between
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        }
    }

    private void Retry_OnClick(object? sender, RoutedEventArgs e) => _ = RefreshAsync();
}
