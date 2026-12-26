using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using WheelWizard.Native;
using WheelWizard.Views.Shell;

namespace WheelWizard.Settings.Views;

public partial class AppInfo : UserControl
{
    public AppInfo(INativeBuildService native)
    {
        InitializeComponent();
        NativeBuildsBlock.IsVisible = native.IsSupported;
        DlssBlock.IsVisible = native.CanUseDlss || native.UsesDlss;
        DlssLicense.Tag = NvidiaDlssRelease.Pinned.LicenseUrl;
    }

    private void OpenLick_OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not TemplatedControl control)
            return;
        if (control.Tag == null)
            return;

        ViewUtils.OpenLink(control.Tag.ToString()!);
    }
}
