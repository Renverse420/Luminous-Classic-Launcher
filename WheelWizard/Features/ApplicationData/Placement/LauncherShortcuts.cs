using System.IO.Abstractions;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Platform;
using WheelWizard.Shared.Platform;
using WheelWizard.Shared.Processes;

namespace WheelWizard.ApplicationData.Placement;

/// <summary>Makes the entries an installed launcher is started from.</summary>
public interface ILauncherShortcuts
{
    OperationResult Create(string programPath, bool onDesktop);

    /// <summary>There is one that <see cref="Create"/> made.</summary>
    bool Exist { get; }

    /// <summary>Deletes the ones that <see cref="Create"/> made.</summary>
    OperationResult Remove();

    /// <summary>Has the system show the launcher's own icon again, after an update to one that has another.</summary>
    OperationResult RefreshIcon();
}

public class WindowsLauncherShortcuts(IFileSystem fileSystem, IRuntimeEnvironment environment) : ILauncherShortcuts
{
    private const string FileName = "Luminous & Classic Launcher.lnk";

    // From shlobj_core.h
    private const int SHCNE_ASSOCCHANGED = 0x08000000;
    private const uint SHCNF_FLUSH = 0x1000;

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

    public OperationResult RefreshIcon() =>
        TryCatch(() =>
        {
            try
            {
                // The Start menu reads a shortcut again when it was changed.
                foreach (var shortcut in Made)
                    fileSystem.File.SetLastWriteTimeUtc(shortcut, DateTime.UtcNow);
            }
            finally
            {
                ForgetIcons();
            }
        });

    /// <summary>
    /// Explorer keeps a program's icon under its path and shows it on, whatever is in the file by now. A notice about
    /// the file does not change that; this one, which installers send when they are done, does.
    /// </summary>
    protected virtual void ForgetIcons() => SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_FLUSH, IntPtr.Zero, IntPtr.Zero);

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

    private IEnumerable<string> Made =>
        ((Environment.SpecialFolder[])[Environment.SpecialFolder.Programs, Environment.SpecialFolder.DesktopDirectory])
            .Select(place => fileSystem.Path.Combine(environment.GetFolderPath(place), FileName))
            .Where(fileSystem.File.Exists);
}

/// <summary>On a Mac the app itself is what the Finder and the Dock show; it needs no entries.</summary>
public sealed class MacLauncherShortcuts(IFileSystem fileSystem, IUnixProcessService tools) : ILauncherShortcuts
{
    public OperationResult Create(string programPath, bool onDesktop) => Ok();

    public bool Exist => false;

    public OperationResult Remove() => Ok();

    /// <summary>
    /// The Dock keeps its own picture of every app and shows it on, for a new version too and even when it starts anew.
    /// Without this store it makes new ones at its next start, which is when the player signs in again. A changed app, a
    /// registration or another name of the icon file don't move it, and restarting it is not for us to do.
    /// </summary>
    public OperationResult RefreshIcon()
    {
        var found = tools.Run("getconf", ["DARWIN_USER_CACHE_DIR"], out var folder, out var error);
        if (found.IsFailure)
            return found.Error;
        if (found.Value != 0 || string.IsNullOrWhiteSpace(folder))
            return Fail($"macOS did not name the folder of the Dock's pictures. {error}".Trim());
        return TryCatch(() => fileSystem.File.Delete(fileSystem.Path.Combine(folder.Trim(), "com.apple.dock.iconcache")));
    }
}

/// <summary>An entry in the desktop's app menu, as the freedesktop.org specifications describe it.</summary>
public class LinuxLauncherShortcuts(IFileSystem fileSystem, IRuntimeEnvironment environment) : ILauncherShortcuts
{
    private const string Name = "luminous-classic-launcher";

    // ~/.local/share
    private string SharePath => environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private string IconThemePath => fileSystem.Path.Combine(SharePath, "icons", "hicolor");
    private string IconPath => fileSystem.Path.Combine(IconThemePath, "256x256", "apps", Name + ".png");
    private string EntryPath => fileSystem.Path.Combine(SharePath, "applications", Name + ".desktop");

    public OperationResult Create(string programPath, bool onDesktop) =>
        TryCatch(() =>
        {
            WriteIcon();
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

    public OperationResult RefreshIcon() => Exist ? TryCatch(WriteIcon) : Ok();

    private void WriteIcon()
    {
        fileSystem.Directory.CreateDirectory(fileSystem.Path.GetDirectoryName(IconPath)!);
        using (var source = OpenIcon())
        using (var target = fileSystem.File.Create(IconPath))
            source.CopyTo(target);
        // Desktops look at the time of this folder to see that an icon in it has changed.
        fileSystem.Directory.SetLastWriteTimeUtc(IconThemePath, DateTime.UtcNow);
    }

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
