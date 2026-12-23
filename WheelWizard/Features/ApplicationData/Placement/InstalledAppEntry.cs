using System.Security;
using Microsoft.Win32;
using WheelWizard.Branding;

namespace WheelWizard.ApplicationData.Placement;

/// <summary>The launcher's entry in Windows' list of installed apps, from where it can be uninstalled.</summary>
public interface IInstalledAppEntry
{
    /// <summary>The program that the list holds, otherwise <see langword="null"/>.</summary>
    string? ProgramPath { get; }

    /// <summary>Adds the launcher to the list, or brings its version and size up to date.</summary>
    OperationResult Write(string programPath, long size);

    /// <summary>Takes it off the list for good: this program ends after that, and what it still writes is ignored.</summary>
    OperationResult Remove();
}

public sealed class WindowsInstalledAppEntry(
    IBrandingSingletonService branding,
    string keyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\LuminousClassicLauncher"
) : IInstalledAppEntry
{
    /// <summary>What Windows starts the program with to uninstall it.</summary>
    public const string UninstallArgument = "--uninstall";

    private const string ProgramValue = "DisplayIcon";

    // The size is counted in the background, and may only be known after the launcher was uninstalled.
    private readonly Lock _lock = new();
    private bool _removed;

    public string? ProgramPath
    {
        get
        {
            if (!OperatingSystem.IsWindows())
                return null;
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(keyPath);
                return key?.GetValue(ProgramValue) as string;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SecurityException)
            {
                return null;
            }
        }
    }

    public OperationResult Write(string programPath, long size) =>
        TryCatch(() =>
        {
            if (!OperatingSystem.IsWindows())
                throw new PlatformNotSupportedException();
            using var written = _lock.EnterScope();
            if (_removed)
                return;
            using var key = Registry.CurrentUser.CreateSubKey(keyPath);
            key.SetValue("DisplayName", branding.Branding.DisplayName);
            key.SetValue("DisplayVersion", branding.Branding.Version);
            key.SetValue("Publisher", branding.Branding.RepositoryOwner);
            key.SetValue("URLInfoAbout", branding.Branding.RepositoryUrl.ToString());
            key.SetValue(ProgramValue, programPath);
            key.SetValue("InstallLocation", Path.GetDirectoryName(programPath)!);
            key.SetValue("UninstallString", $"\"{programPath}\" {UninstallArgument}");
            // In KB
            key.SetValue("EstimatedSize", (int)Math.Min(size / 1024, int.MaxValue), RegistryValueKind.DWord);
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            if (key.GetValue("InstallDate") is null)
                key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture));
        });

    public OperationResult Remove() =>
        TryCatch(() =>
        {
            if (!OperatingSystem.IsWindows())
                return;
            using var removed = _lock.EnterScope();
            _removed = true;
            Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
        });
}

/// <summary>Other systems have no such list for a program that was not installed by a package manager.</summary>
public sealed class NoInstalledAppEntry : IInstalledAppEntry
{
    public string? ProgramPath => null;

    public OperationResult Write(string programPath, long size) => Ok();

    public OperationResult Remove() => Ok();
}
