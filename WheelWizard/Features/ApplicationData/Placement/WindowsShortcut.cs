using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;

namespace WheelWizard.ApplicationData.Placement;

/// <summary>Writes a .lnk file through the Windows shell, which has no other interface for it.</summary>
public static class WindowsShortcut
{
    public static void Create(string shortcutPath, string programPath)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException();

        // The shell's objects belong to threads of this kind.
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                Write(shortcutPath, programPath);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
            throw new IOException($"The shortcut {shortcutPath} could not be made: {failure.Message}", failure);
    }

    [SupportedOSPlatform("windows")]
    private static void Write(string shortcutPath, string programPath)
    {
        var shortcut = new ShellLink();
        try
        {
            var link = (IShellLinkW)shortcut;
            link.SetPath(programPath);
            link.SetWorkingDirectory(Path.GetDirectoryName(programPath)!);
            link.SetDescription("Install, update and play Luminous Redux and CTGP Classic");
            ((IPersistFile)shortcut).Save(shortcutPath, fRemember: true);
        }
        finally
        {
            Marshal.FinalReleaseComObject(shortcut);
        }
    }

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink;

    // The methods up to the last one used, in the interface's own order.
    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath(IntPtr file, int size, IntPtr findData, uint flags);
        void GetIDList(out IntPtr list);
        void SetIDList(IntPtr list);
        void GetDescription(IntPtr name, int size);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory(IntPtr folder, int size);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);
        void GetArguments(IntPtr arguments, int size);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int show);
        void SetShowCmd(int show);
        void GetIconLocation(IntPtr path, int size, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr window, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}
