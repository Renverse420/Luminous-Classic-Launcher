using System.IO.Abstractions;
using Avalonia.Automation;
using Avalonia.Interactivity;
using WheelWizard.ApplicationData.Placement;
using WheelWizard.Shared.Desktop.Storage;
using WheelWizard.Views.Dialogs.Base;

namespace WheelWizard.ApplicationData.Presentation;

/// <summary>Asks for the folder of a launcher that is made portable, and says what happens then.</summary>
public partial class PortableWindow : ModalContent
{
    private readonly ILauncherPlacement _placement;
    private readonly IFilePickerService _filePicker;
    private readonly IFileSystem _fileSystem;
    private readonly TaskCompletionSource<string?> _answer = new();
    private string _folder = string.Empty;

    public PortableWindow(ILauncherPlacement placement, IFilePickerService filePicker, IFileSystem fileSystem)
        : base("Luminous & Classic Launcher")
    {
        _placement = placement;
        _filePicker = filePicker;
        _fileSystem = fileSystem;
        InitializeComponent();
        IsDismissible = true;
        ShowFolder(placement.SuggestFolder(LauncherPlacementMode.Portable));
    }

    /// <summary>The folder to make it portable in, or <see langword="null"/> when that was cancelled.</summary>
    public Task<string?> ChooseFolderAsync()
    {
        Show();
        return _answer.Task;
    }

    private void ShowFolder(string folder)
    {
        _folder = folder;
        FolderText.Text = FolderDisplay.Breakable(folder);
        AutomationProperties.SetName(FolderText, folder);
        FreeSpaceText.Text = FolderDisplay.FreeSpace(_fileSystem, folder);
        FreeSpaceText.IsVisible = FreeSpaceText.Text is not null;
        NoteText.Text = string.Join(" ", Notes(folder));
        ShowError(_placement.Check(folder) is { IsFailure: true } check ? check.Error.Message : null);
    }

    private IEnumerable<string> Notes(string folder)
    {
        yield return _placement.MovesDataTo(folder) ? t("portable.note_moves") : t("portable.note_in_place");
        if (_placement.IsPlaced)
            yield return t("portable.note_shortcuts");
        else if (_placement.CopiesProgramTo(folder))
            yield return t("portable.note_start");
        yield return t("portable.note_own_files");
    }

    private void ShowError(string? message)
    {
        ErrorText.Text = message;
        ErrorText.IsVisible = message is not null;
        ConvertButton.IsEnabled = message is null;
    }

    private async void Change_OnClick(object? sender, RoutedEventArgs e)
    {
        var folders = await _filePicker.SelectFolderAsync(t("onboarding.place_folder_title_portable"));
        if (folders.Count == 0)
            return;
        if (StoragePaths.TryResolveLocalPath(folders[0]) is { Length: > 0 } picked)
            ShowFolder(_placement.FolderFor(picked));
        else
            ShowError(t("onboarding.place_error.no_access"));
    }

    private void Convert_OnClick(object? sender, RoutedEventArgs e)
    {
        _answer.TrySetResult(_folder);
        Close();
    }

    private void Cancel_OnClick(object? sender, RoutedEventArgs e) => Close();

    protected override void BeforeClose() => _answer.TrySetResult(null);
}
