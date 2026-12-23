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
public sealed record PlacedLauncher(string ProgramPath, string? ShortcutError)
{
    /// <summary>The earlier data folder, when not all of it could be deleted. Everything was copied before.</summary>
    public string? LeftBehind { get; init; }

    /// <summary>The program that the new one replaces, and deletes when it starts.</summary>
    public string? ReplacedProgramPath { get; init; }
}

/// <summary>
/// Gives a downloaded launcher its place: installs it, or makes it portable. Asked at the first start; the settings can
/// make it portable later, and a portable one installed again.
/// </summary>
public interface ILauncherPlacement
{
    /// <summary>This program runs from wherever it was downloaded to, and can be installed or made portable.</summary>
    bool CanChoose { get; }

    /// <summary>This program was installed or made portable.</summary>
    bool IsPlaced { get; }

    /// <summary>This program is not portable, and can be made so.</summary>
    bool CanMakePortable { get; }

    /// <summary>This program is portable, and can be installed on this PC instead.</summary>
    bool CanInstall { get; }

    /// <summary>Dolphin or a pack's own program is running, which has files of the packs open.</summary>
    bool IsGameRunning { get; }

    bool CanMakeDesktopShortcut { get; }

    /// <summary>The launcher was installed and has shortcuts, which go when it becomes portable.</summary>
    bool HasShortcuts { get; }

    string SuggestFolder(LauncherPlacementMode mode);

    /// <summary>The folder to use when <paramref name="picked"/> was picked: a new one inside it, unless it is empty or the launcher's own.</summary>
    string FolderFor(string picked);

    /// <summary>What is wrong with using <paramref name="folder"/>, without touching it.</summary>
    OperationResult Check(LauncherPlacementMode mode, string folder);

    /// <summary>Whether the program is copied to <paramref name="folder"/>, so that the downloaded file is not needed anymore.</summary>
    bool CopiesProgramTo(string folder);

    /// <summary>Whether the data is moved to <paramref name="folder"/>, and not in it already.</summary>
    bool MovesDataTo(string folder);

    Task<OperationResult<PlacedLauncher>> PlaceAsync(
        LauncherPlacementMode mode,
        string folder,
        bool desktopShortcut,
        IProgress<double>? progress = null
    );

    /// <summary>Starts the program in its new place and closes this one.</summary>
    OperationResult Restart(PlacedLauncher placed);

    /// <summary>At the start: deletes the program that this one was made from, installed or portable.</summary>
    void RemoveReplacedProgram();
}
