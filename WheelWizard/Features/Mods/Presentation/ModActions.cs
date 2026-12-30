using System.IO.Abstractions;
using Microsoft.Extensions.Logging;
using WheelWizard.ApplicationData.Placement;
using WheelWizard.CustomDistributions;
using WheelWizard.Mods.GameBanana;
using WheelWizard.Mods.Views;
using WheelWizard.Shared.Downloads;
using WheelWizard.Views.Components;
using WheelWizard.Views.Dialogs;

namespace WheelWizard.Mods.Presentation;

/// <summary>What the player does with mods, with the windows that belong to it: progress, the choice of a version, errors.</summary>
public sealed class ModActions(
    IModLibrary library,
    IModInstaller installer,
    IModPlacer placer,
    IMyStuffSetting setting,
    IModPrompts prompts,
    IGameBananaMods gameBanana,
    IModPictures pictures,
    ICustomDistributionPaths paths,
    ILauncherPlacement game,
    IFileSystem files,
    ILogger<ModActions> logger
)
{
    /// <summary>The picture of a mod from GameBanana, in the mod's folder.</summary>
    public const string PictureName = "picture";

    /// <param name="source">An archive, a folder or a file for the game.</param>
    public Task AddLocalAsync(string source)
    {
        var name = files.Directory.Exists(source)
            ? files.Path.GetFileName(source.TrimEnd('/', '\\'))
            : files.Path.GetFileNameWithoutExtension(source);
        return AddAsync(
            name,
            (window, cancel) =>
            {
                window.SetGoal(t("mods.adding", new { mod = name })).SetExtraText(t("mods.unpacking"));
                return installer.UnpackAsync(source, new(name), new Progress<int>(window.UpdateProgress), cancel);
            }
        );
    }

    /// <returns>Whether the mod is on the list now.</returns>
    public Task<bool> AddOnlineAsync(OnlineModDetails mod, OnlineModFile file) =>
        AddAsync(
            mod.Name,
            async (window, cancel) =>
            {
                window.SetGoal(t("mods.adding", new { mod = mod.Name }), file.Size / 1_000_000d);
                var installed = await gameBanana.InstallAsync(
                    mod,
                    file,
                    new Progress<DownloadProgress>(step =>
                    {
                        if (step.Retrying)
                            window.SetNote(step.RetryNote);
                        else
                            window.UpdateProgress(step.Percentage);
                        if (step.IsComplete)
                            window.EndDownload().SetExtraText(t("mods.unpacking"));
                    }),
                    cancel
                );
                if (installed.IsSuccess && mod.PictureUrls.Count > 0 && await pictures.GetAsync(mod.PictureUrls[0]) is { } picture)
                    KeepPicture(installed.Value, picture);
                return installed;
            }
        );

    /// <summary>Asks which of the mod's versions to use, and uses it.</summary>
    public async Task ChooseVersionAsync(InstalledMod mod)
    {
        if (
            await new ModVersionsWindow(mod).AskAsync() is { } chosen
            && await SucceedsAsync(library.Change(mod.Id, current => current with { Parts = chosen.Parts }))
        )
            await PlaceAsync();
    }

    /// <summary>Switches a mod on or off for a pack.</summary>
    public async Task<bool> SwitchAsync(InstalledMod mod, PackDefinition pack, bool isOn)
    {
        var changed = library.Change(
            mod.Id,
            current => current with { OnFor = [.. current.OnFor.Except([pack.Key]), .. isOn ? new[] { pack.Key } : []] }
        );
        if (!await SucceedsAsync(changed))
            return false;
        await PlaceAsync();
        return true;
    }

    public async Task MoveAsync(InstalledMod mod, int steps)
    {
        if (await SucceedsAsync(library.Move(mod, steps)))
            await PlaceAsync();
    }

    public async Task DeleteAsync(InstalledMod mod)
    {
        var isSure = await new YesNoWindow()
            .SetMainText(t("mods.delete_title", new { mod = mod.Name }))
            .SetExtraText(t("mods.delete_body"))
            .SetButtonText(t("mods.delete"), t("action.cancel"))
            .SetButtonTones(ActionButtonTone.Danger, ActionButtonTone.Secondary)
            .AwaitAnswer();
        if (isSure && await SucceedsAsync(library.Remove(mod)))
            await PlaceAsync();
    }

    /// <summary>Turns My Stuff on in the game, for the pack that is selected.</summary>
    public void TurnOnInGame()
    {
        // It writes its own settings back when it ends.
        if (game.IsGameRunning)
        {
            prompts.Tell(t("mods.close_the_game"), true);
            return;
        }

        var pack = paths.ActivePack;
        var result = setting.TurnOn(pack);
        prompts.Tell(result.IsSuccess ? t("mods.turned_on", new { pack = pack.Title }) : result.Error.Message, result.IsFailure);
    }

    private async Task<bool> AddAsync(string name, Func<ProgressWindow, CancellationToken, Task<OperationResult<InstalledMod>>> get)
    {
        using var cancel = new CancellationTokenSource();
        var window = new ProgressWindow(t("mods.adding", new { mod = name })).SetCancellationTokenSource(cancel);
        OperationResult<InstalledMod> result;
        try
        {
            window.Show();
            result = await get(window, cancel.Token);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception exception)
        {
            // From a click, so nobody else would catch it: the launcher would close.
            logger.LogError(exception, "The mod could not be added");
            result = new OperationError { Message = t("mods.unreadable", new { reason = exception.Message }), Exception = exception };
        }
        finally
        {
            window.Close();
        }

        if (!await SucceedsAsync(result.IsSuccess ? Ok() : result.Error))
            return false;
        var mod = result.Value;
        var chosen =
            cancel.IsCancellationRequested ? null
            : mod.HasVersions ? await new ModVersionsWindow(mod).AskAsync()
            : mod;
        var pack = paths.ActivePack;
        if (chosen is null || !await SucceedsAsync(library.Add(chosen with { OnFor = [pack.Key] })))
        {
            library.Discard(mod);
            return false;
        }

        await PlaceAsync();
        prompts.Tell(t("mods.is_on", new { mod = mod.Name, pack = pack.Title }));
        return true;
    }

    /// <summary>Right away, so that My Stuff shows what is on. While the game is open it waits for the next start: see <see cref="IModLaunch"/>.</summary>
    private async Task PlaceAsync()
    {
        if (game.IsGameRunning)
        {
            prompts.Tell(t("mods.next_start"), true);
            return;
        }

        // Both, because the order, the versions and what was deleted count for each.
        foreach (var pack in Packs.All)
            if (!await SucceedsAsync(await Task.Run(() => placer.Place(pack))))
                return;
    }

    private void KeepPicture(InstalledMod mod, byte[] picture)
    {
        try
        {
            files.File.WriteAllBytes(files.Path.Combine(library.GetFolderPath(mod), PictureName), picture);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "A mod's picture could not be kept");
        }
    }

    private static async Task<bool> SucceedsAsync(OperationResult result)
    {
        if (result.IsFailure)
            await new MessageBoxWindow()
                .SetMessageType(MessageBoxWindow.MessageType.Error)
                .SetTitleText(t("mods.error_title"))
                .SetInfoText(result.Error.Message)
                .ShowDialog();
        return result.IsSuccess;
    }
}
