using System.IO.Abstractions;
using Microsoft.Extensions.Logging;
using WheelWizard.Settings;
using WheelWizard.Settings.Types;
using WheelWizard.Shared.IO;

namespace WheelWizard.ApplicationData.Placement;

/// <summary>
/// Keeps a portable launcher working after its folder was moved, or when its USB stick has another drive letter today: the
/// settings hold full paths, and those into the folder or beside it have to follow.
/// </summary>
public interface IPortablePaths
{
    void Follow();

    /// <summary>The same right after everything was moved from <paramref name="before"/> to <paramref name="folder"/>.</summary>
    void Follow(string before, string folder);
}

public sealed class PortablePaths(
    ISettingsManager settings,
    IApplicationDataLocation applicationData,
    IFileSystem fileSystem,
    ILogger<PortablePaths> logger
) : IPortablePaths
{
    public void Follow()
    {
        if (applicationData.PortableFolderPath is not { } folder || settings.SettingsFileUnreadable)
            return;

        var before = settings.Get(settings.PORTABLE_FOLDER);
        if (before == folder)
            return;
        if (!string.IsNullOrWhiteSpace(before))
        {
            logger.LogInformation("The portable launcher was moved from {Before} to {Folder}", before, folder);
            Follow(before, folder);
        }

        settings.Set(settings.PORTABLE_FOLDER, folder);
    }

    public void Follow(string before, string folder)
    {
        // Whether a user folder is valid depends on the Dolphin it belongs to, so that one goes first.
        Follow(settings.DOLPHIN_LOCATION, before, folder);
        Follow(settings.USER_FOLDER_PATH, before, folder);
        Follow(settings.GAME_LOCATION, before, folder);
    }

    private void Follow(Setting<string> setting, string before, string folder)
    {
        var path = setting.HasUnavailableValue ? setting.UnavailableValue : settings.Get(setting);
        // Something that is still in its place did not move along.
        if (string.IsNullOrWhiteSpace(path) || !fileSystem.Path.IsPathRooted(path) || Exists(path))
            return;
        foreach (var candidate in Candidates(path, before, folder))
        {
            if (!Exists(candidate) || !settings.Set(setting, candidate))
                continue;
            logger.LogInformation("{Setting} moved along: {Path}", setting.Name, candidate);
            return;
        }
    }

    private bool Exists(string path) => fileSystem.File.Exists(path) || fileSystem.Directory.Exists(path);

    /// <summary>
    /// Where a path may be now. What was in the launcher's folder is still in it. What was beside it moved the same way: with
    /// E:\Games\Launcher now being F:\Games\Launcher, E:\ became F:\.
    /// </summary>
    public IEnumerable<string> Candidates(string path, string before, string folder)
    {
        while (true)
        {
            if (fileSystem.Path.IsDescendantPath(path, before))
                yield return fileSystem.Path.Combine(folder, fileSystem.Path.GetRelativePath(before, path));

            var sameName = fileSystem.Path.GetFileName(before) is { Length: > 0 } name && name == fileSystem.Path.GetFileName(folder);
            if (
                !sameName
                || fileSystem.Path.GetDirectoryName(before) is not { } parentBefore
                || fileSystem.Path.GetDirectoryName(folder) is not { } parent
            )
                yield break;
            (before, folder) = (parentBefore, parent);
        }
    }
}
