using System.ComponentModel;
using Avalonia.Media.Imaging;
using WheelWizard.CustomDistributions;

namespace WheelWizard.Mods.Views;

/// <summary>A line under a mod's name. Those that need attention are colored.</summary>
public sealed record ModNote(string Text, bool NeedsAttention = false);

/// <summary>The place of a mod in the list. It stays while what it shows changes, and so do its buttons, with the focus and the pointer on them.</summary>
public sealed class ModPlace(ModRow row) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public ModRow Row { get; private set; } = row;

    public void Show(ModRow row)
    {
        if (Row.ShowsTheSameAs(row))
            return;
        Row = row;
        PropertyChanged?.Invoke(this, new(nameof(Row)));
    }
}

/// <summary>An installed mod as the mods page shows it, for the pack that is selected.</summary>
public sealed class ModRow
{
    public required InstalledMod Mod { get; init; }

    /// <summary>The pack that <see cref="IsOn"/> and the notes are about.</summary>
    public required PackDefinition Pack { get; init; }
    public required bool IsOn { get; init; }
    public required string Summary { get; init; }
    public required IReadOnlyList<ModNote> Notes { get; init; }
    public bool IsFirst { get; init; }
    public bool IsLast { get; init; }
    public Bitmap? Picture { get; init; }

    public string Name => Mod.Name;
    public string Byline => string.Join(" · ", new[] { Mod.Author, Mod.Version }.Where(text => !string.IsNullOrWhiteSpace(text)));
    public bool HasByline => Byline.Length > 0;
    public bool HasVersions => Mod.HasVersions;
    public bool IsFromGameBanana => Mod.GameBananaId is not null;
    public string SwitchTip => t(IsOn ? "mods.switch_off" : "mods.switch_on", new { mod = Name });

    public static ModRow Create(
        InstalledMod mod,
        PackDefinition pack,
        ModPlan plan,
        Bitmap? picture,
        bool isFirst = false,
        bool isLast = false
    )
    {
        var isOn = mod.OnFor.Contains(pack.Key);
        var notes = new List<ModNote>();
        var files = mod.ChosenFiles.Select(GameFiles.Find).OfType<GameFile>().ToList();
        if (isOn)
        {
            foreach (var other in plan.Covered.GetValueOrDefault(mod.Id, []).GroupBy(file => file.By.Id))
                notes.Add(new(t("mods.covered", other.Count(), new { mod = other.First().By.Name }), true));
            if (plan.CountOwn(mod) is > 0 and var own)
                notes.Add(new(t("mods.own_files", own), true));
            if (plan.FillsInLanguages(mod))
                notes.Add(new(t("mods.fills_in_languages")));
        }

        if (mod.HasVersions)
            notes.Add(
                new(
                    t(
                        "mods.version_now",
                        new { version = string.Join(", ", mod.Parts.Where(part => part.Chosen).Select(part => part.Name)) }
                    )
                )
            );
        notes.AddRange(LeftOut(mod.Unused, mod.Tracks).Select(text => new ModNote(text)));
        return new()
        {
            Mod = mod,
            Pack = pack,
            IsOn = isOn,
            Summary = Summarize(files),
            Notes = notes,
            Picture = picture,
            IsFirst = isFirst,
            IsLast = isLast,
        };
    }

    public bool ShowsTheSameAs(ModRow other) =>
        ReferenceEquals(Mod, other.Mod)
        && Pack == other.Pack
        && (IsOn, IsFirst, IsLast, Picture) == (other.IsOn, other.IsFirst, other.IsLast, other.Picture)
        && Notes.SequenceEqual(other.Notes);

    /// <summary>What a mod also brings, but the packs can't use.</summary>
    public static IEnumerable<string> LeftOut(int unused, int tracks)
    {
        if (unused > 0)
            yield return t("mods.left_out", unused);
        if (tracks > 0)
            yield return t("mods.tracks_left_out", tracks);
    }

    /// <summary>"Characters and karts, music · 34 files", the largest part first.</summary>
    public static string Summarize(IReadOnlyCollection<GameFile> files)
    {
        var kinds = files
            .GroupBy(file => file.Kind)
            .OrderByDescending(kind => kind.Count())
            .Select(kind => t($"mods.kind_{kind.Key.ToString().ToLowerInvariant()}"));
        var text = string.Join(", ", kinds);
        return text.Length == 0
            ? t("mods.files", 0)
            : $"{text[..1].ToUpper()}{text[1..]} · {t("mods.files", files.Count).Replace(' ', '\u00A0')}";
    }
}
