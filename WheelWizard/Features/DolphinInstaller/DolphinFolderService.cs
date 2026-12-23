using System.IO.Abstractions;
using WheelWizard.Dolphin.Discovery;
using WheelWizard.Dolphin.Paths;
using WheelWizard.Settings;
using WheelWizard.Shared.IO;
using WheelWizard.Shared.Platform;

namespace WheelWizard.DolphinInstaller;

/// <summary>A folder for Dolphin's settings and saves. A new one is made when it is used.</summary>
public sealed record DolphinFolder(string Path, bool IsNew);

public interface IDolphinFolderService
{
    /// <summary>
    /// Whether Dolphin can save in this folder. Where it isn't allowed to (Program Files, a folder an antivirus protects) it
    /// starts anyway, only says "Failed to write BT.DINF to SYSCONF", and loses the player's progress and settings.
    /// </summary>
    bool CanSave(string folder);

    /// <summary>Whether this is the folder of the Dolphin program, easily picked in place of the one with its settings and saves.</summary>
    bool IsProgramFolder(string folder);

    /// <summary>Whether Dolphin saved something in this folder before.</summary>
    bool HasData(string folder);

    /// <summary>The folder where the player's Dolphin keeps its data, or else one of the launcher's own; null when there is no other.</summary>
    DolphinFolder? FindInsteadOf(string? folder);

    /// <summary>Dolphin uses this folder from now on. A new one gets the Miis, saves and controller settings of the one it replaces.</summary>
    Task<OperationResult> UseAsync(DolphinFolder folder, string? insteadOf);
}

public sealed class DolphinFolderService(
    ISettingsManager settings,
    IDolphinPaths paths,
    IDolphinDiscoveryService discovery,
    IManagedDolphinService managedDolphin,
    IFileSystem fileSystem,
    IRuntimeEnvironment environment
) : IDolphinFolderService
{
    private const string WindowsProgram = "Dolphin.exe";

    public bool CanSave(string folder)
    {
        // A Flatpak and what runs outside of it don't have access to the same folders, so there it says nothing about Dolphin.
        if (environment.IsLinux || string.IsNullOrWhiteSpace(folder))
            return true;
        if (!fileSystem.Directory.Exists(folder))
            return CanSave(fileSystem.Path.GetDirectoryName(folder) ?? "");

        try
        {
            string[] places = [folder, In(folder, "Config"), In(folder, "Wii"), In(folder, "Wii", "shared2", "sys")];
            foreach (var place in places.Where(fileSystem.Directory.Exists))
            {
                using var probe = fileSystem.FileStream.New(
                    In(place, $"launcher-{Guid.NewGuid():N}.tmp"),
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 1,
                    FileOptions.DeleteOnClose
                );
            }
            return true;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    public bool IsProgramFolder(string folder) =>
        !HasData(folder) && (fileSystem.File.Exists(In(folder, WindowsProgram)) || fileSystem.Directory.Exists(In(folder, "Dolphin.app")));

    public bool HasData(string folder) => fileSystem.Directory.Exists(WiiFolderOf(folder));

    // The folder in use can have its NAND somewhere else.
    private string WiiFolderOf(string folder) => IsInUse(folder) ? paths.WiiFolderPath : In(folder, "Wii");

    private bool IsInUse(string folder) =>
        settings.Get(settings.USER_FOLDER_PATH) is { Length: > 0 } inUse && fileSystem.Path.PathsEqual(folder, inUse);

    public DolphinFolder? FindInsteadOf(string? folder)
    {
        var program = folder is null ? null : In(folder, WindowsProgram);
        var location = fileSystem.File.Exists(program) ? program : settings.Get(settings.DOLPHIN_LOCATION);
        if (discovery.FindUserDirectory(location, string.Empty) is { Length: > 0 } found && IsBetter(found))
            return new(found, IsNew: false);
        return IsBetter(managedDolphin.UserFolderPath)
            ? new(managedDolphin.UserFolderPath, IsNew: !HasData(managedDolphin.UserFolderPath))
            : null;

        bool IsBetter(string other) => (folder is null || !fileSystem.Path.PathsEqual(other, folder)) && CanSave(other);
    }

    public async Task<OperationResult> UseAsync(DolphinFolder folder, string? insteadOf)
    {
        var previous = settings.Get(settings.USER_FOLDER_PATH);
        // Looked up before the switch, which decides what is in use.
        var oldWii = folder.IsNew && insteadOf is not null && HasData(insteadOf) ? WiiFolderOf(insteadOf) : null;

        try
        {
            fileSystem.Directory.CreateDirectory(folder.Path);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
            return exception;
        }

        if (!settings.Set(settings.USER_FOLDER_PATH, folder.Path))
            return Fail(t("onboarding.dolphin_user_folder_invalid"));

        if (oldWii is not null)
        {
            var copied = await Task.Run(() => managedDolphin.ImportUserData(oldWii, In(insteadOf!, "Config")));
            if (copied.IsFailure)
            {
                // Half a copy would pass for the player's data the next time.
                await Task.Run(() => TryDelete(In(folder.Path, "Wii")));
                settings.Set(settings.USER_FOLDER_PATH, previous);
                return copied;
            }
        }

        // The managed Dolphin takes its own folder at every start.
        if (managedDolphin.IsActive && !fileSystem.Path.PathsEqual(folder.Path, managedDolphin.UserFolderPath))
            managedDolphin.Deactivate();
        return Ok();
    }

    private void TryDelete(string folder)
    {
        try
        {
            if (fileSystem.Directory.Exists(folder))
                fileSystem.Directory.Delete(folder, recursive: true);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
            // The error of the copy is the one to show.
        }
    }

    private string In(params string[] parts) => fileSystem.Path.Combine(parts);
}
