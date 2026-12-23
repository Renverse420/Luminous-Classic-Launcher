using Avalonia.Interactivity;
using WheelWizard.ApplicationData.Placement;
using WheelWizard.Views.Dialogs.Base;

namespace WheelWizard.ApplicationData.Presentation;

/// <summary>Asks whether to uninstall the launcher, and whether the packs and saves go with it.</summary>
public partial class UninstallWindow : ModalContent
{
    private readonly IApplicationDataLocation _applicationData;
    private readonly ILauncherUninstaller _uninstaller;
    private readonly TaskCompletionSource<bool?> _answer = new();

    public UninstallWindow(IApplicationDataLocation applicationData, ILauncherUninstaller uninstaller)
        : base("Luminous & Classic Launcher")
    {
        _applicationData = applicationData;
        _uninstaller = uninstaller;
        InitializeComponent();
        IsDismissible = true;
        DeleteDataToggle.Content = t("uninstall.delete_data");
        ShowWhatHappens();
    }

    /// <summary>Whether to delete the data too, or <see langword="null"/> when nothing is to be uninstalled.</summary>
    public async Task<bool?> AskAsync()
    {
        Show();
        _ = ShowSizeAsync();
        return await _answer.Task;
    }

    private async Task ShowSizeAsync()
    {
        var size = await Task.Run(_uninstaller.MeasureData);
        DeleteDataToggle.Content = t("uninstall.delete_data_size", new { size = FolderDisplay.Size(size) });
    }

    private void DeleteData_OnChanged(object? sender, RoutedEventArgs e) => ShowWhatHappens();

    private void ShowWhatHappens()
    {
        var path = FolderDisplay.Breakable(_applicationData.DirectoryPath);
        DataText.Text =
            DeleteDataToggle.IsChecked == true ? t("uninstall.data_goes", new { path }) : t("uninstall.data_stays", new { path });
    }

    private void Uninstall_OnClick(object? sender, RoutedEventArgs e)
    {
        _answer.TrySetResult(DeleteDataToggle.IsChecked == true);
        Close();
    }

    private void Cancel_OnClick(object? sender, RoutedEventArgs e) => Close();

    protected override void BeforeClose() => _answer.TrySetResult(null);
}
