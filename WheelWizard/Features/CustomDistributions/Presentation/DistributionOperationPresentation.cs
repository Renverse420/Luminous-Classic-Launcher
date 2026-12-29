using WheelWizard.CustomDistributions;
using WheelWizard.Views.Dialogs;
using WheelWizard.Views.Shell;

namespace WheelWizard.CustomDistributions.Presentation;

public sealed class DistributionOperationPresentation : IDistributionOperationPresentation
{
    public async Task<bool?> AskAsync(string question, string text, string yes, string no)
    {
        var window = new YesNoWindow().SetMainText(question).SetExtraText(text).SetButtonText(yes, no);
        return await window.AwaitAnswer() ? true
            : window.NoButtonClicked ? false
            : null;
    }

    public void Warn(string text) => ViewUtils.ShowSnackbar(text, ViewUtils.SnackbarType.Warning);

    public async Task<OperationResult> RunAsync(string title, Func<DistributionOperation, Task<OperationResult>> action)
    {
        var window = new ProgressWindow(title);
        try
        {
            window.Show();
            return await DistributionPresentation.RunAsync(window, action);
        }
        finally
        {
            window.Close();
        }
    }

    public async Task<OperationResult> RunAsync(IDistribution distribution, DistributionAction action)
    {
        var title = distribution is PackDistribution pack
            ? action switch
            {
                DistributionAction.Install => $"Installing {pack.Title}",
                DistributionAction.Update => $"Updating {pack.Title}",
                DistributionAction.Remove => $"Removing {pack.Title}",
                _ => $"Reinstalling {pack.Title}",
            }
            : "Progress Window";
        var window = new ProgressWindow(title);
        try
        {
            window.Show();
            return action switch
            {
                DistributionAction.Install => await distribution.InstallAsync(window),
                DistributionAction.Update => await distribution.UpdateAsync(window),
                DistributionAction.Remove => await distribution.RemoveAsync(window),
                DistributionAction.Reinstall => await distribution.ReinstallAsync(window),
                _ => throw new ArgumentOutOfRangeException(nameof(action)),
            };
        }
        finally
        {
            window.Close();
        }
    }
}
