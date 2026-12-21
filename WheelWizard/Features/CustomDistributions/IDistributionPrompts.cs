namespace WheelWizard.CustomDistributions;

public interface IDistributionPrompts
{
    Task<bool> ConfirmOldSaveBackupAsync();
}
