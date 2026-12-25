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

    /// <param name="Path">Where it is now. On Linux its letters can differ from the name's.</param>
    private sealed record PresentFile(PlacedFile Note, string Path);

    public ModPlan GetPlan(PackDefinition pack)
    {
        lock (_sync)
        {
            try
            {
                return Decide(pack).Plan;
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
        var (plan, placed) = Decide(pack);
        var folder = paths.GetMyStuffFolderPath(pack);
        var missing = plan
            .Files.Select(entry =>
                (
                    Name: entry.Key,
                    Source: files.Path.Combine(library.GetFolderPath(entry.Value.Mod), entry.Value.Part.Folder, entry.Value.File),
                    From: entry.Value
                )
            )
            .Where(file => files.File.Exists(file.Source) && !IsCurrent(placed.GetValueOrDefault(file.Name)?.Note, file.From, file.Source))
            .ToList();
        // Of mods that are off now, and those that make room for another mod's
        var replaced = missing.Select(file => file.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var obsolete = placed.Where(entry => !plan.Files.ContainsKey(entry.Key) || replaced.Contains(entry.Key)).ToList();
        if (obsolete.Count == 0 && missing.Count == 0)
            return Ok();
        var needed = missing.Sum(file => files.FileInfo.New(file.Source).Length) - obsolete.Sum(entry => entry.Value.Note.Size);
        if (needed > 0 && files.LacksSpace(folder, needed))
            return DriveExtensions.DiskFull();

        files.Directory.CreateDirectory(folder);
        foreach (var unfinished in files.Directory.EnumerateFiles(folder, "*" + UnfinishedType).ToList())
            files.File.Delete(unfinished);

        // This can end at any point: the launcher is closed, a file is locked. A mod's file whose note is not right would look like one of
        // the player's then, and stay for good. So the earlier files go first, while the notes still describe them, and the new ones are
        // noted before they come. What is noted but missing is simply placed the next time.
        foreach (var (name, file) in obsolete)
        {
            // Not one that the player has put there in the meantime
            if (files.File.Exists(file.Path) && IsStill(file.Note, file.Path))
                files.File.Delete(file.Path);
            placed.Remove(name);
        }

        var notes = placed.Values.Select(file => file.Note).ToList();
        foreach (var (name, source, from) in missing)
        {
            var info = files.FileInfo.New(source);
            notes.Add(new(name, from.Mod.Id, from.Part.Folder, from.File, info.Length, info.LastWriteTimeUtc, Hash(source)));
        }

        WritePlaced(pack, notes);
        var times = notes.ToDictionary(note => note.Name, note => note.TimeUtc);
        foreach (var (name, source, _) in missing)
        {
            var target = files.Path.Combine(folder, name);
            files.File.Copy(source, target + UnfinishedType, overwrite: true);
            files.File.SetLastWriteTimeUtc(target + UnfinishedType, times[name]);
            // Fails when the player's own file has turned up there: the next time it is seen, and goes first.
            files.File.Move(target + UnfinishedType, target, overwrite: false);
        }

        logger.LogInformation(
            "{Pack}: {Added} files of mods put into My Stuff, {Removed} taken away",
            pack.Title,
            missing.Count,
            obsolete.Count
        );
        return Ok();
    }

    /// <summary>Tells the mods' files in My Stuff from the player's, and which mod's goes where. The game does not look into folders there.</summary>
    private (ModPlan Plan, Dictionary<string, PresentFile> Placed) Decide(PackDefinition pack)
    {
        var folder = paths.GetMyStuffFolderPath(pack);
        var noted = ReadPlaced(pack);
        var placed = new Dictionary<string, PresentFile>(StringComparer.OrdinalIgnoreCase);
        var own = new List<string>();
        foreach (var path in files.Directory.Exists(folder) ? files.Directory.EnumerateFiles(folder) : [])
        {
            var name = files.Path.GetFileName(path);
            if (name.EndsWith(UnfinishedType, StringComparison.Ordinal))
                continue;
            // One the player replaced since is theirs now; one they deleted comes back with the mod.
            if (noted.TryGetValue(name, out var note) && !placed.ContainsKey(name) && IsStill(note, path))
                placed.Add(name, new(note, path));
            else
                own.Add(name);
        }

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
            return (list ?? [])
                .Where(file => file?.Name is { Length: > 0 })
                .DistinctBy(file => file.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(file => file.Name, StringComparer.OrdinalIgnoreCase);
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
