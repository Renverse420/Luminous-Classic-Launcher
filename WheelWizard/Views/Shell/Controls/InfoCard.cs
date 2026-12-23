using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace WheelWizard.Views.Shell.Controls;

/// <summary>A card that says one thing and opens the place to read more: an icon, a line and a smaller line below it.</summary>
public sealed class InfoCard : Button
{
    public static readonly StyledProperty<Geometry?> IconDataProperty = AvaloniaProperty.Register<InfoCard, Geometry?>(nameof(IconData));
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<InfoCard, string?>(nameof(Title));
    public static readonly StyledProperty<string?> DetailProperty = AvaloniaProperty.Register<InfoCard, string?>(nameof(Detail));

    public Geometry? IconData
    {
        get => GetValue(IconDataProperty);
        set => SetValue(IconDataProperty, value);
    }

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? Detail
    {
        get => GetValue(DetailProperty);
        set => SetValue(DetailProperty, value);
    }
}
