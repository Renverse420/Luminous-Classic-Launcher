using System.IO.Abstractions;
using WheelWizard.CustomDistributions;
using WheelWizard.Dolphin.Paths;
using WheelWizard.Native;
using WheelWizard.Settings;
using WheelWizard.Shared.Platform;
using WheelWizard.Shared.Processes;
using WheelWizard.WiiManagement.Controllers;

namespace WheelWizard.Launching;

public interface IPackLaunchService
{
    Task<OperationResult> LaunchAsync(PackDefinition pack);
}

public interface ILaunchPrompts
{
    Task ShowLaunchWarningAsync(OperationError error);
}

public sealed class PackLaunchService(
    ISettingsManager settings,
    IFileSystem fileSystem,
    IDolphinLaunchService dolphin,
    IWiiRemoteConfigurationService remotes,
    IDolphinPaths dolphinPaths,
    ICustomDistributionPaths paths,
    IPackLaunchDescriptor descriptor,
    IRuntimeEnvironment environment,
    INativeMiis nativeMiis
) : IPackLaunchService
{
    private string QuotePath(string path) => ShellQuoting.QuoteArgument(path, environment.IsWindows);

    public async Task<OperationResult> LaunchAsync(PackDefinition pack)
    {
        try
        {
            // The Play button is off without a game file, so this only happens when it went missing meanwhile.
            if (!fileSystem.File.Exists(settings.Get<string>(settings.GAME_LOCATION)))
                return Fail(t("message_warning.not_find_game.extra"));
            if (!fileSystem.File.Exists(paths.GetXmlFilePath(pack)))
                return Fail($"{pack.Title} is not installed.");

            // Check first so a blocked launch does not kill Dolphin.
            var preflightResult = await dolphin.PreflightDolphinAsync();
            if (preflightResult.IsFailure)
                return preflightResult.Error;

            // The game reads the list of Miis when it starts, and a license can have one that isn't in there yet
            if (!nativeMiis.BringBack())
                return Fail(
                    "Dolphin is still open. Please close it, so that the Miis you made in the native version can be added to Dolphin's."
                );

            if (settings.Get<bool>(settings.FORCE_WIIMOTE))
                remotes.SetVirtualRemoteEnabled(dolphinPaths.ConfigFolderPath, false);

            var json = descriptor.GenerateLaunchJson(pack);
            var dolphinLaunchType = settings.Get<bool>(settings.LAUNCH_WITH_DOLPHIN) ? "" : "-b";
            var dolphinLaunchResult = await dolphin.LaunchDolphin(
                $"{dolphinLaunchType} -e {QuotePath(fileSystem.Path.GetFullPath(json))} --config=Dolphin.Core.EnableCheats=False --config=Achievements.Achievements.Enabled=False",
                preflightResult: preflightResult
            );
            if (dolphinLaunchResult.IsFailure)
                return dolphinLaunchResult.Error;

            return Ok();
        }
        catch (Exception ex)
        {
            return new OperationError { Message = $"Failed to launch {pack.Title}: {ex.Message}", Exception = ex };
        }
    }
}
