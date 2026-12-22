using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace WheelWizard.Shared.Desktop.Storage;

/// <summary>
/// Finds the real place of a folder that Windows keeps in a Microsoft Store app's private storage.
/// </summary>
/// <remarks>
/// A program started by a Store app (for example the Store version of a browser, from its downloads list) can
/// get that app's own copy of AppData. It sees its files at the normal path, but Explorer does not, and says
/// "Location is not available".
/// </remarks>
public static class StoreAppFolders
{
    private const uint ShareAll = 7;
    private const uint OpenExisting = 3;
    private const uint BackupSemantics = 0x02000000;
    private const string LongPathPrefix = @"\\?\";

    /// <summary>Returns the path other programs can open, or <paramref name="folderPath"/> when it is not redirected.</summary>
    public static string GetVisiblePath(string folderPath)
    {
        if (!OperatingSystem.IsWindows())
            return folderPath;

        using var handle = CreateFileW(folderPath, 0, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics, IntPtr.Zero);
        if (handle.IsInvalid)
            return folderPath;

        var buffer = new StringBuilder(32768);
        var length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, 0);
        return length == 0 || length >= buffer.Capacity ? folderPath : ChoosePath(folderPath, buffer.ToString());
    }

    /// <summary>Uses the final path only for Store app storage, so that links and mapped drives keep the path the user knows.</summary>
    public static string ChoosePath(string folderPath, string finalPath)
    {
        var path = finalPath.StartsWith(LongPathPrefix, StringComparison.Ordinal) ? finalPath[LongPathPrefix.Length..] : finalPath;
        var packages = path.IndexOf(@"\AppData\Local\Packages\", StringComparison.OrdinalIgnoreCase);
        return packages >= 0 && path.IndexOf(@"\LocalCache\", packages, StringComparison.OrdinalIgnoreCase) >= 0 ? path : folderPath;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string fileName,
        uint access,
        uint share,
        IntPtr security,
        uint disposition,
        uint flags,
        IntPtr template
    );

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, StringBuilder path, uint length, uint flags);
}
