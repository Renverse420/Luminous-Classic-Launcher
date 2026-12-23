using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using WheelWizard.ApplicationData.Placement;
using WheelWizard.Shared.Processes;
using WheelWizard.Views.Dialogs;
using WheelWizard.Views.Shell;

namespace WheelWizard.ApplicationData.Presentation;

public sealed class PortableConversion(ILauncherPlacement placement, IModalFactory modals, IApplicationProcess application)
    : IPortableConversion
{
    public async Task RunAsync(Action<bool>? setBusy = null)
    {
        if (await modals.Create<PortableWindow>().ChooseFolderAsync() is not { } folder)
            return;

        setBusy?.Invoke(true);
        // Closing halfway would leave a part of the files in the new folder.
        var layout = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow as Layout;
        layout?.SetCloseBlocked(true);
        try
        {
            var window = new ProgressWindow(t("portable.moving")).SetExtraText(folder).SetGoal(t("portable.moving"));
            window.Show();
            var progress = new Progress<double>(value => window.UpdateProgress((int)Math.Clamp(Math.Round(value * 100), 0, 100)));
            var result = await placement.PlaceAsync(LauncherPlacementMode.Portable, folder, desktopShortcut: false, progress);
            window.Close();
            if (result.IsFailure)
            {
                await ShowAsync(MessageBoxWindow.MessageType.Error, t("portable.failed"), result.Error.Message);
                return;
            }

            if (result.Value.LeftBehind is { } earlier)
                await ShowAsync(
                    MessageBoxWindow.MessageType.Warning,
                    t("portable.left_behind.title"),
                    t("portable.left_behind.extra", new { path = earlier })
                );
            var restarted = placement.Restart(result.Value);
            if (restarted.IsFailure)
            {
                // Everything has moved, so this program may not go on.
                await ShowAsync(MessageBoxWindow.MessageType.Error, t("portable.not_started"), restarted.Error.Message);
                application.Exit(0);
            }
        }
        finally
        {
            layout?.SetCloseBlocked(false);
            setBusy?.Invoke(false);
        }
    }

    private static Task ShowAsync(MessageBoxWindow.MessageType type, string title, string text) =>
        new MessageBoxWindow().SetMessageType(type).SetTitleText(title).SetInfoText(text).ShowDialog();
}
