using System.IO.Abstractions;
using System.Text.Json;
using WheelWizard.Shared.IO;
using WheelWizard.Shared.Platform;

namespace WheelWizard.ApplicationData;

/// <summary>
/// Where this user's launcher keeps its data when it is not portable. A portable one has a place of its own for that, but has
/// to know this one before it is installed.
/// </summary>
public interface IInstalledDataLocation
{
    /// <summary>The saved data folder, or <see langword="null"/> when none is saved.</summary>
    string? Saved { get; }

    void Save(string? folder);

    /// <summary>The data folder of a launcher that was set up on this PC, otherwise <see langword="null"/>.</summary>
    string? FindInUse();
}

public sealed class InstalledDataLocation(IFileSystem fileSystem, IRuntimeEnvironment environment, IApplicationDataLocationStore store)
    : IInstalledDataLocation
{
    public string? Saved => store.Load() is { Length: > 0 } folder ? folder : null;

    public void Save(string? folder) => store.Save(folder);

    public string? FindInUse()
    {
        var usual = new ApplicationDataDirectories(fileSystem, environment, ignorePortable: true).DefaultDirectoryPath;
        return ((string?[])[Saved, usual]).FirstOrDefault(folder => folder is not null && WasSetUp(folder));
    }

    /// <summary>The program also makes the folder when it was only opened once.</summary>
    private bool WasSetUp(string folder)
    {
        try
        {
            var config = fileSystem.Path.Combine(folder, "config.json");
            if (!fileSystem.File.Exists(config))
                return false;
            using var settings = JsonDocument.Parse(fileSystem.File.ReadAllText(config));
            return settings.RootElement.TryGetProperty("OnboardingCompleted", out var completed)
                && completed.ValueKind == JsonValueKind.True;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            // Someone's settings all the same, only not readable now.
            return true;
        }
    }
}
