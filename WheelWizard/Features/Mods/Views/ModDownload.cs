using System.ComponentModel;
using WheelWizard.Mods.GameBanana;

namespace WheelWizard.Mods.Views;

/// <summary>One of a mod's downloads. What it brings for the packs is known a moment later: GameBanana is asked for the names inside.</summary>
public sealed class ModDownload(OnlineModFile file, bool isAdded = false) : INotifyPropertyChanged
{
    private bool _isKnown;
    private bool _isAdded = isAdded;
    private bool _isBeingAdded;
    private ModContent? _content;

    public event PropertyChangedEventHandler? PropertyChanged;

    public OnlineModFile File => file;
    public bool IsUseful => _content is { FileCount: > 0, IsTooLarge: false } && file.IsClean;
    public bool IsUseless => _isKnown && !IsUseful && (_content is not null || !file.IsClean);

    /// <summary>Without an answer from GameBanana it can be tried; the launcher looks again after the download.</summary>
    public bool CanAdd => _isKnown && !IsUseless && !_isAdded && !_isBeingAdded;

    public string ButtonText => _isAdded ? t("mods.added") : t("mods.add_size", new { size = SizeText(file.Size) });

    public string Verdict
    {
        get
        {
            if (!file.IsClean)
                return t("mods.virus_scan_short");
            if (!_isKnown)
                return t("mods.looking");
            if (_content is null)
                return t("mods.content_unknown");
            if (_content.FileCount == 0)
                return t(
                    _content.Unused > 0 ? "mods.verdict_only_unknown"
                    : _content.Tracks > 0 ? "mods.verdict_only_tracks"
                    : "mods.verdict_nothing"
                );
            if (_content.IsTooLarge)
                return t("mods.too_many_files");
            var works = ModRow.Summarize([.. _content.Suggest().SelectMany(part => part.Files).Select(found => found.Game)]);
            return string.Join('\n', new[] { works }.Concat(ModRow.LeftOut(_content.Unused, _content.Tracks)));
        }
    }

    public void SetContent(ModContent? content)
    {
        _content = content;
        _isKnown = true;
        PropertyChanged?.Invoke(this, new(null));
    }

    /// <summary>Until the files are in place, which can take longer than the window with the progress is open.</summary>
    public async Task AddAsync(Func<Task<bool>> add)
    {
        _isBeingAdded = true;
        PropertyChanged?.Invoke(this, new(null));
        try
        {
            _isAdded = await add();
        }
        finally
        {
            _isBeingAdded = false;
            PropertyChanged?.Invoke(this, new(null));
        }
    }

    public static string SizeText(long bytes) => bytes < 1_000_000 ? $"{Math.Max(1, bytes / 1000)} KB" : $"{bytes / 1_000_000d:0.#} MB";
}
