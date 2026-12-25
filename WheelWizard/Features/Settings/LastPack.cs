using System.IO.Abstractions;
using System.Text.Json;
using WheelWizard.CustomDistributions;

namespace WheelWizard.Settings;

/// <summary>The pack that was selected last, for the start screen: it shows before the settings are loaded.</summary>
public static class LastPack
{
    // Far longer than a disk takes. A drive that has to wake up first would hold up the start screen for seconds.
    private static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(250);

    /// <summary>What <paramref name="reading"/> found, or Luminous when that is not known by now.</summary>
    public static PackId Take(Task<PackId> reading)
    {
        try
        {
            return reading.Wait(Limit) ? reading.Result : PackId.Luminous;
        }
        catch (AggregateException)
        {
            // The start itself fails for the same reason, and says so.
            return PackId.Luminous;
        }
    }

    /// <summary>Without readable settings it is Luminous, as for the setting itself.</summary>
    public static PackId Read(IFileSystem fileSystem, string dataFolder)
    {
        try
        {
            var config = fileSystem.Path.Combine(dataFolder, "config.json");
            if (!fileSystem.File.Exists(config))
                return PackId.Luminous;
            using var settings = JsonDocument.Parse(fileSystem.File.ReadAllText(config));
            return Packs.FromKey(settings.RootElement.TryGetProperty("ActivePack", out var pack) ? pack.GetString() : null).Id;
        }
        catch (Exception exception)
            when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return PackId.Luminous;
        }
    }
}
