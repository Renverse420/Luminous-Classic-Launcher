using System.IO.Abstractions;
using System.IO.Hashing;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using WheelWizard.CustomDistributions;
using WheelWizard.Settings;
using WheelWizard.Shared.IO;

namespace WheelWizard.Mods;

/// <summary>Brings the mods into the packs: into the My Stuff folder, which the game looks into when its setting says so.</summary>
public interface IModPlacer
{
    /// <summary>What the mods that are on do in this pack. Changes nothing.</summary>
    ModPlan GetPlan(PackDefinition pack);

    /// <summary>
    /// Makes My Stuff hold the mods that are on for this pack, and none of the others. What the player put there stays as it is.
    /// Does nothing while the pack is not installed.
    /// </summary>
    OperationResult Place(PackDefinition pack);
}

public sealed class ModPlacer(IModLibrary library, ICustomDistributionPaths paths, IFileSystem files, ILogger<ModPlacer> logger)
    : IModPlacer
{
    // Drives with an old file system (USB sticks) keep times to two seconds.
    private static readonly TimeSpan TimePrecision = TimeSpan.FromSeconds(2.5);
    private const string UnfinishedType = ".mod-new";
    private readonly object _sync = new();

    /// <summary>A file the launcher put into My Stuff. The time and the hash tell whether it still is that file.</summary>
    private sealed record PlacedFile(string Name, string Mod, string Part, string File, long Size, DateTime TimeUtc, string Hash);

    public ModPlan GetPlan(PackDefinition pack)
    {
        lock (_sync)
        {
            try
            {
                return Decide(pack, ReadPlaced(pack), Look(pack)).Plan;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(exception, "My Stuff could not be read");
                return ModPlan.For(pack.Key, library.Mods, []);
            }
        }
    }

    public OperationResult Place(PackDefinition pack)
    {
        // An unreadable list says nothing about what the player wants: leave everything where it is.
        if (paths.ReadVersion(pack) is null || library.IsUnreadable)
            return Ok();
        lock (_sync)
        {
            try
            {
                return PlaceFiles(pack);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                logger.LogError(exception, "The mods could not be put into My Stuff");
                return new OperationError { Message = t("mods.not_placed", new { reason = exception.Message }), Exception = exception };
            }
        }
    }

    private OperationResult PlaceFiles(PackDefinition pack)
    {
        var present = Look(pack);
        var (plan, placed) = Decide(pack, ReadPlaced(pack), present);
        var folder = paths.GetMyStuffFolderPath(pack);
        var obsolete = placed.Values.Where(file => !plan.Files.ContainsKey(file.Name)).ToList();
        var missing = plan
            .Files.Select(entry =>
                (
                    Name: entry.Key,
                    Source: files.Path.Combine(library.GetFolderPath(entry.Value.Mod), entry.Value.Part.Folder, entry.Value.File),
                    From: entry.Value
                )
            )
            .Where(file => files.File.Exists(file.Source) && !IsCurrent(placed.GetValueOrDefault(file.Name), file.From, file.Source))
            .ToList();
        if (obsolete.Count == 0 && missing.Count == 0)
            return Ok();
        if (files.LacksSpace(folder, missing.Sum(file => files.FileInfo.New(file.Source).Length)))
            return DriveExtensions.DiskFull();

        files.Directory.CreateDirectory(folder);
        foreach (var unfinished in files.Directory.EnumerateFiles(folder, "*" + UnfinishedType).ToList())
            files.File.Delete(unfinished);

        // Noted before it happens: if this ends halfway, no file of a mod must look like one of the player's.
        foreach (var file in missing)
        {
            var info = files.FileInfo.New(file.Source);
            placed[file.Name] = new(
                file.Name,
                file.From.Mod.Id,
                file.From.Part.Folder,
                file.From.File,
                info.Length,
                info.LastWriteTimeUtc,
                Hash(file.Source)
            );
        }

        WritePlaced(pack, placed.Values);
        foreach (var file in obsolete)
        {
            files.File.Delete(present[file.Name]);
            placed.Remove(file.Name);
        }

        foreach (var file in missing)
        {
            var target = files.Path.Combine(folder, file.Name);
            files.File.Copy(file.Source, target + UnfinishedType, overwrite: true);
            files.File.SetLastWriteTimeUtc(target + UnfinishedType, placed[file.Name].TimeUtc);
            // The same name in other letters is another file on Linux.
            if (present.TryGetValue(file.Name, out var earlier) && earlier != target)
                files.File.Delete(earlier);
            files.File.Move(target + UnfinishedType, target, overwrite: true);
        }

        WritePlaced(pack, placed.Values);
        logger.LogInformation(
            "{Pack}: {Added} files of mods put into My Stuff, {Removed} taken away",
            pack.Title,
            missing.Count,
            obsolete.Count
        );
        return Ok();
    }

    /// <summary>The files in My Stuff itself; the game does not look into folders there.</summary>
    private Dictionary<string, string> Look(PackDefinition pack)
    {
        var folder = paths.GetMyStuffFolderPath(pack);
        var present = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!files.Directory.Exists(folder))
            return present;
        foreach (var file in files.Directory.EnumerateFiles(folder))
            present.TryAdd(files.Path.GetFileName(file), file);
        return present;
    }

    private (ModPlan Plan, Dictionary<string, PlacedFile> Placed) Decide(
        PackDefinition pack,
        Dictionary<string, PlacedFile> noted,
        Dictionary<string, string> present
    )
    {
        // One the player replaced since is theirs now; one they deleted comes back with the mod.
        var placed = noted
            .Where(entry => present.TryGetValue(entry.Key, out var path) && IsStill(entry.Value, path))
            .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.OrdinalIgnoreCase);
        var own = present.Keys.Where(name => !placed.ContainsKey(name) && !name.EndsWith(UnfinishedType, StringComparison.Ordinal));
        return (ModPlan.For(pack.Key, library.Mods, own), placed);
    }

    private bool IsStill(PlacedFile noted, string path)
    {
        var info = files.FileInfo.New(path);
        if (info.Length != noted.Size)
            return false;
        // Moving the launcher's folder can change the times, but not what is in a file.
        return (info.LastWriteTimeUtc - noted.TimeUtc).Duration() <= TimePrecision || Hash(path) == noted.Hash;
    }

    private bool IsCurrent(PlacedFile? placed, PlannedFile from, string source)
    {
        if (placed is null || placed.Mod != from.Mod.Id || placed.Part != from.Part.Folder || placed.File != from.File)
            return false;
        var info = files.FileInfo.New(source);
        return info.Length == placed.Size && (info.LastWriteTimeUtc - placed.TimeUtc).Duration() <= TimePrecision;
    }

    private string Hash(string path)
    {
        using var stream = files.File.OpenRead(path);
        var hash = new XxHash128();
        hash.Append(stream);
        return Convert.ToHexString(hash.GetCurrentHash());
    }

    private string PlacedPath(PackDefinition pack) => files.Path.Combine(library.FolderPath, $"{pack.Key}.placed.json");

    private Dictionary<string, PlacedFile> ReadPlaced(PackDefinition pack)
    {
        var path = PlacedPath(pack);
        try
        {
            var list = files.File.Exists(path) ? JsonSerializer.Deserialize<List<PlacedFile>>(files.File.ReadAllText(path)) : null;
            return (list ?? []).ToDictionary(file => file.Name, StringComparer.OrdinalIgnoreCase);
        }
        catch (JsonException exception)
        {
            // Without the notes every file counts as the player's own, so none is lost.
            logger.LogWarning(exception, "The notes about placed mods could not be read");
            return new(StringComparer.OrdinalIgnoreCase);
        }
    }

    private void WritePlaced(PackDefinition pack, IEnumerable<PlacedFile> placed) =>
        SettingsFile.Write(files, PlacedPath(pack), JsonSerializer.Serialize(placed.OrderBy(file => file.Name, StringComparer.Ordinal)));
}
