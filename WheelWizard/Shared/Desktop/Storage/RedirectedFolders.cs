using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace WheelWizard.Shared.Desktop.Storage;

/// <summary>
/// Finds the places a folder of the launcher can really be in, for programs that do not share the launcher's view.
/// </summary>
/// <remarks>
/// A program that runs isolated (in a Microsoft Store app's environment, in an antivirus sandbox) can get its own copy of
/// AppData. It sees its files at the normal path, but Explorer does not, and says "Location is not available".
/// </remarks>
public static class RedirectedFolders
{
    private const uint ShareAll = 7;
    private const uint OpenExisting = 3;
    private const uint BackupSemantics = 0x02000000;
    private const string LongPathPrefix = @"\\?\";
    private const string LongNetworkPrefix = @"\\?\UNC\";

    /// <summary>The paths other programs may find <paramref name="folderPath"/> at, the likeliest first.</summary>
    public static IReadOnlyList<string> GetPaths(string folderPath) => OrderPaths(folderPath, GetFinalPath(folderPath) ?? folderPath);

    /// <summary>
    /// Store app storage comes first: the normal path may exist there too, with other files. Any other final path comes
    /// last, so that links and mapped drives keep the path the user knows.
    /// </summary>
    public static IReadOnlyList<string> OrderPaths(string folderPath, string finalPath)
    {
        var path = RemoveLongPathPrefix(finalPath);
        string[] paths = IsStoreAppStorage(path) ? [path, folderPath] : [folderPath, path];
        return paths.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string RemoveLongPathPrefix(string path) =>
        path.StartsWith(LongNetworkPrefix, StringComparison.Ordinal) ? @"\\" + path[LongNetworkPrefix.Length..]
        : path.StartsWith(LongPathPrefix, StringComparison.Ordinal) ? path[LongPathPrefix.Length..]
        : path;

    private static bool IsStoreAppStorage(string path)
    {
        var packages = path.IndexOf(@"\AppData\Local\Packages\", StringComparison.OrdinalIgnoreCase);
        return packages >= 0 && path.IndexOf(@"\LocalCache\", packages, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static string? GetFinalPath(string folderPath)
    {
        if (!OperatingSystem.IsWindows())
            return null;

        using var handle = CreateFileW(folderPath, 0, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics, IntPtr.Zero);
        if (handle.IsInvalid)
            return null;

        var buffer = new StringBuilder(32768);
        var length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, 0);
        return length == 0 || length >= buffer.Capacity ? null : buffer.ToString();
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
