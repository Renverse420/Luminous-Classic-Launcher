using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using WheelWizard.Views.Components;

namespace WheelWizard.UI.Test;

public class ColumnsPanelTests
{
    [AvaloniaTheory]
    [InlineData(826, 4)]
    [InlineData(994, 4)]
    [InlineData(995, 5)]
    [InlineData(300, 1)]
    public void Cards_FillTheWidth_InColumnsWithoutHoles(double width, int columns)
    {
        const double spacing = 12;
        var panel = new ColumnsPanel
        {
            MinColumnWidth = columns == 5 ? 180 : 190,
            Spacing = spacing,
            Width = width,
        };
        for (var i = 0; i < 11; i++)
            panel.Children.Add(new Border { Height = 100 + i % 3 * 24 });
        using var window = new UiTestWindow
        {
            Content = panel,
            Width = width,
            Height = 1400,
        };
        window.Show();
        window.UpdateLayout();

        var places = panel.Children.Select(card => card.Bounds).ToList();
        Assert.Equal(columns, places.Select(place => place.X).Distinct().Count());
        // Whole pixels, and exactly up to the edge: a card that sticks out loses its border there.
        Assert.All(places, place => Assert.Equal(Math.Round(place.X), place.X));
        Assert.Equal(0, places.Min(place => place.X));
        Assert.Equal(width, places.Max(place => place.Right));
        foreach (var column in places.GroupBy(place => place.X))
        {
            var end = -spacing;
            foreach (var place in column.OrderBy(place => place.Y))
            {
                Assert.Equal(end + spacing, place.Y);
                end = place.Bottom;
            }
        }
    }

    [AvaloniaTheory]
    [InlineData(false, 4)]
    [InlineData(true, 3)]
    public void FitContent_MakesRoomForTheWidestCard(bool fitContent, int columns)
    {
        var panel = new ColumnsPanel { MinColumnWidth = 186, FitContent = fitContent };
        for (var i = 0; i < 6; i++)
            panel.Children.Add(
                new Border
                {
                    Child = new Border { Width = i == 4 ? 230 : 150, Height = 40 },
                }
            );
        using var window = new UiTestWindow
        {
            Content = panel,
            Width = 826,
            Height = 700,
        };
        window.Show();
        window.UpdateLayout();

        Assert.Equal(columns, panel.Children.Select(card => card.Bounds.X).Distinct().Count());
        Assert.Equal(fitContent, panel.Children.All(card => card.Bounds.Width >= 230));

        // Less room than one card wants is still one whole column.
        panel.Width = 220;
        window.UpdateLayout();
        Assert.Single(panel.Children.Select(card => card.Bounds.X).Distinct());
    }
}
