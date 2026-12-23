using System.Runtime.InteropServices;
using System.Security.Principal;
using WheelWizard.Shared.Platform;

namespace WheelWizard.Shared.Processes;

public interface IApplicationProcess
{
    string? ExecutablePath { get; }
    int Id { get; }
    string? NativeLibrarySearchDirectories { get; }
    string WorkingDirectory { get; }
    Architecture Architecture { get; }
    bool IsAdministrator { get; }

    /// <summary>The program is one file with everything in it, as released, and not a build with its libraries next to it.</summary>
    bool IsSingleFile { get; }

    /// <summary>A Microsoft Store app started the program inside its own environment, with its own registry and AppData.</summary>
    bool IsStoreAppChild { get; }
    void Exit(int exitCode);
}

public sealed class ApplicationProcess : IApplicationProcess
{
    public string? ExecutablePath => Environment.ProcessPath;
    public int Id => Environment.ProcessId;
    public string? NativeLibrarySearchDirectories => AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") as string;
    public string WorkingDirectory => Environment.CurrentDirectory;
    public Architecture Architecture => RuntimeInformation.ProcessArchitecture;
    public bool IsAdministrator
    {
        get
        {
            if (!OperatingSystem.IsWindows())
                return false;
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    public bool IsSingleFile => !File.Exists(Path.Combine(AppContext.BaseDirectory, "WheelWizard.dll"));

    public bool IsStoreAppChild => ProgramIsolation.IsInStoreApp;

    public void Exit(int exitCode) => Environment.Exit(exitCode);
}
