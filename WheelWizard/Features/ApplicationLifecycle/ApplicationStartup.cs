using Microsoft.Extensions.Logging;
using WheelWizard.ApplicationData;
using WheelWizard.AutoUpdating;
using WheelWizard.CustomDistributions;
using WheelWizard.Launching;
using WheelWizard.Models.Enums;
using WheelWizard.Settings;
using WheelWizard.Shared.Processes;

namespace WheelWizard.ApplicationLifecycle;

public interface IApplicationStartup
{
    Task RunAsync(StartupOptions options, CancellationToken cancellationToken = default);

    /// <summary>Handles a later launch's <c>--launch</c> or <c>--uninstall</c> that was handed to this running instance.</summary>
    Task HandleActivationAsync(StartupOptions options, CancellationToken cancellationToken = default);
}

public sealed class ApplicationStartup(
    IAutoUpdaterSingletonService updates,
    IApplicationLiveUpdates liveUpdates,
    ISettingsManager settings,
    ICustomDistributionPaths paths,
    ILauncherProvider launchers,
    IUninstallPrompt uninstall,
    IApplicationProcess application,
    ILogger<ApplicationStartup> logger
) : IApplicationStartup
{
    public async Task RunAsync(StartupOptions options, CancellationToken cancellationToken = default)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (options.Uninstall)
            {
                // Started for nothing else, so it closes again when the launcher stays.
                await uninstall.RunAsync();
                application.Exit(0);
                return;
            }
            await updates.CheckForUpdatesAsync().WaitAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            liveUpdates.Start();
            cancellationToken.ThrowIfCancellationRequested();

            var pack = options.LaunchPack ?? (settings.Get<bool>(settings.LAUNCH_ON_STARTUP) ? paths.ActivePack : null);
            if (pack is not null)
                await LaunchOnStartupAsync(pack, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to initialize application: {Message}", exception.Message);
        }
    }

    public async Task HandleActivationAsync(StartupOptions options, CancellationToken cancellationToken = default)
    {
        try
        {
            if (options.Uninstall)
                await uninstall.RunAsync();
            else if (options.LaunchPack is { } pack)
                await LaunchOnStartupAsync(pack, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to handle a launch handed to this instance: {Message}", exception.Message);
        }
    }

    private async Task LaunchOnStartupAsync(PackDefinition pack, CancellationToken cancellationToken)
    {
        var launcher = launchers.GetLauncher(pack);
        var status = await launcher.GetCurrentStatus().WaitAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (status is WheelWizardStatus.OutOfDate)
        {
            var update = await launcher.Update().WaitAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (update.IsFailure)
            {
                logger.LogError(
                    update.Error.Exception,
                    "Failed to update {Game} before the startup launch: {Message}",
                    launcher.GameTitle,
                    update.Error.Message
                );
                return;
            }
        }
        else if (status is not (WheelWizardStatus.Ready or WheelWizardStatus.NoServerButInstalled))
        {
            logger.LogInformation(
                "Skipping the startup launch because {Game} is not ready to play ({Status}).",
                launcher.GameTitle,
                status
            );
            return;
        }

        var result = await launcher.Launch().WaitAsync(cancellationToken);
        if (result.IsFailure)
            logger.LogError(
                result.Error.Exception,
                "Failed to launch {Game} on startup: {Message}",
                launcher.GameTitle,
                result.Error.Message
            );
    }
}
