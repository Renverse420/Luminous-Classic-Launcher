using System.IO.Abstractions;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using WheelWizard.ApplicationData;
using WheelWizard.Settings;

namespace WheelWizard.Mods;

/// <summary>The mods on this computer, in the order the player gave them. Changes nothing in the packs: see <see cref="IModPlacer"/>.</summary>
public interface IModLibrary
{
    /// <summary>Raised after every change.</summary>
    event EventHandler? Changed;

    /// <summary>Where two mods replace the same file, the one further up is used.</summary>
    IReadOnlyList<InstalledMod> Mods { get; }

    /// <summary>The list of mods is there but can't be read. It is left alone then, and nothing can be changed.</summary>
    bool IsUnreadable { get; }

    string FolderPath { get; }
    string GetFolderPath(InstalledMod mod);

    /// <summary>Puts a mod at the top, so that what was added last is what shows.</summary>
    OperationResult Add(InstalledMod mod);

    /// <summary>Changes a mod as it is on the list now. What the caller knows of it can be older: placing files takes a while.</summary>
    OperationResult Change(string id, Func<InstalledMod, InstalledMod> change);

    /// <param name="steps">Negative: up.</param>
    OperationResult Move(InstalledMod mod, int steps);

    /// <summary>Takes the mod off the list and deletes its files.</summary>
    OperationResult Remove(InstalledMod mod);

    /// <summary>Deletes the files of a mod that was unpacked and then not added.</summary>
    OperationResult Discard(InstalledMod mod);
}

public sealed class ModLibrary(IApplicationDataLocation applicationData, IFileSystem files, ILogger<ModLibrary> logger) : IModLibrary
{
    private static readonly JsonSerializerOptions Format = new() { WriteIndented = true };
    private readonly object _sync = new();
    private string? _readFrom;
    private IReadOnlyList<InstalledMod> _mods = [];
    private bool _isUnreadable;

    public event EventHandler? Changed;

    public string FolderPath => files.Path.Combine(applicationData.DirectoryPath, "Mods");

    private string ListPath => files.Path.Combine(FolderPath, "mods.json");

    public string GetFolderPath(InstalledMod mod) => files.Path.Combine(FolderPath, mod.Id);

    public IReadOnlyList<InstalledMod> Mods
    {
        get
        {
            lock (_sync)
            {
                ReadList();
                return _mods;
            }
        }
    }

    public bool IsUnreadable
    {
        get
        {
            lock (_sync)
            {
                ReadList();
                return _isUnreadable;
            }
        }
    }

    public OperationResult Add(InstalledMod mod) => Save(mods => [mod, .. mods.Where(other => other.Id != mod.Id)]);

    public OperationResult Change(string id, Func<InstalledMod, InstalledMod> change) =>
        Save(mods => [.. mods.Select(mod => mod.Id == id ? change(mod) : mod)]);

    public OperationResult Move(InstalledMod mod, int steps) =>
        Save(mods =>
        {
            var list = mods.ToList();
            var from = list.FindIndex(other => other.Id == mod.Id);
            if (from < 0)
                return mods;
            var moved = list[from];
            list.RemoveAt(from);
            list.Insert(Math.Clamp(from + steps, 0, list.Count), moved);
            return list;
        });

    public OperationResult Remove(InstalledMod mod)
    {
        // The list first: a mod without files is worse than files without a mod.
        var saved = Save(mods => [.. mods.Where(other => other.Id != mod.Id)]);
        return saved.IsFailure ? saved : Discard(mod);
    }

    public OperationResult Discard(InstalledMod mod) =>
        TryCatch(() =>
        {
            var folder = GetFolderPath(mod);
            if (files.Directory.Exists(folder))
                files.Directory.Delete(folder, recursive: true);
        });

    private OperationResult Save(Func<IReadOnlyList<InstalledMod>, IReadOnlyList<InstalledMod>> change)
    {
        lock (_sync)
        {
            ReadList();
            if (_isUnreadable)
                return Fail(t("mods.list_unreadable", new { file = ListPath }));
            var changed = change(_mods);
            var saved = TryCatch(() => SettingsFile.Write(files, ListPath, JsonSerializer.Serialize(changed, Format)));
            if (saved.IsFailure)
                return saved;
            _mods = changed;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return Ok();
    }

    /// <summary>Again when the data folder was moved: the mods went along.</summary>
    private void ReadList()
    {
        var path = ListPath;
        if (_readFrom == path)
            return;
        _readFrom = path;
        _mods = [];
        _isUnreadable = false;
        try
        {
            if (files.File.Exists(path))
                _mods =
                    JsonSerializer.Deserialize<List<InstalledMod>>(files.File.ReadAllText(path))
                    ?? throw new JsonException("Expected a list of mods.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            _isUnreadable = true;
            logger.LogError(exception, "The list of mods could not be read: {Path}", path);
        }
    }
}
