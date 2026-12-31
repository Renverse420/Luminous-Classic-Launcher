using Avalonia;
using Avalonia.Media.Fonts;

namespace WheelWizard.Views;

/// <summary>
/// Inter, under the name Avalonia's own theme asks for it. It is the launcher's copy: the original has letters of its own at the numbers
/// of 42 of the game's symbols, and showed those in players' names instead (Resources/Fonts/make_fonts.py).
/// </summary>
public static class LauncherFonts
{
    private static readonly Uri ThemeName = new("fonts:Inter");
    private static readonly Uri Files = new("avares://WheelWizard/Resources/Fonts/Inter");

    public static AppBuilder WithLauncherFonts(this AppBuilder builder) =>
        builder.ConfigureFonts(fonts => fonts.AddFontCollection(new EmbeddedFontCollection(ThemeName, Files)));
}
