using System.IO.Abstractions;
using Avalonia.Interactivity;
using WheelWizard.ApplicationData.Placement;
using WheelWizard.Shared.Desktop.Storage;
using WheelWizard.Shared.Platform;
using WheelWizard.Views.Dialogs.Base;

namespace WheelWizard.ApplicationData.Presentation;

public sealed record PlacementChoice(string Folder, bool DesktopShortcut);

/// <summary>Asks for the folder of a launcher that is made portable or installed, and says what happens then.</summary>
public partial class PlacementWindow : ModalContent
{
    private readonly ILauncherPlacement _placement;
    private readonly IFilePickerService _filePicker;
    private readonly IFileSystem _fileSystem;
    private readonly IRuntimeEnvironment _environment;
    private readonly TaskCompletionSource<PlacementChoice?> _answer = new();
    private LauncherPlacementMode _mode;
    private string _folder = string.Empty;

    public PlacementWindow(
        ILauncherPlacement placement,
        IFilePickerService filePicker,
        IFileSystem fileSystem,
        IRuntimeEnvironment environment
    )
        : base("Luminous & Classic Launcher")
    {
        _placement = placement;
        _filePicker = filePicker;
        _fileSystem = fileSystem;
        _environment = environment;
        InitializeComponent();
        IsDismissible = true;
    }

    private bool IsPortable => _mode == LauncherPlacementMode.Portable;

    /// <summary>Where to put the launcher, or <see langword="null"/> when that was cancelled.</summary>
    public Task<PlacementChoice?> ChooseAsync(LauncherPlacementMode mode)
    {
        _mode = mode;
        TitleText.Text = IsPortable ? t("portable.title") : t("installed.title");
        IntroductionText.Text = IsPortable ? t("portable.body") : t("installed.body");
        ConvertButton.Text = IsPortable ? t("portable.action") : t("onboarding.place_action");
        DesktopShortcutToggle.IsVisible = !IsPortable && _placement.CanMakeDesktopShortcut;
        ShowFolder(_placement.SuggestFolder(mode));
        Show();
        return _answer.Task;
    }

    private void ShowFolder(string folder)
    {
        _folder = folder;
        FolderText.Text = FolderDisplay.Breakable(folder);
        FreeSpaceText.Text = FolderDisplay.FreeSpace(_fileSystem, folder);
        FreeSpaceText.IsVisible = FreeSpaceText.Text is not null;
        NoteText.Text = string.Join(" ", IsPortable ? PortableNotes(folder) : InstalledNotes(folder));
        ShowError(_placement.Check(_mode, folder) is { IsFailure: true } check ? check.Error.Message : null);
    }

    private IEnumerable<string> PortableNotes(string folder)
    {
        yield return _placement.MovesDataTo(folder) ? t("portable.note_moves") : t("portable.note_in_place");
        if (_placement.HasShortcuts)
            yield return t("portable.note_shortcuts");
        if (!_placement.IsPlaced && _placement.CopiesProgramTo(folder))
            yield return t("portable.note_start");
        yield return t("portable.note_own_files");
    }

    private IEnumerable<string> InstalledNotes(string folder)
    {
        yield return _placement.MovesDataTo(folder) ? t("installed.note_moves") : t("portable.note_in_place");
        yield return _environment.IsWindows ? t("installed.note_start") : t("installed.note_start_linux");
        yield return t("portable.note_own_files");
    }

    private void ShowError(string? message)
    {
        ErrorText.Text = message;
        ErrorText.IsVisible = message is not null;
        // What would happen is of no use where it can't.
        NoteText.IsVisible = message is null;
        ConvertButton.IsEnabled = message is null;
    }

    private async void Change_OnClick(object? sender, RoutedEventArgs e)
    {
        var folders = await _filePicker.SelectFolderAsync(
            IsPortable ? t("onboarding.place_folder_title_portable") : t("onboarding.place_folder_title")
        );
        if (folders.Count == 0)
            return;
        if (StoragePaths.TryResolveLocalPath(folders[0]) is { Length: > 0 } picked)
            ShowFolder(_placement.FolderFor(picked));
        else
            ShowError(t("onboarding.place_error.no_access"));
    }

    private void Convert_OnClick(object? sender, RoutedEventArgs e)
    {
        _answer.TrySetResult(new(_folder, DesktopShortcutToggle is { IsVisible: true, IsChecked: true }));
        Close();
    }

    private void Cancel_OnClick(object? sender, RoutedEventArgs e) => Close();

    protected override void BeforeClose() => _answer.TrySetResult(null);
}
