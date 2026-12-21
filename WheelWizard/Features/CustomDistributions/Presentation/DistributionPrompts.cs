using WheelWizard.CustomDistributions;
using WheelWizard.Views.Dialogs;

namespace WheelWizard.CustomDistributions.Presentation;

public sealed class DistributionPrompts : IDistributionPrompts
{
    public Task<bool> ConfirmOldSaveBackupAsync() =>
        new YesNoWindow().SetMainText(t("question.old_rksys_found.title")).SetExtraText(t("question.old_rksys_found.extra")).AwaitAnswer();
}
