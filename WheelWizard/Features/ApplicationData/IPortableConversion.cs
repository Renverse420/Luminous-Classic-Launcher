namespace WheelWizard.ApplicationData;

/// <summary>Makes a launcher that is in use portable, asking and reporting along the way.</summary>
public interface IPortableConversion
{
    /// <summary>Lets the user pick the folder, moves everything there and starts the launcher from it.</summary>
    Task RunAsync(Action<bool>? setBusy = null);
}
