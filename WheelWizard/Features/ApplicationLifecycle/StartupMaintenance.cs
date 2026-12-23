using Microsoft.Extensions.Logging;
using WheelWizard.ApplicationData.Placement;
using WheelWizard.DolphinInstaller;
using WheelWizard.Onboarding;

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
    IPortablePaths portablePaths,
    IManagedDolphinService managedDolphin,
    IOnboardingService onboarding,
    ILogger<StartupMaintenance> logger
) : IStartupMaintenance
{
    public async Task RunAsync(Action<string?> showStatus, CancellationToken cancellationToken = default)
    {
        try
        {
            await Task.Run(placement.RemoveReplacedProgram, cancellationToken);
            await Task.Run(portablePaths.Follow, cancellationToken);
            // A relocated data folder moves the managed Dolphin with it; the settings follow before anything reads them.
            await Task.Run(managedDolphin.SyncSettings, cancellationToken);
            onboarding.MarkCompletedIfAlreadySetUp();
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
}
