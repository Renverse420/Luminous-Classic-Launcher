using System.IO.Abstractions;
using WheelWizard.ApplicationData;
using WheelWizard.Models.Enums;
using WheelWizard.Settings;

namespace WheelWizard.CustomDistributions;

/// <summary>
/// Where each pack lives. Every pack has its own root inside the data folder, laid out like an SD card's root (the pack's
/// folder, <c>Riivolution/&lt;xml&gt;</c>, the Wii launcher's folders); Dolphin gets that root as the Riivolution root, so
/// the XML's paths, its save folders included, all resolve inside it.
/// </summary>
public interface ICustomDistributionPaths
{
    /// <summary>The pack the toggle on Home has selected.</summary>
    PackDefinition ActivePack { get; }

    string PacksFolderPath { get; }
    string GetRootFolderPath(PackDefinition pack);

    /// <summary>The pack's Riivolution XML, in <c>Riivolution</c> or <c>riivolution</c> (whichever exists; the zips use the first).</summary>
    string GetXmlFilePath(PackDefinition pack);

    /// <summary>The pack's folder below its root: a beta of a pack that is out of beta is still in the betas' one.</summary>
    string GetPackFolderName(PackDefinition pack);

    string GetPackFolderPath(PackDefinition pack);
    string GetVersionFilePath(PackDefinition pack);
    string GetMyStuffFolderPath(PackDefinition pack);
    string GetLaunchJsonFilePath(PackDefinition pack);
    string GetDownloadFolderPath(PackDefinition pack);

    /// <summary>The files an install put into the pack's root, so a later install can take away the ones a newer beta dropped.</summary>
    string GetManifestFilePath(PackDefinition pack);

    PackXmlInfo? ReadXml(PackDefinition pack);
    PackVersion? ReadVersion(PackDefinition pack);

    /// <summary>
    /// The XML choice the user picked for the pack (1 = the first, "On"). One that the installed beta no longer has is its
    /// first: Beta 175 and v5 Beta 63 have only "On" left of four.
    /// </summary>
    int GetSaveChoice(PackDefinition pack);

    /// <summary>The folder holding <c>rksys.dat</c> for the region, as the picked choice's <c>savegame</c> line names it.</summary>
    string? GetSaveFolderPath(PackDefinition pack, MarioKartWiiEnums.Regions region);

    /// <summary>The active pack's root: the root folder its saves are below.</summary>
    string RootFolderPath { get; }

    string LaunchJsonFilePath { get; }
}

public sealed class CustomDistributionPaths(IApplicationDataLocation applicationData, IFileSystem fileSystem, ISettingsManager settings)
    : ICustomDistributionPaths
{
    public PackDefinition ActivePack => Packs.FromKey(settings.Get(settings.ACTIVE_PACK));

    public string PacksFolderPath => fileSystem.Path.Combine(applicationData.DirectoryPath, "Packs");

    public string GetRootFolderPath(PackDefinition pack) =>
        fileSystem.Path.Combine(PacksFolderPath, pack.Id == PackId.Classic ? "Classic" : "Luminous");

    public string GetXmlFilePath(PackDefinition pack)
    {
        var root = GetRootFolderPath(pack);
        foreach (var folder in new[] { "Riivolution", "riivolution" })
        {
            var path = fileSystem.Path.Combine(root, folder, pack.XmlFileName);
            if (fileSystem.File.Exists(path))
                return path;
        }

        return fileSystem.Path.Combine(root, "Riivolution", pack.XmlFileName);
    }

    public string GetPackFolderName(PackDefinition pack)
    {
        var root = GetRootFolderPath(pack);
        return
            pack.BetaPackFolder is { } betas
            && fileSystem.Directory.Exists(fileSystem.Path.Combine(root, betas))
            && !fileSystem.File.Exists(fileSystem.Path.Combine(root, pack.PackFolder, "Binaries", "Version.txt"))
            ? betas
            : pack.PackFolder;
    }

    public string GetPackFolderPath(PackDefinition pack) => fileSystem.Path.Combine(GetRootFolderPath(pack), GetPackFolderName(pack));

    public string GetVersionFilePath(PackDefinition pack) => fileSystem.Path.Combine(GetPackFolderPath(pack), "Binaries", "Version.txt");

    public string GetMyStuffFolderPath(PackDefinition pack) => fileSystem.Path.Combine(GetPackFolderPath(pack), "My Stuff");

    public string GetLaunchJsonFilePath(PackDefinition pack) =>
        fileSystem.Path.Combine(applicationData.DirectoryPath, pack.Id == PackId.Classic ? "Classic.json" : "Luminous.json");

    public string GetDownloadFolderPath(PackDefinition pack) =>
        fileSystem.Path.Combine(applicationData.DirectoryPath, "Downloads", pack.Id == PackId.Classic ? "Classic" : "Luminous");

    public string GetManifestFilePath(PackDefinition pack) =>
        fileSystem.Path.Combine(
            applicationData.DirectoryPath,
            pack.Id == PackId.Classic ? "Classic.manifest.json" : "Luminous.manifest.json"
        );

    public PackXmlInfo? ReadXml(PackDefinition pack)
    {
        try
        {
            var path = GetXmlFilePath(pack);
            return fileSystem.File.Exists(path) ? PackXml.Parse(fileSystem.File.ReadAllText(path)) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public PackVersion? ReadVersion(PackDefinition pack)
    {
        try
        {
            var path = GetVersionFilePath(pack);
            return fileSystem.File.Exists(path) ? PackVersionFile.Parse(fileSystem.File.ReadAllText(path)) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public int GetSaveChoice(PackDefinition pack)
    {
        var value = settings.Get(pack.Id == PackId.Classic ? settings.CLASSIC_SAVE_CHOICE : settings.LUMINOUS_SAVE_CHOICE);
        return ReadXml(pack)?.Choice(value).Number ?? Math.Max(1, value);
    }

    public string? GetSaveFolderPath(PackDefinition pack, MarioKartWiiEnums.Regions region)
    {
        var xml = ReadXml(pack);
        // Without the XML the pack is not installed; its first choice keeps the save here in both packs so far.
        var external = xml is null
            ? "/riivolution/save/RetroWFC_NoVR/{$__gameid}{$__region}"
            : xml.Choice(GetSaveChoice(pack)).SaveExternal;
        var relative = PackXmlInfo.ExpandSavePath(external, region);
        if (relative is null)
            return null;
        return ResolveCaseInsensitive(GetRootFolderPath(pack), relative);
    }

    public string RootFolderPath => GetRootFolderPath(ActivePack);

    public string LaunchJsonFilePath => GetLaunchJsonFilePath(ActivePack);

    /// <summary>
    /// The XML says <c>/riivolution/save/...</c> while the zips have <c>Riivolution/</c>: on a case-sensitive file system
    /// use whichever spelling of each folder already exists, so the app reads the save Dolphin writes.
    /// </summary>
    private string ResolveCaseInsensitive(string root, string relative)
    {
        var current = root;
        foreach (var part in relative.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var exact = fileSystem.Path.Combine(current, part);
            if (!fileSystem.Directory.Exists(exact) && fileSystem.Directory.Exists(current))
            {
                var match = fileSystem
                    .Directory.EnumerateDirectories(current)
                    .FirstOrDefault(dir => string.Equals(fileSystem.Path.GetFileName(dir), part, StringComparison.OrdinalIgnoreCase));
                if (match is not null)
                {
                    current = match;
                    continue;
                }
            }

            current = exact;
        }

        return current;
    }
}
