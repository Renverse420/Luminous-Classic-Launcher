using Avalonia.Input.Platform;
using WheelWizard.Shared.Desktop.Storage;
using WheelWizard.Shared.Platform;
using WheelWizard.Views.Dialogs;

namespace WheelWizard.Views.Shell;

public static class FolderOpening
{
    /// <summary>Opens the folder in the file manager, or says why File Explorer cannot show it and what to do.</summary>
    public static void OpenFolder(this IFilePickerService filePicker, string folderPath)
    {
        if (filePicker.OpenFolderInFileManager(folderPath))
            return;
        if (!Directory.Exists(folderPath))
        {
            ViewUtils.ShowSnackbar("This folder isn't there anymore", ViewUtils.SnackbarType.Warning);
            return;
        }

        var isolation = ProgramIsolation.Inspect();
        var details = DescribeForSupport(folderPath, isolation);
        Serilog.Log.Warning("File Explorer cannot see {Folder}: {Details}", folderPath, details);
        new MessageBoxWindow()
            .SetMessageType(MessageBoxWindow.MessageType.Warning)
            .SetTitleText("File Explorer can't see this folder")
            .SetInfoText($"{folderPath}\n\n{Explain(isolation)}")
            .SetFooterText("Didn't help? Copy the details and send them to us on Discord.")
            .AddAction(
                "Copy details",
                "Copy",
                () =>
                {
                    ViewUtils.GetLayout().Clipboard?.SetTextAsync(details);
                    ViewUtils.ShowSnackbar("Details copied");
                }
            )
            .Show();
    }

    public static string Explain(ProgramIsolation isolation)
    {
        var program = Path.GetFileName(Environment.ProcessPath) ?? "the launcher";
        var (cause, help) = isolation switch
        {
            { IsStoreApp: true } => (
                $"It was started by the Store app {isolation.Name}, which keeps them apart.",
                $"Close the launcher and start {program} from File Explorer."
            ),
            { Name: { } sandbox } => ($"{sandbox} runs it in a sandbox.", $"Allow {program} in {sandbox} and start the launcher again."),
            _ => (
                "Most likely an antivirus or another program on this PC runs it in a sandbox.",
                $"Allow {program} in that program and start the launcher again."
            ),
        };
        return $"The launcher's files are there, but only the launcher sees them. {cause}\n\n"
            + $"{help} Packs you installed before then have to be installed once more.";
    }

    /// <summary>What it takes to find the cause, without the user's name.</summary>
    public static string DescribeForSupport(string folderPath, ProgramIsolation isolation)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var lines = new[]
        {
            $"Launcher {typeof(FolderOpening).Assembly.GetName().Version?.ToString(3)}, {Environment.OSVersion.VersionString}",
            $"File Explorer can't see: {string.Join(" | ", RedirectedFolders.GetPaths(folderPath))}",
            $"Isolated by: {isolation.Name ?? "not recognized"}{(isolation.IsStoreApp ? " (Store app)" : "")}",
            $"Loaded into the launcher: {(isolation.LoadedLibraries.Count == 0 ? "nothing from other companies" : string.Join(", ", isolation.LoadedLibraries))}",
        };
        var text = string.Join('\n', lines);
        return string.IsNullOrEmpty(home) ? text : text.Replace(home, "~", StringComparison.OrdinalIgnoreCase);
    }
}
