using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using WheelWizard.CustomDistributions;
using WheelWizard.Views.Themes;

namespace WheelWizard.Views.Shell.Controls;

/// <summary>
/// The scene behind the whole window: Luminous's mountains by moonlight or the screen of Classic's Wii loader, as the look
/// has it. Behind a page that isn't part of the scene it goes out of focus (<see cref="Softness"/>), so nothing of it
/// competes with the page.
/// </summary>
public sealed class PackBackdrop : Control
{
    /// <summary>0 is the sharp scene, 1 the one out of focus.</summary>
    public static readonly StyledProperty<double> SoftnessProperty = AvaloniaProperty.Register<PackBackdrop, double>(nameof(Softness));

    private Bitmap? _scene;
    private Bitmap? _softScene;
    private (PackId Pack, int Width)? _loaded;
    private TopLevel? _host;

    static PackBackdrop() => AffectsRender<PackBackdrop>(SoftnessProperty);

    public PackBackdrop()
    {
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
        ActualThemeVariantChanged += (_, _) => LoadScene();
    }

    public double Softness
    {
        get => GetValue(SoftnessProperty);
        set => SetValue(SoftnessProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _host = TopLevel.GetTopLevel(this);
        if (_host is not null)
            _host.ScalingChanged += Host_OnScalingChanged;
        LoadScene();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_host is not null)
            _host.ScalingChanged -= Host_OnScalingChanged;
        _host = null;
        _loaded = null;
        _scene?.Dispose();
        _softScene?.Dispose();
        _scene = _softScene = null;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BoundsProperty)
            LoadScene();
    }

    private void Host_OnScalingChanged(object? sender, EventArgs e) => LoadScene();

    // Decoded at the size it is shown at: its thin lines stay sharp, and drawing it never has to scale it.
    private void LoadScene()
    {
        if (_host is null || Bounds.Width < 1 || Bounds.Height < 1)
            return;
        var pack = PackThemes.PackOf(ActualThemeVariant);
        var width = Math.Min((int)Math.Round(Bounds.Width * _host.RenderScaling), PackPictures.SceneWidth);
        if (_loaded == (pack, width))
            return;
        var (scene, softScene) = (_scene, _softScene);
        using (var stream = AssetLoader.Open(PackPictures.Scene(pack)))
            _scene = Bitmap.DecodeToWidth(stream, width);
        using (var stream = AssetLoader.Open(PackPictures.SoftScene(pack)))
            _softScene = new Bitmap(stream);
        _loaded = (pack, width);
        scene?.Dispose();
        softScene?.Dispose();
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (_scene is null || _softScene is null)
            return;
        var area = new Rect(Bounds.Size);
        if (Softness < 1)
            context.DrawImage(_scene, new Rect(_scene.Size), area);
        if (Softness > 0)
        {
            using (context.PushOpacity(Math.Min(Softness, 1)))
                context.DrawImage(_softScene, new Rect(_softScene.Size), area);
        }
    }
}
