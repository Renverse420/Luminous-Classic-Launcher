using System.IO.Abstractions;
using WheelWizard.Shared.IO;
using WheelWizard.Shared.Platform;

namespace WheelWizard.ApplicationData;

public sealed class ApplicationDataDirectories
{
    /// <summary>A program with this file next to it is portable: everything it needs stays in that folder.</summary>
    public const string PortableMarkerName = "portable-lcl.txt";

    /// <summary>The folder's name in AppData. Portable copies made before there was a choice have it next to the program too.</summary>
    public const string FolderName = "LuminousClassicLauncher";

    /// <summary>The data's folder next to a program that was installed or made portable.</summary>
    private const string PlacedDataFolderName = "Data";

    public string DefaultDirectoryPath { get; }
    public string OverrideFilePath { get; }

    /// <summary>The folder a portable program keeps everything in, otherwise <see langword="null"/>.</summary>
    public string? PortableFolderPath { get; }

    /// <param name="ignorePortable">The folders of a launcher that is not portable, although this one may be.</param>
    public ApplicationDataDirectories(IFileSystem fileSystem, IRuntimeEnvironment environment, bool ignorePortable = false)
    {
        var sandboxed = environment.IsFlatpakSandboxed(fileSystem);
        var portable = !ignorePortable && !sandboxed && fileSystem.File.Exists(PortableMarkerName);
        PortableFolderPath = portable ? fileSystem.Path.NormalizePath(".") : null;
        var baseDirectory = PortableFolderPath ?? environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        DefaultDirectoryPath = portable
            ? DataFolderNextTo(fileSystem, baseDirectory)
            : fileSystem.Path.NormalizePath(fileSystem.Path.Combine(baseDirectory, FolderName));
        OverrideFilePath = fileSystem.Path.Combine(baseDirectory, "luminous-classic-launcher-appdata-location");
    }

    /// <summary>Where a program in <paramref name="programFolder"/> keeps its data when that is next to it.</summary>
    public static string DataFolderNextTo(IFileSystem fileSystem, string programFolder)
    {
        var earlier = fileSystem.Path.Combine(programFolder, FolderName);
        var isEarlier =
            fileSystem.Directory.Exists(earlier) && fileSystem.File.Exists(fileSystem.Path.Combine(programFolder, PortableMarkerName));
        return isEarlier ? earlier : InstalledDataFolder(fileSystem, programFolder);
    }

    /// <summary>The same for an installed program, which never has the earlier name.</summary>
    public static string InstalledDataFolder(IFileSystem fileSystem, string programFolder) =>
        fileSystem.Path.Combine(programFolder, PlacedDataFolderName);
}
