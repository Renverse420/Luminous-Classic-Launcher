using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using WheelWizard.ApplicationData.Placement;
using WheelWizard.Shared.Processes;
using WheelWizard.Views.Dialogs;
using WheelWizard.Views.Shell;

namespace WheelWizard.ApplicationData.Presentation;

public sealed class PlacementChange(ILauncherPlacement placement, IModalFactory modals, IApplicationProcess application) : IPlacementChange
{
    public async Task RunAsync(LauncherPlacementMode mode, Action<bool>? setBusy = null)
    {
        if (await modals.Create<PlacementWindow>().ChooseAsync(mode) is not { } choice)
            return;

        var isPortable = mode == LauncherPlacementMode.Portable;
        setBusy?.Invoke(true);
        // Closing halfway would leave a part of the files in the new folder.
        var layout = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow as Layout;
        layout?.SetCloseBlocked(true);
        try
        {
            var moving = isPortable ? t("portable.moving") : t("installed.moving");
            var window = new ProgressWindow(moving).SetExtraText(choice.Folder).SetGoal(moving);
            window.Show();
            var progress = new Progress<double>(value => window.UpdateProgress((int)Math.Clamp(Math.Round(value * 100), 0, 100)));
            var result = await placement.PlaceAsync(mode, choice.Folder, choice.DesktopShortcut, progress);
            window.Close();
            if (result.IsFailure)
            {
                await ShowAsync(
                    MessageBoxWindow.MessageType.Error,
                    isPortable ? t("portable.failed") : t("installed.failed"),
                    result.Error.Message
                );
                return;
            }

            if (result.Value.LeftBehind is { } earlier)
                await ShowAsync(
                    MessageBoxWindow.MessageType.Warning,
                    isPortable ? t("portable.left_behind.title") : t("installed.left_behind"),
                    t("portable.left_behind.extra", new { path = earlier })
                );
            if (result.Value.ShortcutError is not null)
                await ShowAsync(
                    MessageBoxWindow.MessageType.Warning,
                    t("onboarding.place_no_shortcut.title"),
                    t("onboarding.place_no_shortcut.extra", new { path = result.Value.ProgramPath })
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
