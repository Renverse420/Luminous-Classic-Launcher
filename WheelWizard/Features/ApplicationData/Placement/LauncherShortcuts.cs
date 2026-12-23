using System.IO.Abstractions;
using System.Text;
using Avalonia.Platform;
using WheelWizard.Shared.Platform;

namespace WheelWizard.ApplicationData.Placement;

/// <summary>Makes the entries an installed launcher is started from.</summary>
public interface ILauncherShortcuts
{
    OperationResult Create(string programPath, bool onDesktop);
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
}

/// <summary>An entry in the desktop's app menu, as the freedesktop.org specifications describe it.</summary>
public class LinuxLauncherShortcuts(IFileSystem fileSystem, IRuntimeEnvironment environment) : ILauncherShortcuts
{
    private const string Name = "luminous-classic-launcher";

    public OperationResult Create(string programPath, bool onDesktop) =>
        TryCatch(() =>
        {
            // ~/.local/share
            var share = environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var icons = fileSystem.Path.Combine(share, "icons", "hicolor", "256x256", "apps");
            fileSystem.Directory.CreateDirectory(icons);
            using (var source = OpenIcon())
            using (var target = fileSystem.File.Create(fileSystem.Path.Combine(icons, Name + ".png")))
                source.CopyTo(target);

            var applications = fileSystem.Path.Combine(share, "applications");
            fileSystem.Directory.CreateDirectory(applications);
            fileSystem.File.WriteAllText(fileSystem.Path.Combine(applications, Name + ".desktop"), DescribeEntry(programPath));
        });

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
