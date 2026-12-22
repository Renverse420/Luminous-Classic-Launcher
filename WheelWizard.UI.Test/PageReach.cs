using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;

namespace WheelWizard.UI.Test;

/// <summary>Finds what a user cannot get to: the window has a fixed size, so a page that is too tall has to scroll.</summary>
internal static class PageReach
{
    /// <summary>The texts and buttons that end below what is shown, with no scroll area that gets there.</summary>
    public static IReadOnlyList<string> FindUnreachable(Window window)
    {
        window.UpdateLayout();
        var result = new List<string>();
        foreach (var control in window.GetVisualDescendants().OfType<Control>())
        {
            if (control is not (TextBlock or Button) || !control.IsEffectivelyVisible || control.Bounds.Height < 6)
                continue;
            if (control.TranslatePoint(new Point(0, control.Bounds.Height), window) is not { } end)
                continue;

            var shown = window.Bounds.Height;
            var scrollable = 0.0;
            foreach (var ancestor in control.GetVisualAncestors().OfType<Control>())
            {
                if (ancestor is ScrollViewer scroll)
                    scrollable += Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height - scroll.Offset.Y);
                if (ancestor.ClipToBounds && ancestor.TranslatePoint(new Point(0, ancestor.Bounds.Height), window) is { } edge)
                    shown = Math.Min(shown, edge.Y);
            }
            if (end.Y - scrollable > shown + 2)
                result.Add((control as TextBlock)?.Text ?? $"{control.GetType().Name} {control.Name}");
        }
        return result;
    }

    /// <summary>The scroll areas whose scroll bar is cut off: it stands a few pixels to the right of what scrolls.</summary>
    public static IReadOnlyList<string> FindHiddenScrollBars(Window window)
    {
        const double barEnd = 9;
        window.UpdateLayout();
        var result = new List<string>();
        foreach (var scroll in window.GetVisualDescendants().OfType<ScrollViewer>())
        {
            if (!scroll.IsEffectivelyVisible || scroll.VerticalScrollBarVisibility == ScrollBarVisibility.Disabled)
                continue;
            // One line of text is no page: an input field scrolls sideways.
            if (scroll.Bounds.Height < 60 || scroll.TranslatePoint(new Point(scroll.Bounds.Width + barEnd, 0), window) is not { } end)
                continue;

            var cutOffBy = scroll
                .GetSelfAndVisualAncestors()
                .OfType<Control>()
                .FirstOrDefault(control =>
                    control.ClipToBounds && control.TranslatePoint(new Point(control.Bounds.Width, 0), window) is { } edge && edge.X < end.X
                );
            if (cutOffBy is not null)
                result.Add($"{cutOffBy.GetType().Name} {cutOffBy.Name}");
        }
        return result;
    }
}
