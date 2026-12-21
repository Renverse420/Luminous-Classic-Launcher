using System.IO.Abstractions;
using System.Text.Json;
using System.Text.Json.Serialization;
using WheelWizard.CustomDistributions;
using WheelWizard.Models.RRLaunchModels;
using WheelWizard.Settings;

namespace WheelWizard.Launching;

public interface IPackLaunchDescriptor
{
    /// <summary>Writes the pack's Dolphin launch file and returns its path.</summary>
    string GenerateLaunchJson(PackDefinition pack);
}

/// <summary>
/// Dolphin's <c>dolphin-game-mod-descriptor</c>: the game file, the pack's root as the Riivolution root, its XML, and the
/// XML's option turned to the save choice the user picked (which also turns the pack itself on).
/// </summary>
public sealed class PackLaunchDescriptor(IFileSystem fileSystem, ISettingsManager settings, ICustomDistributionPaths paths)
    : IPackLaunchDescriptor
{
    public string GenerateLaunchJson(PackDefinition pack)
    {
        var xml = paths.ReadXml(pack);
        var section = xml?.SectionName ?? pack.FallbackSection;
        var option = xml?.OptionName ?? pack.FallbackOption;
        var choice = xml?.Choice(paths.GetSaveChoice(pack)).Number ?? 1;

        var launchConfig = new LaunchConfig
        {
            BaseFile = fileSystem.Path.GetFullPath(settings.Get<string>(settings.GAME_LOCATION)),
            DisplayName = pack.Title,
            Riivolution = new()
            {
                Patches =
                [
                    new()
                    {
                        Options =
                        [
                            new()
                            {
                                Choice = choice,
                                OptionName = option,
                                SectionName = section,
                            },
                        ],
                        Root = fileSystem.Path.GetFullPath(paths.GetRootFolderPath(pack)),
                        Xml = fileSystem.Path.GetFullPath(paths.GetXmlFilePath(pack)),
                    },
                ],
            },
            Type = "dolphin-game-mod-descriptor",
            Version = 1,
        };

        var json = JsonSerializer.Serialize(
            launchConfig,
            new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            }
        );

        var path = paths.GetLaunchJsonFilePath(pack);
        fileSystem.Directory.CreateDirectory(fileSystem.Path.GetDirectoryName(path)!);
        fileSystem.File.WriteAllText(path, json);
        return path;
    }
}
