using WheelWizard.ApplicationData.Placement;
using WheelWizard.CustomDistributions;

namespace WheelWizard.Mods;

/// <summary>What the mods need before the game starts.</summary>
public interface IModLaunch
{
    /// <summary>
    /// Puts the mods that are on into the pack. When the game's My Stuff setting would hide them, asks whether to turn it on.
    /// </summary>
    /// <returns>A failure when the mods could not be put in place: the player should know before a game without them starts.</returns>
    Task<OperationResult> PrepareAsync(PackDefinition pack);
}

/// <summary>What the launcher asks and tells the player about their mods.</summary>
public interface IModPrompts
{
    /// <summary>Asks whether the game's My Stuff setting may be changed for the mods.</summary>
    Task<bool> AskToTurnOnAsync(PackDefinition pack, MyStuffMode now);

    /// <summary>A short note at the edge of the window, which goes away by itself.</summary>
    void Tell(string text, bool isWarning = false);
}

public sealed class ModLaunch(IModPlacer placer, IMyStuffSetting setting, IModPrompts prompts, ILauncherPlacement game) : IModLaunch
{
    public async Task<OperationResult> PrepareAsync(PackDefinition pack)
    {
        var placed = await Task.Run(() => placer.Place(pack));
        if (placed.IsFailure)
            return placed;
        // Unknown before the pack's first start: the game makes the file then, and the mods page says what to do.
        // A game that is open would write its own settings back.
        if (setting.Read(pack) is not { } mode || mode == MyStuffMode.FromPack || game.IsGameRunning)
            return Ok();
        if (placer.GetPlan(pack).Files.Count == 0 || !await prompts.AskToTurnOnAsync(pack, mode))
            return Ok();
        return setting.TurnOn(pack);
    }
}
