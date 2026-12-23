using System.IO.Abstractions;

namespace WheelWizard.Shared.IO;

public static class FileSystemOperations
{
    public static bool IsDirectoryEmpty(this IFileSystem fileSystem, string path)
    {
        if (!fileSystem.Directory.Exists(path))
            return true;

        foreach (var _ in fileSystem.Directory.EnumerateFileSystemEntries(path))
            return false;

        return true;
    }

    public static OperationResult<string[]> FindFilesByExtension(this IFileSystem fileSystem, string folderPath, string searchPattern)
    {
        try
        {
            return fileSystem.Directory.GetFiles(folderPath, searchPattern, SearchOption.AllDirectories);
        }
        catch (Exception ex)
        {
            return new OperationError { Message = $"Failed to find files: {ex.Message}", Exception = ex };
        }
    }

    public static OperationResult TryDeleteFile(this IFileSystem fileSystem, string filePath)
    {
        return TryCatch(() => fileSystem.File.Delete(filePath), $"Failed to delete file: {filePath}");
    }

    public static void WriteAllTextCreatingDirectory(this IFileSystem fileSystem, string path, string contents)
    {
        var directoryPath = fileSystem.Path.GetDirectoryName(path);

        if (!string.IsNullOrEmpty(directoryPath) && !fileSystem.Directory.Exists(directoryPath))
            fileSystem.Directory.CreateDirectory(directoryPath);

        fileSystem.File.WriteAllText(path, contents);
    }

    public static OperationResult DeleteDirectoryIfExists(this IFileSystem fileSystem, string directory)
    {
        try
        {
            if (fileSystem.Directory.Exists(directory))
                fileSystem.Directory.Delete(directory, true);

            return Ok();
        }
        catch (Exception ex)
        {
            return new OperationError { Message = $"{ex.Message}", Exception = ex };
        }
    }

    /// <summary>Every file below <paramref name="folder"/>, without those that a link in it leads to.</summary>
    public static IEnumerable<string> EnumerateOwnFiles(this IFileSystem fileSystem, string folder) =>
        fileSystem.Directory.Exists(folder)
            ? fileSystem.Directory.EnumerateFiles(
                folder,
                "*",
                new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.ReparsePoint,
                }
            )
            : [];

    /// <summary>The size of everything in <paramref name="folder"/>, as far as it can be read.</summary>
    public static long MeasureFolder(this IFileSystem fileSystem, string folder)
    {
        long size = 0;
        try
        {
            foreach (var file in fileSystem.EnumerateOwnFiles(folder))
                size += fileSystem.FileInfo.New(file).Length;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A file that was just deleted; the rest is what is shown.
        }
        return size;
    }

    public static OperationResult EnsureDirectory(this IFileSystem fileSystem, string path)
    {
        return TryCatch(() => fileSystem.Directory.CreateDirectory(path), "Failed to ensure directory exists: " + path);
    }
}
