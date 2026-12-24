using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.OpenGL.Controls;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WheelWizard.Views.Shell.Controls;

/// <summary>
/// Softens a change of the launcher's look: it covers the window with a picture of how it was and cuts that away in a
/// circle, so the new look spreads from one point.
/// </summary>
public sealed class LookReveal : Control
{
    /// <summary>How far the circle has spread, 0 to 1.</summary>
    public static readonly StyledProperty<double> ProgressProperty = AvaloniaProperty.Register<LookReveal, double>(nameof(Progress));

    // After the property: static fields are filled in the order they stand here.
    private static readonly Animation Spread = new()
    {
        Duration = TimeSpan.FromMilliseconds(520),
        Easing = new CubicEaseInOut(),
        Children =
        {
            new KeyFrame { Cue = new Cue(0), Setters = { new Setter(ProgressProperty, 0d) } },
            new KeyFrame { Cue = new Cue(1), Setters = { new Setter(ProgressProperty, 1d) } },
        },
    };

    private RenderTargetBitmap? _before;
    private Rect[] _live = [];
    private Point _origin;
    private CancellationTokenSource? _spreading;

    static LookReveal() => AffectsRender<LookReveal>(ProgressProperty);

    public LookReveal()
    {
        IsHitTestVisible = false;
        IsVisible = false;
    }

    public double Progress
    {
        get => GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    /// <summary>
    /// How much of the window the new look has, 0 to 1. Unlike <see cref="Progress"/> it never goes back: that one drops to
    /// 0 when the animation ends, a moment before the picture is gone, and the old look would flash up once more.
    /// </summary>
    public double Uncovered { get; private set; }

    /// <summary>Call it while <paramref name="content"/> still has its old look; the new one then spreads from <paramref name="origin"/>.</summary>
    public void Cover(Visual content, Point origin)
    {
        Finish();
        if (TopLevel.GetTopLevel(content) is not { } host || content.Bounds.Width < 1 || content.Bounds.Height < 1)
            return;
        var scaling = host.RenderScaling;
        _before = new RenderTargetBitmap(PictureSize(content.Bounds.Size, scaling), new Vector(96 * scaling, 96 * scaling));
        _before.Render(content);
        // Live Miis are drawn by the graphics card and are missing in the picture: they stay uncovered.
        _live =
        [
            .. content
                .GetVisualDescendants()
                .OfType<OpenGlControlBase>()
                .Where(view => view.IsEffectivelyVisible && view.TransformToVisual(content) is not null)
                .Select(view => new Rect(view.Bounds.Size).TransformToAABB(view.TransformToVisual(content)!.Value)),
        ];
        _origin = origin;
        Progress = 0;
        Uncovered = 0;
        IsVisible = true;
        _spreading = new CancellationTokenSource();
        _ = SpreadAsync(_spreading.Token);
    }

    /// <summary>
    /// How many pixels the window's picture has. Not rounded up: 1498 pixels can come out as 1498.0000000000002, and the
    /// column too many would be empty, so the last one in the window would show the new look at once.
    /// </summary>
    public static PixelSize PictureSize(Size size, double scaling) =>
        new((int)Math.Round(size.Width * scaling), (int)Math.Round(size.Height * scaling));

    private async Task SpreadAsync(CancellationToken cancellation)
    {
        // The first frame in the new look takes the longest (its scene is read): start once it stands.
        await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);
        if (cancellation.IsCancellationRequested)
            return;
        try
        {
            await Spread.RunAsync(this, cancellation);
        }
        finally
        {
            // Whatever happens, the old look must not stay on top.
            if (!cancellation.IsCancellationRequested)
                Finish();
        }
    }

    private void Finish()
    {
        _spreading?.Cancel();
        _spreading?.Dispose();
        _spreading = null;
        IsVisible = false;
        _before?.Dispose();
        _before = null;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ProgressProperty)
            Uncovered = Math.Max(Uncovered, Progress);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Finish();
        base.OnDetachedFromVisualTree(e);
    }

    public override void Render(DrawingContext context)
    {
        if (_before is null)
            return;
        var window = new Rect(Bounds.Size);
        var farthest = new[] { window.TopLeft, window.TopRight, window.BottomLeft, window.BottomRight }.Max(corner =>
            Point.Distance(corner, _origin)
        );
        var radius = farthest * Uncovered;
        var spread = new Rect(_origin.X - radius, _origin.Y - radius, 2 * radius, 2 * radius);
        Geometry uncovered = new EllipseGeometry(spread);
        foreach (var live in _live)
            uncovered = new CombinedGeometry(GeometryCombineMode.Union, uncovered, new RectangleGeometry(live));
        var covered = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(window), uncovered);
        using (context.PushGeometryClip(covered))
            // What is taken from the picture counts in its pixels, which a scaled screen has more of than units.
            context.DrawImage(_before, new Rect(_before.PixelSize.ToSize(1)), window);
        if (this.FindResource(ActualThemeVariant, "AccentColor") is IBrush edge)
        {
            using (context.PushOpacity(1 - Uncovered))
            {
                context.DrawEllipse(null, new Pen(edge, 1.5), spread);
                using (context.PushOpacity(0.16))
                    context.DrawEllipse(null, new Pen(edge, 14), spread);
            }
        }
    }
}
