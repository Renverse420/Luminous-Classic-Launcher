using System.IO.Abstractions;
using System.Text;
using Avalonia.Platform;
using WheelWizard.Shared.Platform;

namespace WheelWizard.ApplicationData.Placement;

/// <summary>Makes the entries an installed launcher is started from.</summary>
public interface ILauncherShortcuts
{
    OperationResult Create(string programPath, bool onDesktop);

    /// <summary>There is one that <see cref="Create"/> made.</summary>
    bool Exist { get; }

    /// <summary>Deletes the ones that <see cref="Create"/> made.</summary>
    OperationResult Remove();
}

public sealed class WindowsLauncherShortcuts(IFileSystem fileSystem, IRuntimeEnvironment environment) : ILauncherShortcuts
{
    private const string FileName = "Luminous & Classic Launcher.lnk";

    public OperationResult Create(string programPath, bool onDesktop)
    {
        List<Environment.SpecialFolder> places = [Environment.SpecialFolder.Programs];
        if (onDesktop)
            places.Add(Environment.SpecialFolder.DesktopDirectory);
        return TryCatch(() =>
        {
            foreach (var place in places)
            {
                var folder = environment.GetFolderPath(place);
                fileSystem.Directory.CreateDirectory(folder);
                WindowsShortcut.Create(fileSystem.Path.Combine(folder, FileName), programPath);
            }
        });
    }

    public OperationResult Remove() =>
        TryCatch(() =>
        {
            foreach (var shortcut in Made)
                fileSystem.File.Delete(shortcut);
        });

    public bool Exist => Made.Any();

    private IEnumerable<string> Made =>
        ((Environment.SpecialFolder[])[Environment.SpecialFolder.Programs, Environment.SpecialFolder.DesktopDirectory])
            .Select(place => fileSystem.Path.Combine(environment.GetFolderPath(place), FileName))
            .Where(fileSystem.File.Exists);
}

/// <summary>An entry in the desktop's app menu, as the freedesktop.org specifications describe it.</summary>
public class LinuxLauncherShortcuts(IFileSystem fileSystem, IRuntimeEnvironment environment) : ILauncherShortcuts
{
    private const string Name = "luminous-classic-launcher";

    // ~/.local/share
    private string SharePath => environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private string IconPath => fileSystem.Path.Combine(SharePath, "icons", "hicolor", "256x256", "apps", Name + ".png");
    private string EntryPath => fileSystem.Path.Combine(SharePath, "applications", Name + ".desktop");

    public OperationResult Create(string programPath, bool onDesktop) =>
        TryCatch(() =>
        {
            fileSystem.Directory.CreateDirectory(fileSystem.Path.GetDirectoryName(IconPath)!);
            using (var source = OpenIcon())
            using (var target = fileSystem.File.Create(IconPath))
                source.CopyTo(target);

            fileSystem.Directory.CreateDirectory(fileSystem.Path.GetDirectoryName(EntryPath)!);
            fileSystem.File.WriteAllText(EntryPath, DescribeEntry(programPath));
        });

    public OperationResult Remove() =>
        TryCatch(() =>
        {
            foreach (var file in (string[])[EntryPath, IconPath])
                if (fileSystem.File.Exists(file))
                    fileSystem.File.Delete(file);
        });

    public bool Exist => fileSystem.File.Exists(EntryPath);

    protected virtual Stream OpenIcon() => AssetLoader.Open(new Uri("avares://WheelWizard/Resources/Images/AppIcon.png"));

    public static string DescribeEntry(string programPath) =>
        $"""
            [Desktop Entry]
            Type=Application
            Name=Luminous & Classic Launcher
            Comment=Install, update and play Luminous Redux and CTGP Classic
            Exec={QuoteExec(programPath)}
            Icon={Name}
            Terminal=false
            Categories=Game;
            
            """.ReplaceLineEndings("\n");

    /// <summary>Quoted for the Exec key, and the result once more for a value of the file.</summary>
    private static string QuoteExec(string path)
    {
        var quoted = new StringBuilder("\"");
        foreach (var character in path)
        {
            if (character is '"' or '`' or '$' or '\\')
                quoted.Append('\\');
            if (character == '%')
                quoted.Append('%');
            quoted.Append(character);
        }
        return quoted.Append('"').ToString().Replace("\\", "\\\\");
    }
}
