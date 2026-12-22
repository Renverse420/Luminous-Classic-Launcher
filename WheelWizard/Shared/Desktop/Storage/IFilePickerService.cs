using Avalonia.Platform.Storage;

namespace WheelWizard.Shared.Desktop.Storage;

public interface IFilePickerService
{
    Task<List<string>> OpenFilePickerAsync(FilePickerFileType fileType, bool allowMultiple = true, string title = "Select Files");
    Task<string?> OpenSingleFileAsync(string title, IEnumerable<FilePickerFileType> fileTypes);
    Task<IReadOnlyList<IStorageFolder?>> SelectFolderAsync(string title, IStorageFolder? suggestedStartLocation = null);

    /// <summary>Opens the folder in the system's file manager.</summary>
    /// <returns><c>false</c> when nothing was opened, because Windows' File Explorer cannot see the folder.</returns>
    bool OpenFolderInFileManager(string folderPath);
    Task<string?> SaveFileAsync(
        string title,
        IEnumerable<FilePickerFileType> fileTypes,
        string defaultFileName = "untitled",
        IStorageFolder? suggestedStartLocation = null
    );
}
