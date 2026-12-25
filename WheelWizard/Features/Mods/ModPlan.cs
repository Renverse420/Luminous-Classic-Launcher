namespace WheelWizard.Mods;

/// <summary>Which mod each of a pack's files comes from.</summary>
/// <param name="Files">The names of the game's files, and what replaces each.</param>
/// <param name="Covered">Per mod: the files that another mod replaces, because it is further up.</param>
/// <param name="Own">Files the player put into My Stuff themselves: no mod takes their place.</param>
public sealed record ModPlan(
    IReadOnlyDictionary<string, PlannedFile> Files,
    IReadOnlyDictionary<string, IReadOnlyList<CoveredFile>> Covered,
    IReadOnlySet<string> Own
)
{
    /// <param name="own">The names of the player's own files.</param>
    public static ModPlan For(string packKey, IEnumerable<InstalledMod> mods, IEnumerable<string> own)
    {
        var ownNames = own.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var files = new Dictionary<string, PlannedFile>(StringComparer.OrdinalIgnoreCase);
        var covered = new Dictionary<string, IReadOnlyList<CoveredFile>>();
        foreach (var mod in mods.Where(mod => mod.OnFor.Contains(packKey)))
        {
            var brought = new Dictionary<string, PlannedFile>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in mod.Parts.Where(part => part.Chosen))
            foreach (var name in part.Files)
                brought.TryAdd(name, new(mod, part, name));
            foreach (var (name, source) in MenuLanguages.FillIn(brought.Keys).ToList())
                brought.Add(name, brought[source]);

            var under = new List<CoveredFile>();
            foreach (var (name, file) in brought.Where(entry => !ownNames.Contains(entry.Key)))
                if (!files.TryAdd(name, file) && name == file.File)
                    under.Add(new(name, files[name].Mod));

            if (under.Count > 0)
                covered[mod.Id] = under;
        }

        return new(files, covered, ownNames);
    }

    /// <summary>The files of a mod that the player's own ones go before.</summary>
    public int CountOwn(InstalledMod mod) => mod.ChosenFiles.Count(Own.Contains);

    /// <summary>The mod has its menus in fewer languages than the game: see <see cref="MenuLanguages"/>.</summary>
    public bool FillsInLanguages(InstalledMod mod) => Files.Any(entry => entry.Value.Mod.Id == mod.Id && entry.Key != entry.Value.File);
}

/// <param name="File">Its name in the mod: that of another language when <see cref="MenuLanguages"/> filled it in.</param>
public sealed record PlannedFile(InstalledMod Mod, InstalledModPart Part, string File);

public sealed record CoveredFile(string Name, InstalledMod By);
