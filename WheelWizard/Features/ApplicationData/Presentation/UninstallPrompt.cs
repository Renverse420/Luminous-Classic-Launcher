using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using WheelWizard.ApplicationData.Placement;
using WheelWizard.Shared.Processes;
using WheelWizard.Views.Dialogs;
using WheelWizard.Views.Shell;

namespace WheelWizard.ApplicationData.Presentation;

public sealed class UninstallPrompt(ILauncherUninstaller uninstaller, IModalFactory modals, IApplicationProcess application)
    : IUninstallPrompt
{
    private bool _isOpen;

    public async Task RunAsync()
    {
        // Windows' button was pressed again.
        if (_isOpen)
            return;
        _isOpen = true;
        try
        {
            await AskAndUninstallAsync();
        }
        finally
        {
            _isOpen = false;
        }
    }

    private async Task AskAndUninstallAsync()
    {
        // The launcher that is open took this over from the installed one, but is another one itself.
        if (!uninstaller.CanUninstall)
        {
            await ShowAsync(MessageBoxWindow.MessageType.Warning, t("uninstall.failed"), t("uninstall.other_open"));
            return;
        }
        if (await modals.Create<UninstallWindow>().AskAsync() is not { } deleteData)
            return;

        var layout = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow as Layout;
        layout?.SetCloseBlocked(true);
        try
        {
            var window = new ProgressWindow(t("uninstall.working")).SetGoal(t("uninstall.working")).SetIndeterminate(true);
            window.Show();
            var result = await uninstaller.UninstallAsync(deleteData);
            window.Close();
            if (result.IsFailure)
            {
                await ShowAsync(MessageBoxWindow.MessageType.Error, t("uninstall.failed"), result.Error.Message);
                return;
            }

            if (result.Value.LeftBehind is { } folder)
                await ShowAsync(
                    MessageBoxWindow.MessageType.Warning,
                    t("uninstall.left_behind.title"),
                    t("uninstall.left_behind.extra", new { path = folder })
                );
            var finished = uninstaller.Finish(deleteData);
            if (finished.IsFailure)
                await ShowAsync(MessageBoxWindow.MessageType.Warning, t("uninstall.left_behind.title"), finished.Error.Message);
            // Its settings and shortcuts are gone, so this program may not go on.
            application.Exit(0);
        }
        finally
        {
            layout?.SetCloseBlocked(false);
        }
    }

    private static Task ShowAsync(MessageBoxWindow.MessageType type, string title, string text) =>
        new MessageBoxWindow().SetMessageType(type).SetTitleText(title).SetInfoText(text).ShowDialog();
}
