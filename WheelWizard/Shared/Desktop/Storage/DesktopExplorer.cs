using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;

namespace WheelWizard.Shared.Desktop.Storage;

/// <summary>Asks the desktop's own File Explorer what it can see, which is not always what the launcher sees.</summary>
public interface IDesktopExplorer
{
    /// <summary>Whether Explorer can open <paramref name="folderPath"/>, or <c>null</c> when it cannot be asked.</summary>
    bool? CanSee(string folderPath);
}

public sealed class DesktopExplorer(ILogger<DesktopExplorer> logger) : IDesktopExplorer
{
    // Explorer's list of its windows. The desktop is one of them, and its objects live in Explorer's own process.
    private static readonly Guid ShellWindows = new("9BA05972-F6A8-11CF-A442-00A0C90A8F39");
    private const int DesktopWindow = 8;
    private const int NeedDispatch = 1;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    public bool? CanSee(string folderPath)
    {
        if (!OperatingSystem.IsWindows())
            return null;
        try
        {
            // Not on the UI thread: an Explorer that hangs must not take the launcher with it.
            var question = Task.Run(() => OperatingSystem.IsWindows() ? Ask(folderPath) : null);
            return question.Wait(Timeout) ? question.Result : null;
        }
        catch (AggregateException exception)
        {
            logger.LogWarning(exception.InnerException, "Could not ask Explorer whether it sees {Folder}", folderPath);
            return null;
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool? Ask(string folderPath)
    {
        dynamic windows = Activator.CreateInstance(Type.GetTypeFromCLSID(ShellWindows, throwOnError: true)!)!;
        var window = 0;
        dynamic? desktop = windows.FindWindowSW(0, Type.Missing, DesktopWindow, ref window, NeedDispatch);
        if (desktop is null)
            return null;

        var shell = desktop.Document.Application;
        // Windows' own folder is there for everyone: without it the answers mean nothing.
        if (shell.NameSpace(Environment.SystemDirectory) is null)
            return null;
        return shell.NameSpace(folderPath) is not null;
    }
}
