using WheelWizard.CustomDistributions;
using WheelWizard.Views.Dialogs;
using WheelWizard.Views.Shell;

namespace WheelWizard.Mods.Presentation;

public sealed class ModPrompts : IModPrompts
{
    public Task<bool> AskToTurnOnAsync(PackDefinition pack, MyStuffMode now) =>
        new YesNoWindow()
            .SetMainText(t("mods.turn_on_title"))
            .SetExtraText(t(now == MyStuffMode.Off ? "mods.turn_on_body" : "mods.turn_on_body_ctgp", new { pack = pack.Title }))
            .SetButtonText(t("mods.turn_on"), t("mods.play_without"))
            .AwaitAnswer();

    public void Tell(string text, bool isWarning = false) =>
        ViewUtils.ShowSnackbar(text, isWarning ? ViewUtils.SnackbarType.Warning : ViewUtils.SnackbarType.Success);
}
