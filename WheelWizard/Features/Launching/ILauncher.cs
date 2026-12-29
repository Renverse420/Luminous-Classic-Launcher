using WheelWizard.Models.Enums;
using WheelWizard.TrackUpdates;

namespace WheelWizard.Launching;

public interface ILauncher
{
    public string GameTitle { get; }
    public Task<OperationResult> Launch();
    public Task<OperationResult> Install();
    public Task<OperationResult> Update();
    public Task<WheelWizardStatus> GetCurrentStatus();

    /// <summary>
    /// The newest tracks, if the pack's folder doesn't have them yet; otherwise, and when the server doesn't answer, <see langword="null"/>.
    /// </summary>
    public Task<TrackUpdate?> FindNewTracks();

    /// <summary>Brings those tracks into the pack's folder, in a progress window. <see cref="Launch"/> does it too, before the game starts.</summary>
    public Task<OperationResult> UpdateTracks(TrackUpdate update);
}
