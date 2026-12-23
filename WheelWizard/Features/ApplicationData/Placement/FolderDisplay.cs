using System.IO.Abstractions;
using WheelWizard.Shared.IO;

namespace WheelWizard.ApplicationData.Placement;

/// <summary>How a folder for the launcher is shown where one is chosen.</summary>
public static class FolderDisplay
{
    /// <summary>A long path is continued after a backslash, not after the drive's colon or in the middle of a name.</summary>
    public static string Breakable(string path) => path.Replace(":\\", ":\u2060\\").Replace("\\", "\\\u200B");

    /// <summary>"3.2 GB", or "45 MB" for less than that.</summary>
    public static string Size(long bytes) =>
        bytes >= 1024L * 1024 * 1024 ? $"{bytes / (1024d * 1024 * 1024):0.#} GB" : $"{bytes / (1024d * 1024):0} MB";

    /// <summary>"120.5 GB free on D:\", or <see langword="null"/> when the drive doesn't say.</summary>
    public static string? FreeSpace(IFileSystem fileSystem, string folder)
    {
        try
        {
            var drive = fileSystem.DriveContaining(folder);
            var size = Size(drive.AvailableFreeSpace);
            return t("onboarding.data_free_space", new { size, drive = drive.Name });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
