using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using WheelWizard.RrRooms;
using WheelWizard.Settings.Types;
using WheelWizard.Views.Shell;
using WheelWizard.WheelWizardData;

namespace WheelWizard.Views.Shell;

public static class ViewUtils
{
    public enum SnackbarType
    {
        Success,
        Warning,
        Danger,
    }

    public static void OpenLink(string link)
    {
        Process.Start(new ProcessStartInfo { FileName = link, UseShellExecute = true });
        ShowSnackbar(t("snackbar_success.link_opened"));
    }

    public static void ShowSnackbar(string message, SnackbarType type = SnackbarType.Success) => GetLayout().ShowSnackbar(message, type);

    public static Layout GetLayout() =>
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow as Layout
        ?? throw new InvalidOperationException("The main window is not available.");

    public static double GetUsableWindowScale(double requestedScale, Size unscaledSize, Window window, double unscaledChromeHeight = 0)
    {
        var maxScale = SettingValues.MaxWindowScale;
        var screen = window.Screens.ScreenFromWindow(window) ?? window.Screens.Primary;
        if (screen != null)
        {
            var screenScale = screen.Scaling <= 0 ? 1 : screen.Scaling;
            var availableWidth = screen.WorkingArea.Width / screenScale;
            var availableHeight = screen.WorkingArea.Height / screenScale;
            maxScale = Math.Min(
                maxScale,
                Math.Min(availableWidth / unscaledSize.Width, (availableHeight - unscaledChromeHeight) / unscaledSize.Height)
            );
        }

        maxScale = Math.Max(double.Epsilon, maxScale);
        return Math.Clamp(requestedScale, Math.Min(SettingValues.MinWindowScale, maxScale), maxScale);
    }

    public static T? FindParent<T>(object? child, int maxSearchDepth = 10)
    {
        StyledElement? currentParent = null;
        if (child is StyledElement childElement)
            currentParent = childElement.Parent;
        if (currentParent == null)
            return default;

        var currentDepth = 1;
        while (currentDepth < maxSearchDepth)
        {
            if (currentParent is T parentElement)
                return parentElement;
            if (currentParent?.Parent != null)
                currentParent = currentParent.Parent;
            currentDepth++;
        }

        return default;
    }

    public static void IfChecked(object? sender, Action action)
    {
        if (sender is ToggleButton { IsChecked: true })
        {
            action();
        }
    }

    #region Colors

    /// <summary>The palette's colors in the look the launcher has right now. Read them when drawing, don't keep them.</summary>
    public static class Colors
    {
        public static Color Warning50 => GetColor(nameof(Warning50));
        public static Color Warning100 => GetColor(nameof(Warning100));
        public static Color Warning200 => GetColor(nameof(Warning200));
        public static Color Warning300 => GetColor(nameof(Warning300));
        public static Color Warning400 => GetColor(nameof(Warning400));
        public static Color Warning500 => GetColor(nameof(Warning500));
        public static Color Warning600 => GetColor(nameof(Warning600));
        public static Color Warning700 => GetColor(nameof(Warning700));
        public static Color Warning800 => GetColor(nameof(Warning800));
        public static Color Warning900 => GetColor(nameof(Warning900));
        public static Color Warning950 => GetColor(nameof(Warning950));

        public static Color Danger50 => GetColor(nameof(Danger50));
        public static Color Danger100 => GetColor(nameof(Danger100));
        public static Color Danger200 => GetColor(nameof(Danger200));
        public static Color Danger300 => GetColor(nameof(Danger300));
        public static Color Danger400 => GetColor(nameof(Danger400));
        public static Color Danger500 => GetColor(nameof(Danger500));
        public static Color Danger600 => GetColor(nameof(Danger600));
        public static Color Danger700 => GetColor(nameof(Danger700));
        public static Color Danger800 => GetColor(nameof(Danger800));
        public static Color Danger900 => GetColor(nameof(Danger900));
        public static Color Danger950 => GetColor(nameof(Danger950));

        public static Color Brand50 => GetColor(nameof(Brand50));
        public static Color Brand100 => GetColor(nameof(Brand100));
        public static Color Brand200 => GetColor(nameof(Brand200));
        public static Color Brand300 => GetColor(nameof(Brand300));
        public static Color Brand400 => GetColor(nameof(Brand400));
        public static Color Brand500 => GetColor(nameof(Brand500));
        public static Color Brand600 => GetColor(nameof(Brand600));
        public static Color Brand700 => GetColor(nameof(Brand700));
        public static Color Brand800 => GetColor(nameof(Brand800));
        public static Color Brand900 => GetColor(nameof(Brand900));
        public static Color Brand950 => GetColor(nameof(Brand950));

        public static Color Neutral50 => GetColor(nameof(Neutral50));
        public static Color Neutral100 => GetColor(nameof(Neutral100));
        public static Color Neutral200 => GetColor(nameof(Neutral200));
        public static Color Neutral300 => GetColor(nameof(Neutral300));
        public static Color Neutral400 => GetColor(nameof(Neutral400));
        public static Color Neutral500 => GetColor(nameof(Neutral500));
        public static Color Neutral600 => GetColor(nameof(Neutral600));
        public static Color Neutral700 => GetColor(nameof(Neutral700));
        public static Color Neutral800 => GetColor(nameof(Neutral800));
        public static Color Neutral900 => GetColor(nameof(Neutral900));
        public static Color Neutral950 => GetColor(nameof(Neutral950));

        public static Color Black => GetColor(nameof(Black));

        private static Color GetColor(string name)
        {
            var application = Application.Current!;
            return (Color)application.FindResource(application.ActualThemeVariant, name)!;
        }
    }

    #endregion
}
