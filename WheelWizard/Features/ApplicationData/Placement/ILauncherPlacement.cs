namespace WheelWizard.ApplicationData.Placement;

public enum LauncherPlacementMode
{
    /// <summary>In a folder of its own, with an entry in the Start menu (or the app menu on Linux).</summary>
    Installed,

    /// <summary>Everything in one folder, and nothing about it anywhere else.</summary>
    Portable,
}

/// <param name="ProgramPath">The program that now has to be started instead of this one.</param>
/// <param name="ShortcutError">Why its shortcuts could not be made; the launcher works without them.</param>
public sealed record PlacedLauncher(string ProgramPath, string? ShortcutError);

/// <summary>Gives a downloaded launcher its place: installs it, or makes it portable. Asked once, at the first start.</summary>
public interface ILauncherPlacement
{
    /// <summary>This program runs from wherever it was downloaded to, and can be installed or made portable.</summary>
    bool CanChoose { get; }

    /// <summary>This program was installed or made portable.</summary>
    bool IsPlaced { get; }

    bool CanMakeDesktopShortcut { get; }

    string SuggestFolder(LauncherPlacementMode mode);

    /// <summary>The folder to use when <paramref name="picked"/> was picked: a new one inside it, unless it is empty or the launcher's own.</summary>
    string FolderFor(string picked);

    /// <summary>What is wrong with using <paramref name="folder"/>, without touching it.</summary>
    OperationResult Check(string folder);

    /// <summary>Whether the program is copied to <paramref name="folder"/>, so that the downloaded file is not needed anymore.</summary>
    bool CopiesProgramTo(string folder);

    Task<OperationResult<PlacedLauncher>> PlaceAsync(LauncherPlacementMode mode, string folder, bool desktopShortcut);

    /// <summary>Starts the program in its new place and closes this one.</summary>
    OperationResult Restart(PlacedLauncher placed);
}
