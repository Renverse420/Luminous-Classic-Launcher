using System.Numerics;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;
using WheelWizard.CustomDistributions;
using WheelWizard.Views.Themes;

namespace WheelWizard.Views.Shell.Startup;

/// <summary>Shows while the launcher loads: the pack that was played last, with a light that runs along the pack's line.</summary>
public partial class SplashWindow : Window
{
    private readonly List<(CompositionVisual Visual, CompositionAnimationGroup Motion)> _motions = [];

    public SplashWindow()
        : this(PackId.Luminous) { }

    public SplashWindow(PackId pack)
    {
        AvaloniaXamlLoader.Load(this);
        // Linux's managed decoration border surrounds even this undecorated transparent window.
        if (OperatingSystem.IsLinux())
            WindowDecorationsTheme = null;
        foreach (var layer in Enum.GetValues<StartLayer>())
        {
            using var picture = AssetLoader.Open(PackPictures.Start(pack, layer));
            this.FindControl<Image>(layer.ToString())!.Source = new Bitmap(picture);
        }
    }

    /// <summary>Shows a short line under the tile; <see langword="null"/> hides it.</summary>
    public void SetStatus(string? status)
    {
        var border = this.FindControl<Border>("StatusBorder")!;
        this.FindControl<TextBlock>("StatusText")!.Text = status;
        border.IsVisible = !string.IsNullOrEmpty(status);
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (_motions.Count > 0)
            return;
        UpdateLayout();
        // One render-thread start: UI initialization cannot pause or restart these motions.
        Enter(this.FindControl<Panel>("Tile")!);
        Float(this.FindControl<Image>("Figure")!);
        RunAlongTheLine(this.FindControl<Border>("LightWindow")!, this.FindControl<Image>("Light")!);
    }

    private void Enter(Control tile) =>
        Start(
            tile,
            TimeSpan.FromMilliseconds(180),
            AnimationIterationBehavior.Count,
            (compositor, ease) =>
            {
                var scale = compositor.CreateVector3DKeyFrameAnimation();
                scale.Target = "Scale";
                scale.InsertKeyFrame(0, new Vector3D(0.85, 0.85, 1));
                scale.InsertKeyFrame(1, new Vector3D(1, 1, 1), ease);
                var fade = compositor.CreateScalarKeyFrameAnimation();
                fade.Target = "Opacity";
                fade.InsertKeyFrame(0, 0);
                fade.InsertKeyFrame(1, 1, ease);
                return [scale, fade];
            },
            new CubicEaseOut()
        );

    /// <summary>Up and down twice while it leans to one side and back once, so that the two never look like one movement.</summary>
    private void Float(Control figure) =>
        Start(
            figure,
            TimeSpan.FromSeconds(3.6),
            AnimationIterationBehavior.Forever,
            (compositor, ease) =>
            {
                var rise = compositor.CreateVector3DKeyFrameAnimation();
                rise.Target = "Translation";
                var lean = compositor.CreateQuaternionKeyFrameAnimation();
                lean.Target = "Orientation";
                foreach (
                    var (at, height, degrees) in new[]
                    {
                        (0f, 4.0, 0f),
                        (0.25f, -7.0, 2.2f),
                        (0.5f, 4.0, 0f),
                        (0.75f, -7.0, -2.2f),
                        (1f, 4.0, 0f),
                    }
                )
                {
                    rise.InsertKeyFrame(at, new Vector3D(0, height, 0), ease);
                    lean.InsertKeyFrame(at, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, degrees * MathF.PI / 180), ease);
                }
                return [rise, lean];
            },
            new SineEaseInOut()
        );

    /// <summary>Once a second: a fast computer shows this window for hardly longer.</summary>
    private void RunAlongTheLine(Control window, Control light)
    {
        Run(window, 1);
        Run(light, -1);

        void Run(Control part, int direction) =>
            Start(
                part,
                TimeSpan.FromSeconds(1),
                AnimationIterationBehavior.Forever,
                (compositor, ease) =>
                {
                    var way = compositor.CreateVector3DKeyFrameAnimation();
                    way.Target = "Translation";
                    way.InsertKeyFrame(0, new Vector3D(-window.Bounds.Width * direction, 0, 0));
                    way.InsertKeyFrame(1, new Vector3D(light.Bounds.Width * direction, 0, 0), ease);
                    return [way];
                },
                new LinearEasing()
            );
    }

    private void Start(
        Control part,
        TimeSpan duration,
        AnimationIterationBehavior iterations,
        Func<Compositor, Easing, KeyFrameAnimation[]> create,
        Easing ease
    )
    {
        if (ElementComposition.GetElementVisual(part) is not { } visual)
            return;
        visual.CenterPoint = new Vector3D(part.Bounds.Width / 2, part.Bounds.Height / 2, 0);
        var motion = visual.Compositor.CreateAnimationGroup();
        foreach (var animation in create(visual.Compositor, ease))
        {
            animation.Duration = duration;
            animation.IterationBehavior = iterations;
            motion.Add(animation);
        }
        _motions.Add((visual, motion));
        visual.StartAnimationGroup(motion);
    }

    protected override void OnClosed(EventArgs e)
    {
        foreach (var (visual, motion) in _motions)
            visual.StopAnimationGroup(motion);
        base.OnClosed(e);
    }
}
