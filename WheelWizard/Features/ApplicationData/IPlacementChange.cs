using WheelWizard.ApplicationData.Placement;

namespace WheelWizard.ApplicationData;

/// <summary>Makes a launcher that is in use portable, or installs a portable one, asking and reporting along the way.</summary>
public interface IPlacementChange
{
    /// <summary>Lets the user pick the folder, moves everything there and starts the launcher from it.</summary>
    Task RunAsync(LauncherPlacementMode mode, Action<bool>? setBusy = null);
}
