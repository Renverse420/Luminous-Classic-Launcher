using WheelWizard.DolphinInstaller;

namespace WheelWizard.Launching;

public enum DolphinVersionAction
{
    Cancel,
    Update,
    PlayAnyway,
}

public enum DolphinFolderAction
{
    Cancel,
    UseOther,
    PlayAnyway,
}

public interface IDolphinLaunchPresentation
{
    Task ShowUnverifiedVersionAsync();
    Task<DolphinVersionAction> ChooseOutdatedVersionActionAsync(string? version);

    /// <summary>Dolphin can't save in its folder: offers another one.</summary>
    Task<DolphinFolderAction> ChooseFolderActionAsync(string folder, DolphinFolder other);
    void OpenUpdateInstructions(bool bundled);
    Task RunUpdateAsync(Func<IProgress<int>, Task<OperationResult>> update);
    void ShowLaunchFailure(string reason);
}
