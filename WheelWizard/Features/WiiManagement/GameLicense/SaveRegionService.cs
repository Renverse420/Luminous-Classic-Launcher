using System.IO.Abstractions;
using WheelWizard.DiscImages;
using WheelWizard.Models.Enums;
using WheelWizard.Settings;

namespace WheelWizard.WiiManagement.GameLicense;

public interface ISaveRegionService
{
    /// <summary>The regions that have an <c>rksys.dat</c> in the folder <paramref name="saveFolder"/> gives for them.</summary>
    List<MarioKartWiiEnums.Regions> GetAvailableRegions(Func<MarioKartWiiEnums.Regions, string?> saveFolder);

    /// <summary>The region of the Mario Kart Wii game file in the settings, or <c>None</c> when it can't be read.</summary>
    MarioKartWiiEnums.Regions GetGameFileRegion();

    /// <summary>
    /// The region whose save Dolphin will use: the game file's region when it can be read,
    /// otherwise the last used region, otherwise the first region that has a save.
    /// </summary>
    MarioKartWiiEnums.Regions ResolveActiveRegion(Func<MarioKartWiiEnums.Regions, string?> saveFolder);
}

public sealed class SaveRegionService(IFileSystem fileSystem, ISettingsManager settings, IDiscImageService discImages) : ISaveRegionService
{
    public List<MarioKartWiiEnums.Regions> GetAvailableRegions(Func<MarioKartWiiEnums.Regions, string?> saveFolder)
    {
        var validRegions = new List<MarioKartWiiEnums.Regions>();

        foreach (var region in Enum.GetValues<MarioKartWiiEnums.Regions>())
        {
            if (region == MarioKartWiiEnums.Regions.None)
                continue;

            var regionFolderPath = saveFolder(region);
            if (regionFolderPath is null || !fileSystem.Directory.Exists(regionFolderPath))
                continue;

            // Check if there is at least one .rksys file in the folder
            var rksysFiles = fileSystem.Directory.EnumerateFiles(regionFolderPath, "rksys.dat", SearchOption.TopDirectoryOnly);
            if (rksysFiles.Any())
                validRegions.Add(region);
        }
        //if no valid regions are found, add the none region
        if (validRegions.Count == 0)
            validRegions.Add(MarioKartWiiEnums.Regions.None);
        return validRegions;
    }

    public MarioKartWiiEnums.Regions GetGameFileRegion()
    {
        var info = discImages.ReadInfo(settings.Get<string>(settings.GAME_LOCATION));
        return info.IsSuccess ? GameRegion.FromGameId(info.Value.GameId) : MarioKartWiiEnums.Regions.None;
    }

    public MarioKartWiiEnums.Regions ResolveActiveRegion(Func<MarioKartWiiEnums.Regions, string?> saveFolder)
    {
        var gameRegion = GetGameFileRegion();
        if (gameRegion != MarioKartWiiEnums.Regions.None)
            return gameRegion;

        var lastRegion = settings.Get<MarioKartWiiEnums.Regions>(settings.GAME_REGION);
        return lastRegion != MarioKartWiiEnums.Regions.None ? lastRegion : GetAvailableRegions(saveFolder)[0];
    }
}
