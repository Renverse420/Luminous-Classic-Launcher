using System.IO.Abstractions;
using Testably.Abstractions.Helpers;

namespace WheelWizard.Shared.IO;

/// <summary>
/// Helpers for writing files that must never end up half written (Wii save files for example).
/// The new contents are written to a temporary file first, flushed to disk, and only then swapped
/// in place, keeping a backup of the previous file.
/// </summary>
public static class AtomicFileExtensions
{
    /// <summary>
    /// The extension appended to the file that is being written before it is swapped in.
    /// </summary>
    public const string TempExtension = ".tmp";

    /// <summary>
    /// The extension appended to the backup of the previous version of the file.
    /// </summary>
    public const string BackupExtension = ".bak";

    /// <summary>
    /// Writes the given bytes to the given path without ever leaving the destination truncated.
    /// The data is written to a temporary file, flushed to disk, and then atomically swapped in.
    /// When the destination already exists, the previous version is kept as a <c>.bak</c> file.
    /// </summary>
    /// <param name="fileSystem">The file system to write with.</param>
    /// <param name="filePath">The final path of the file.</param>
    /// <param name="contents">The complete contents of the file.</param>
    /// <param name="errorMessage">The error message to return when writing fails.</param>
    public static OperationResult WriteAllBytesAtomic(
        this IFileSystem fileSystem,
        string filePath,
        byte[] contents,
        string? errorMessage = null
    )
    {
        return TryCatch(
            () =>
            {
                var directory = fileSystem.Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(directory) && !fileSystem.Directory.Exists(directory))
                    fileSystem.Directory.CreateDirectory(directory);

                var tempPath = filePath + TempExtension;
                var backupPath = filePath + BackupExtension;

                using (var stream = fileSystem.File.Create(tempPath))
                {
                    stream.Write(contents, 0, contents.Length);
                    stream.FlushToDisk();
                }

                // File.Replace requires the destination to already exist, so for a brand new file
                // there is nothing to replace (or to back up) and a plain move is already atomic.
                if (!fileSystem.File.Exists(filePath))
                    fileSystem.File.Move(tempPath, filePath);
                else
                    Swap(fileSystem, tempPath, filePath, backupPath);
                FlushName(fileSystem, filePath);
            },
            errorMessage ?? $"Failed to write file: {filePath}"
        );
    }

    /// <summary>
    /// Windows does this in two steps: the old file becomes the backup, then the new one gets its name. When only the second one fails, the old file gets its name back.
    /// </summary>
    private static void Swap(IFileSystem fileSystem, string tempPath, string filePath, string backupPath)
    {
        try
        {
            fileSystem.File.Replace(tempPath, filePath, backupPath, ignoreMetadataErrors: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!fileSystem.File.Exists(filePath) && fileSystem.File.Exists(backupPath))
                fileSystem.File.Move(backupPath, filePath);
            throw;
        }
    }

    /// <summary>
    /// Writes what was written so far to the drive itself. The file library's own <c>Flush(true)</c> does no more than <c>Flush()</c>
    /// (Testably.Abstractions 9.0 to 11.1), so this asks the real file behind it.
    /// </summary>
    public static void FlushToDisk(this FileSystemStream stream)
    {
        stream.Flush();
        if (stream is IFileSystemExtensibility extensibility && extensibility.TryGetWrappedInstance<FileStream>(out var file))
            file.Flush(flushToDisk: true);
    }

    /// <summary>
    /// The swap itself can reach the drive later than the contents, on a Mac up to half a minute. After a power cut or a pulled-out drive the old
    /// file would be back, while another drive already knows of the new one. The swap is done either way, so this may fail.
    /// </summary>
    private static void FlushName(IFileSystem fileSystem, string filePath)
    {
        try
        {
            using var stream = fileSystem.File.Open(filePath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            stream.FlushToDisk();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
