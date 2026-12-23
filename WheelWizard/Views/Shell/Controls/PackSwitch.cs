using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Styling;
using WheelWizard.CustomDistributions;
using WheelWizard.Views.Themes;

namespace WheelWizard.Views.Shell.Controls;

/// <summary>Chooses the pack: one tile each, side by side, or above each other as small pictures while <see cref="IsCompact"/>.</summary>
public sealed class PackSwitch : ListBox
{
    public static readonly StyledProperty<bool> IsCompactProperty = AvaloniaProperty.Register<PackSwitch, bool>(nameof(IsCompact));

    public bool IsCompact
    {
        get => GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    /// <summary>The pack whose tile is selected.</summary>
    public PackDefinition? SelectedPack
    {
        get => (SelectedItem as PackTile)?.Definition;
        set => SelectedItem = value is null ? null : TileOf(value);
    }

    public PackTile TileOf(PackDefinition pack) => Items.OfType<PackTile>().First(tile => tile.Pack == pack.Id);

    public PackSwitch()
    {
        foreach (var pack in Packs.All)
            Items.Add(new PackTile { Pack = pack.Id });
    }
}

/// <summary>A pack on the <see cref="PackSwitch"/>, always shown in that pack's own look.</summary>
public sealed class PackTile : ListBoxItem
{
    public static readonly StyledProperty<PackId> PackProperty = AvaloniaProperty.Register<PackTile, PackId>(nameof(Pack), (PackId)(-1));
    public static readonly StyledProperty<ThemeVariant?> LookProperty = AvaloniaProperty.Register<PackTile, ThemeVariant?>(nameof(Look));
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<PackTile, string?>(nameof(Title));

    public PackId Pack
    {
        get => GetValue(PackProperty);
        set => SetValue(PackProperty, value);
    }

    public ThemeVariant? Look
    {
        get => GetValue(LookProperty);
        private set => SetValue(LookProperty, value);
    }

    public string? Title
    {
        get => GetValue(TitleProperty);
        private set => SetValue(TitleProperty, value);
    }

    public PackDefinition Definition => Packs.Get(Pack);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != PackProperty)
            return;
        Look = PackThemes.For(Definition);
        Title = Definition.Title;
        Tag = Definition.Key;
        AutomationProperties.SetName(this, Definition.Title);
    }
}
