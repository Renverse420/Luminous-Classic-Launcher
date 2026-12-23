using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using WheelWizard.CustomDistributions;
using WheelWizard.Views.Themes;

namespace WheelWizard.Views.Shell.Controls;

public enum PackPictureKind
{
    /// <summary>The pack's title lettering.</summary>
    Logo,

    /// <summary>A small view of the pack's scene.</summary>
    Tile,
}

/// <summary>One of a pack's own pictures. It follows the look it stands in, unless <see cref="Pack"/> names the pack.</summary>
public sealed class PackPicture : Image
{
    public static readonly StyledProperty<PackPictureKind> KindProperty = AvaloniaProperty.Register<PackPicture, PackPictureKind>(
        nameof(Kind)
    );
    public static readonly StyledProperty<PackId?> PackProperty = AvaloniaProperty.Register<PackPicture, PackId?>(nameof(Pack));

    private static readonly Dictionary<Uri, Bitmap> Pictures = [];

    public PackPictureKind Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public PackId? Pack
    {
        get => GetValue(PackProperty);
        set => SetValue(PackProperty, value);
    }

    public PackPicture()
    {
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
        ActualThemeVariantChanged += (_, _) => ShowPicture();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ShowPicture();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == KindProperty || change.Property == PackProperty)
            ShowPicture();
    }

    private void ShowPicture()
    {
        if (TopLevel.GetTopLevel(this) is null)
            return;
        var pack = Pack ?? PackThemes.PackOf(ActualThemeVariant);
        var uri = Kind == PackPictureKind.Logo ? PackPictures.Logo(pack) : PackPictures.Tile(pack);
        if (!Pictures.TryGetValue(uri, out var picture))
        {
            using var stream = AssetLoader.Open(uri);
            Pictures[uri] = picture = new Bitmap(stream);
        }
        Source = picture;
    }
}
