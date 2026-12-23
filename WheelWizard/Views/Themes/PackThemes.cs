using Avalonia.Styling;
using WheelWizard.CustomDistributions;

namespace WheelWizard.Views.Themes;

/// <summary>
/// The launcher's two looks, one per pack. Their colors are in LuminousTheme.axaml and ClassicTheme.axaml; both build on
/// Fluent's dark theme. A <see cref="Avalonia.Controls.ThemeVariantScope"/> shows a part of the window in the other look.
/// </summary>
public static class PackThemes
{
    public static ThemeVariant Luminous { get; } = new(nameof(Luminous), ThemeVariant.Dark);

    public static ThemeVariant Classic { get; } = new(nameof(Classic), ThemeVariant.Dark);

    public static ThemeVariant For(PackDefinition pack) => pack.Id == PackId.Classic ? Classic : Luminous;

    /// <summary>The pack a look belongs to; anything that is not Classic's is Luminous's, like the resources' fallback.</summary>
    public static PackId PackOf(ThemeVariant? theme) => theme == Classic ? PackId.Classic : PackId.Luminous;
}
