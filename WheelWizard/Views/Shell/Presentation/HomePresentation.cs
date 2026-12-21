using WheelWizard.Settings.Views;
using WheelWizard.Shared.MessageTranslations;
using WheelWizard.Views.Shell;
using WheelWizard.Views.Shell.Navigation;
using WheelWizard.Views.Shell.ViewModels;

namespace WheelWizard.Views.Shell.Presentation;

public sealed class HomePresentation(INavigationService navigation) : IHomePresentation
{
    public void ShowError(OperationError error) => MessageTranslationHelper.ShowMessage(error);

    public void OpenSettings() => navigation.NavigateTo<SettingsPage>();

    public void SetCloseGuarded(bool guarded) => ViewUtils.GetLayout().SetCloseGuarded(guarded);
}
