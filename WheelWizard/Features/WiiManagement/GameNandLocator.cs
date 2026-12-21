using WheelWizard.Dolphin.Paths;

namespace WheelWizard.WiiManagement;

public sealed record GameNand(string FolderPath);

/// <summary>The NAND the game reads its Wii data from (Miis, the packs' VR file): Dolphin's.</summary>
public interface IGameNandLocator
{
    GameNand Current { get; }
}

public sealed class GameNandLocator(IDolphinPaths dolphinPaths) : IGameNandLocator
{
    public GameNand Current => new(dolphinPaths.WiiFolderPath);
}
