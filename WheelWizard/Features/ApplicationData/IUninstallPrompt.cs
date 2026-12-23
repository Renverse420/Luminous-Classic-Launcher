namespace WheelWizard.ApplicationData;

/// <summary>Uninstalls the launcher, asking and reporting along the way.</summary>
public interface IUninstallPrompt
{
    /// <summary>Only comes back when the launcher was not uninstalled; otherwise this program ends.</summary>
    Task RunAsync();
}
