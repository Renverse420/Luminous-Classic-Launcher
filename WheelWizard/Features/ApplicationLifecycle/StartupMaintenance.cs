using Microsoft.Extensions.Logging;
using WheelWizard.ApplicationData.Placement;
using WheelWizard.DolphinInstaller;
using WheelWizard.Onboarding;
using WheelWizard.Settings;

namespace WheelWizard.ApplicationLifecycle;

/// <summary>One-time and every-start housekeeping that has to finish before the first page decides what to show.</summary>
public interface IStartupMaintenance
{
    /// <param name="showStatus">Receives a short status line for slow work, or <see langword="null"/> once it is done; may be called from any thread.</param>
    Task RunAsync(Action<string?> showStatus, CancellationToken cancellationToken = default);
}

public sealed class StartupMaintenance(
    ILauncherPlacement placement,
    ILauncherUninstaller uninstaller,
    ILauncherShortcuts shortcuts,
    IPortablePaths portablePaths,
    IManagedDolphinService managedDolphin,
    IOnboardingService onboarding,
    ISettingsManager settings,
    ILogger<StartupMaintenance> logger
) : IStartupMaintenance
{
    /// <summary>Counted up whenever the launcher gets another icon.</summary>
    public const int IconNumber = 1;

    public async Task RunAsync(Action<string?> showStatus, CancellationToken cancellationToken = default)
    {
        try
        {
            await Task.Run(placement.RemoveReplacedProgram, cancellationToken);
            await Task.Run(portablePaths.Follow, cancellationToken);
            // A relocated data folder moves the managed Dolphin with it; the settings follow before anything reads them.
            await Task.Run(managedDolphin.SyncSettings, cancellationToken);
            onboarding.MarkCompletedIfAlreadySetUp();
            ShowNewIcon();
            // Counts the packs' files, which nothing has to wait for.
            _ = Task.Run(uninstaller.RefreshEntry, CancellationToken.None);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Startup maintenance failed: {Message}", exception.Message);
        }
        finally
        {
            showStatus(null);
        }
    }

    /// <summary>An update leaves the earlier icon on the desktop and in the menus until the system is told, once.</summary>
    private void ShowNewIcon()
    {
        // Without having noted it, every start would make the desktop draw its icons again.
        if (settings.Get(settings.SHOWN_ICON) == IconNumber || !settings.Set(settings.SHOWN_ICON, IconNumber))
            return;
        // For a new player there is no earlier one.
        if (!settings.Get(settings.ONBOARDING_COMPLETED))
            return;
        // Returns when the desktop is done, which nothing has to wait for.
        _ = Task.Run(() =>
        {
            if (shortcuts.RefreshIcon() is { IsFailure: true } failed)
                logger.LogWarning("The system may still show the launcher's earlier icon: {Message}", failed.Error.Message);
        });
    }
}
