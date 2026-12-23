using Avalonia;
using Avalonia.Threading;
using WheelWizard.CustomDistributions;
using WheelWizard.Settings;

namespace WheelWizard.Views.Themes;

/// <summary>Gives the whole launcher the look of the pack that is selected, at startup and on every switch.</summary>
public sealed class PackAppearance(ISettingsManager settings, ISettingsSignalBus signals) : IDisposable
{
    private IDisposable? _subscription;
    private int _generation;

    /// <summary>Raised on the UI thread just before the look changes, while the window still shows the old one.</summary>
    public event EventHandler? Changing;

    public void Install(Application application)
    {
        Dispose();
        var generation = _generation;
        Apply();
        _subscription = signals.Subscribe(signal =>
        {
            if (signal.Setting != settings.ACTIVE_PACK)
                return;
            if (Dispatcher.UIThread.CheckAccess())
                Apply();
            else
                Dispatcher.UIThread.Post(Apply);
        });

        void Apply()
        {
            var theme = PackThemes.For(Packs.FromKey(settings.Get(settings.ACTIVE_PACK)));
            if (generation != _generation || application.RequestedThemeVariant == theme)
                return;
            Changing?.Invoke(this, EventArgs.Empty);
            application.RequestedThemeVariant = theme;
        }
    }

    public void Dispose()
    {
        ++_generation;
        _subscription?.Dispose();
        _subscription = null;
    }
}
