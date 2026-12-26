using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using WheelWizard.Views.Shell.Controls;

namespace WheelWizard.Views.Shell;

public partial class Layout
{
    private const double OpenSidebarWidth = 232;
    private const double FoldedSidebarWidth = 64;

    public static readonly StyledProperty<double> SidebarWidthProperty = AvaloniaProperty.Register<Layout, double>(
        nameof(SidebarWidth),
        OpenSidebarWidth
    );

    public double SidebarWidth
    {
        get => GetValue(SidebarWidthProperty);
        set => SetValue(SidebarWidthProperty, value);
    }

    /// <summary>The three window buttons of a Mac, at the left end of the title bar.</summary>
    private const double MacWindowButtonsWidth = 80;

    private double _windowScale = 1;
    private bool _sidebarCollapsed;
    private readonly SemaphoreSlim _sidebarAnimation = new(1, 1);

    /// <summary>The page needs the whole width: the sidebar stays collapsed and its toggle shows a lock.</summary>
    private bool _sidebarLocked;

    private async Task LockSidebarAsync(bool locked)
    {
        if (locked == _sidebarLocked)
            return;
        _sidebarLocked = locked;
        SidebarToggle.Classes.Set("locked", locked);
        SidebarChevron.IsVisible = !locked;
        SidebarLock.IsVisible = locked;
        SidebarToggle.IsEnabled = !locked;
        // Leaving the page brings back how you had the sidebar.
        var collapsed = locked || SettingsService.SIDEBAR_COLLAPSED.Get();
        if (collapsed != _sidebarCollapsed)
            await SetSidebarCollapsedAsync(collapsed, SettingsService.ENABLE_ANIMATIONS.Get());
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SidebarWidthProperty && CompleteGrid != null)
        {
            CompleteGrid.ColumnDefinitions[0].Width = new GridLength(SidebarWidth);
            // The portrait moves to the middle of the narrow card along with the animated width.
            var folded = Math.Clamp((OpenSidebarWidth - SidebarWidth) / (OpenSidebarWidth - FoldedSidebarWidth), 0, 1);
            SidebarPortrait.Margin = new Thickness(-1 - 10 * folded, 0, 0, 1);
            PlaceSidebarLine();
        }
    }

    /// <summary>The sidebar's edge runs up to the window's top, unless that would cut through the title: then it starts below it.</summary>
    private void PlaceSidebarLine()
    {
        var titleEnd = TitleLabel.IsVisible ? TitleLabel.Bounds.Right : MacWindowButtonsWidth;
        var reach = Math.Clamp((SidebarWidth * _windowScale - titleEnd) / 20, 0, 1);
        SidebarLine.Margin = new Thickness(0, -TitleBarHeight / _windowScale * reach, 0, 0);
    }

    private async void SidebarToggle_OnClick(object? sender, RoutedEventArgs e)
    {
        if (!SidebarToggle.IsEnabled || _sidebarLocked)
            return;

        SettingsService.SIDEBAR_COLLAPSED.Set(!_sidebarCollapsed);
        await SetSidebarCollapsedAsync(!_sidebarCollapsed, SettingsService.ENABLE_ANIMATIONS.Get());
    }

    private async Task SetSidebarCollapsedAsync(bool collapsed, bool animate)
    {
        await _sidebarAnimation.WaitAsync();
        try
        {
            await AnimateSidebarAsync(collapsed, animate);
        }
        finally
        {
            _sidebarAnimation.Release();
        }
    }

    private async Task AnimateSidebarAsync(bool collapsed, bool animate)
    {
        SidebarToggle.IsEnabled = false;
        _sidebarCollapsed = collapsed;
        var duration = TimeSpan.FromMilliseconds(240);
        SidebarInfoContextMenu.Close();
        SidebarBottomBar.IsHitTestVisible = false;
        PackToggle.IsHitTestVisible = false;
        await AnimateSidebarDetails(appearing: false, animate);

        // Keep labels hidden while the column is narrow to avoid wrapping/reflow on expansion.
        ApplySidebarContents(compact: true);

        var chevron = (RotateTransform)SidebarChevron.RenderTransform!;
        chevron.Transitions = animate
            ? new Transitions
            {
                new DoubleTransition { Property = RotateTransform.AngleProperty, Duration = duration },
            }
            : null;
        chevron.Angle = _sidebarCollapsed ? 270 : 90;

        // Keep the final width as the base value throughout the resize, with no animation handoff.
        Transitions = animate
            ? new Transitions
            {
                new DoubleTransition
                {
                    Property = SidebarWidthProperty,
                    Duration = duration,
                    Easing = new CubicEaseInOut(),
                },
            }
            : null;
        SidebarWidth = _sidebarCollapsed ? FoldedSidebarWidth : OpenSidebarWidth;
        // Without their words the headings only keep a small gap: folded, the buttons at the sidebar's end need more room.
        foreach (var heading in SidePanelButtons.Children.OfType<TextBlock>())
        {
            heading.Transitions = animate
                ? new Transitions
                {
                    new ThicknessTransition
                    {
                        Property = MarginProperty,
                        Duration = duration,
                        Easing = new CubicEaseInOut(),
                    },
                }
                : null;
            heading.Classes.Set("folded", _sidebarCollapsed);
        }
        if (animate)
            await Task.Delay(duration);
        ApplySidebarContents(_sidebarCollapsed);
        PackToggle.IsCompact = _sidebarCollapsed;
        PackToggle.HorizontalAlignment = _sidebarCollapsed ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        ArrangeSidebarFooter();

        await AnimateSidebarDetails(appearing: true, animate);
        SidebarBottomBar.IsHitTestVisible = true;
        PackToggle.IsHitTestVisible = true;
        SidebarToggle.IsEnabled = !_sidebarLocked;
    }

    /// <summary>The small buttons and the version share a row; in the narrow sidebar they stand above each other.</summary>
    private void ArrangeSidebarFooter()
    {
        var folded = _sidebarCollapsed;
        var align = folded ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        SidebarIcons.Orientation = folded ? Orientation.Vertical : Orientation.Horizontal;
        SidebarIcons.HorizontalAlignment = align;
        Grid.SetColumnSpan(SidebarIcons, folded ? 2 : 1);
        Grid.SetRow(VersionTagBorder, folded ? 1 : 0);
        Grid.SetColumn(VersionTagBorder, folded ? 0 : 1);
        Grid.SetColumnSpan(VersionTagBorder, folded ? 2 : 1);
        VersionTagBorder.HorizontalAlignment = folded ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        VersionTagBorder.Margin = new Thickness(0, folded ? 6 : 0, 0, 0);
        // Without its number, the tag is only worth its place when there is an update.
        VersionTagText.IsVisible = !folded;
        VersionTagBorder.IsVisible = !folded || _autoUpdater.IsUpdateAvailable;
        foreach (var button in new[] { SidebarInfoButton, SidebarDiscordButton })
            ToolTip.SetPlacement(button, folded ? PlacementMode.Right : PlacementMode.Top);
    }

    private async Task AnimateSidebarDetails(bool appearing, bool animate)
    {
        List<Control> controls = [PackToggle, SidebarBottomBar];
        // Headings leave with the open sidebar and return only after it opened again.
        if (appearing != _sidebarCollapsed)
            controls.AddRange(SidePanelButtons.Children.OfType<TextBlock>());
        if (animate)
            await Task.WhenAll(controls.Select(control => Fade(appearing).RunAsync(control)));
        foreach (var control in controls)
        {
            if (appearing)
                control.ClearValue(OpacityProperty);
            else
                control.Opacity = 0;
        }
    }

    private static Animation Fade(bool appearing) =>
        new()
        {
            Duration = TimeSpan.FromMilliseconds(150),
            Easing = appearing ? new CubicEaseOut() : new CubicEaseIn(),
            FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame
                {
                    Cue = new Cue(0),
                    Setters =
                    {
                        new Setter(OpacityProperty, appearing ? 0d : 1d),
                        new Setter(TranslateTransform.YProperty, appearing ? 8d : 0d),
                    },
                },
                new KeyFrame
                {
                    Cue = new Cue(1),
                    Setters =
                    {
                        new Setter(OpacityProperty, appearing ? 1d : 0d),
                        new Setter(TranslateTransform.YProperty, appearing ? 0d : 8d),
                    },
                },
            },
        };

    private void ApplySidebarContents(bool compact)
    {
        SidebarCurrentUserProfile.Opacity = compact ? 0 : 1;
        foreach (var button in NavigationButtons)
        {
            button.Classes.Set("compact", compact);
            ToolTip.SetPlacement(button, compact ? PlacementMode.Right : PlacementMode.Top);
        }
    }
}
