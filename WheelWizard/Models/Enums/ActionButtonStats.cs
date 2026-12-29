namespace WheelWizard.Models.Enums;

public enum WheelWizardStatus
{
    Loading,
    NoServer,
    NoDolphinExtension,
    NoDolphin,
    ConfigNotFinished,
    NotInstalled,
    NoServerButInstalled,
    OutOfDate,

    /// <summary>The newest beta, and tracks came out after it that its folder doesn't have yet.</summary>
    NewTracks,
    Ready,
}
