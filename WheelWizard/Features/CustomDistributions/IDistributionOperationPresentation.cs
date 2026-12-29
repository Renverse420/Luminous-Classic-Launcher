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

    /// <summary>A question with two answers: true for the first one, false for the second one, null when it is closed without an answer.</summary>
    Task<bool?> AskAsync(string question, string text, string yes, string no);

    /// <summary>A short note at the edge of the window, which goes away by itself: something didn't work, and it goes on without it.</summary>
    void Warn(string text);
}
