using WheelWizard.CustomDistributions;

namespace WheelWizard.Views.Themes;

/// <summary>Where each pack's own pictures are: its scene, sharp and out of focus, its title lettering and the small view for tiles.</summary>
public static class PackPictures
{
    /// <summary>The scenes are 2240 x 1400: twice the window, for scaled screens.</summary>
    public const int SceneWidth = 2240;

    public static Uri Scene(PackId pack) => Picture(pack, "scene.jpg");

    /// <summary>The scene out of focus, small: it has no detail to lose.</summary>
    public static Uri SoftScene(PackId pack) => Picture(pack, "scene-soft.jpg");

    public static Uri Logo(PackId pack) => Picture(pack, "logo.png");

    public static Uri Tile(PackId pack) => Picture(pack, "tile.jpg");

    private static Uri Picture(PackId pack, string name) =>
        new($"avares://WheelWizard/Resources/Packs/{(pack == PackId.Classic ? "classic" : "luminous")}-{name}");
}
