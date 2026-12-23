using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace WheelWizard.Views.Components;

/// <summary>
/// Cards in equal columns, as many as fit at <see cref="MinColumnWidth"/>. The next card goes where a column ends
/// highest, so cards of one height read in rows and cards of different heights leave no holes.
/// </summary>
public sealed class ColumnsPanel : Panel
{
    public static readonly StyledProperty<double> MinColumnWidthProperty = AvaloniaProperty.Register<ColumnsPanel, double>(
        nameof(MinColumnWidth),
        200
    );
    public static readonly StyledProperty<double> SpacingProperty = AvaloniaProperty.Register<ColumnsPanel, double>(nameof(Spacing), 12);
    public static readonly StyledProperty<bool> FitContentProperty = AvaloniaProperty.Register<ColumnsPanel, bool>(nameof(FitContent));

    private double _widestCard;

    static ColumnsPanel() => AffectsMeasure<ColumnsPanel>(MinColumnWidthProperty, SpacingProperty, FitContentProperty);

    public double MinColumnWidth
    {
        get => GetValue(MinColumnWidthProperty);
        set => SetValue(MinColumnWidthProperty, value);
    }

    /// <summary>The space between the columns and between the cards in one.</summary>
    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    /// <summary>
    /// Makes room for the widest card: no column is narrower than it wants to be. For cards whose texts must not be cut
    /// off, whatever their length is in the player's language.
    /// </summary>
    public bool FitContent
    {
        get => GetValue(FitContentProperty);
        set => SetValue(FitContentProperty, value);
    }

    /// <summary>How many columns a width has room for (at least one).</summary>
    public static int CountColumns(double width, double minColumnWidth, double spacing) =>
        double.IsFinite(width) ? Math.Max(1, (int)((width + spacing) / (Math.Max(1, minColumnWidth) + spacing))) : 1;

    protected override Size MeasureOverride(Size availableSize)
    {
        _widestCard = 0;
        foreach (var child in Children.Where(child => FitContent && child.IsVisible))
        {
            child.Measure(Size.Infinity);
            _widestCard = Math.Max(_widestCard, child.DesiredSize.Width);
        }

        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : Math.Max(MinColumnWidth, _widestCard);
        return new(width, Place(width, (child, slot) => child.Measure(slot.Size)));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Place(finalSize.Width, (child, slot) => child.Arrange(slot.WithHeight(child.DesiredSize.Height)));
        return finalSize;
    }

    /// <summary>Goes through the cards with the place of each and returns where the longest column ends.</summary>
    private double Place(double width, Action<Control, Rect> place)
    {
        var ends = new double[CountColumns(width, Math.Max(MinColumnWidth, _widestCard), Spacing)];
        var columnWidth = Math.Max(0, (width - Spacing * (ends.Length - 1)) / ends.Length);
        // The columns start and end on whole pixels: the layout rounds a card's width up, and the last one would stick out.
        var scale = UseLayoutRounding ? LayoutHelper.GetLayoutScale(this) : 1;
        double Edge(double x) => UseLayoutRounding ? Math.Round(x * scale) / scale : x;
        foreach (var child in Children.Where(child => child.IsVisible))
        {
            var column = Array.IndexOf(ends, ends.Min());
            var left = Edge(column * (columnWidth + Spacing));
            var right = Edge(column * (columnWidth + Spacing) + columnWidth);
            place(child, new(left, ends[column], right - left, double.PositiveInfinity));
            ends[column] += child.DesiredSize.Height + Spacing;
        }
        return Math.Max(0, ends.Max() - Spacing);
    }
}
