namespace WheelWizard.CustomDistributions;

public enum DistributionAction
{
    Install,
    Update,
    Remove,
    Reinstall,
}

public interface IDistributionOperationPresentation
{
    Task<OperationResult> RunAsync(IDistribution distribution, DistributionAction action);

    /// <summary>Runs any long job in a progress window (its messages, percent and cancel button).</summary>
    Task<OperationResult> RunAsync(string title, Func<DistributionOperation, Task<OperationResult>> action);
}
