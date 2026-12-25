using System.IO.Abstractions;
using Microsoft.Extensions.Logging;
using SharpCompress.Archives;
using SharpCompress.Common;
using WheelWizard.Shared.IO;
using Path = System.IO.Path;

namespace WheelWizard.Mods;

/// <summary>What is known about a mod besides its files.</summary>
public sealed record ModOrigin(
    string Name,
    string? Author = null,
    string? Version = null,
    int? GameBananaId = null,
    int? GameBananaFile = null
);

public interface IModInstaller
{
    /// <summary>
    /// Unpacks what the game has a use for into the launcher's own folder; nothing in a pack changes. The mod is not on
    /// <see cref="IModLibrary"/>'s list yet, so that the player can choose a version first.
    /// </summary>
    /// <param name="source">An archive (zip, 7z, rar), a folder, or a single file for the game.</param>
    /// <param name="progress">In percent.</param>
    Task<OperationResult<InstalledMod>> UnpackAsync(
        string source,
        ModOrigin origin,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default
    );
}

public sealed class ModInstaller(IModLibrary library, IFileSystem files, TimeProvider time, ILogger<ModInstaller> logger) : IModInstaller
{
    public static IReadOnlyList<string> ArchiveTypes { get; } = [".zip", ".7z", ".rar"];

    // The whole game is smaller. An archive that claims less than it holds must not fill the drive either.
    private const long MaxBytes = 4L * 1024 * 1024 * 1024;
    private int _isCleared;

    public Task<OperationResult<InstalledMod>> UnpackAsync(
        string source,
        ModOrigin origin,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default
    ) => Task.Run(() => Unpack(source, origin, progress, cancellationToken), cancellationToken);

    private OperationResult<InstalledMod> Unpack(
        string source,
        ModOrigin origin,
        IProgress<int>? progress,
        CancellationToken cancellationToken
    )
    {
        var id = Guid.NewGuid().ToString("N");
        // Only complete mods get a name without the dot; what a crash leaves behind is cleared away at the next one.
        var folder = files.Path.Combine(library.FolderPath, "." + id);
        try
        {
            ClearLeftovers();
            var isArchive = files.File.Exists(source) && ArchiveTypes.Contains(files.Path.GetExtension(source).ToLowerInvariant());
            var names = (isArchive ? ListArchive(source) : ListFiles(source, cancellationToken)).Take(ModContent.MaxFiles + 1).ToList();
            var content = ModContent.Read(names);
            if (names.Count > ModContent.MaxFiles || content.IsTooLarge)
                return Fail(t("mods.too_many_files"));
            if (content.Parts.Count == 0)
                return Fail(ReasonForNothing(content, names));

            // Each folder of the mod gets a number for a name: no odd letters, no paths that are too long.
            var folders = content.Parts.Select((_, index) => (index + 1).ToString()).ToList();
            var targets = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var index = 0; index < content.Parts.Count; index++)
            {
                files.Directory.CreateDirectory(files.Path.Combine(folder, folders[index]));
                foreach (var file in content.Parts[index].Files)
                    targets[file.Path] = files.Path.Combine(folder, folders[index], file.Game.Name);
            }

            if (isArchive)
                ExtractArchive(source, targets, progress, cancellationToken);
            else
                CopyFiles(source, targets, progress, cancellationToken);

            var suggested = content.Suggest();
            var mod = new InstalledMod
            {
                Id = id,
                Name = origin.Name,
                Author = origin.Author,
                Version = origin.Version,
                GameBananaId = origin.GameBananaId,
                GameBananaFile = origin.GameBananaFile,
                Added = time.GetUtcNow(),
                Parts =
                [
                    .. content.Parts.Select(
                        (part, index) =>
                            new InstalledModPart(
                                folders[index],
                                content.NameOf(part),
                                suggested.Contains(part),
                                [.. part.Files.Select(file => file.Game.Name)]
                            )
                    ),
                ],
                Unused = content.Unused,
                Tracks = content.Tracks,
            };
            files.Directory.Move(folder, library.GetFolderPath(mod));
            return mod;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "The mod could not be added");
            return new OperationError
            {
                Message =
                    exception is CryptographicException
                        ? t("mods.locked_archive")
                        : t("mods.unreadable", new { reason = exception.Message }),
                Exception = exception,
            };
        }
        finally
        {
            TryDelete(folder);
        }
    }

    private static string ReasonForNothing(ModContent content, IReadOnlyCollection<string> names)
    {
        if (content.Unused > 0)
            return t("mods.only_unknown");
        if (content.Tracks > 0)
            return t("mods.only_tracks");
        return names.Any(name => ArchiveTypes.Contains(Path.GetExtension(name).ToLowerInvariant()))
            ? t("mods.archives_inside")
            : t("mods.nothing_for_the_game");
    }

    private IEnumerable<string> ListArchive(string source)
    {
        using var stream = files.File.OpenRead(source);
        using var archive = ArchiveFactory.OpenArchive(stream);
        foreach (var entry in archive.Entries.Where(entry => !entry.IsDirectory))
            yield return Normalize(entry.Key);
    }

    private IEnumerable<string> ListFiles(string source, CancellationToken cancellationToken)
    {
        if (!files.Directory.Exists(source))
        {
            yield return files.Path.GetFileName(source);
            yield break;
        }

        foreach (var file in files.Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return Normalize(files.Path.GetRelativePath(source, file));
        }
    }

    private static string Normalize(string? path) => (path ?? "").Replace('\\', '/').Trim('/');

    private void ExtractArchive(
        string source,
        Dictionary<string, string> targets,
        IProgress<int>? progress,
        CancellationToken cancellationToken
    )
    {
        using var stream = files.File.OpenRead(source);
        using var archive = ArchiveFactory.OpenArchive(stream);
        var budget = MaxBytes;
        var done = 0;
        if (archive.IsSolid || archive.Type == ArchiveType.SevenZip)
        {
            // Front to back: every jump would unpack everything before it again.
            using var reader = archive.ExtractAllEntries();
            while (done < targets.Count && reader.MoveToNextEntry())
                if (!reader.Entry.IsDirectory)
                    Extract(reader.Entry.Key, reader.OpenEntryStream);
        }
        else
        {
            foreach (var entry in archive.Entries.Where(entry => !entry.IsDirectory))
                Extract(entry.Key, () => entry.OpenEntryStream());
        }

        void Extract(string? key, Func<Stream> open)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!targets.TryGetValue(Normalize(key), out var target))
                return;
            using (var input = open())
                budget = CopyTo(input, target, budget, cancellationToken);
            progress?.Report(++done * 100 / targets.Count);
        }
    }

    private void CopyFiles(string source, Dictionary<string, string> targets, IProgress<int>? progress, CancellationToken cancellationToken)
    {
        var budget = MaxBytes;
        var done = 0;
        foreach (var (path, target) in targets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using (var input = files.File.OpenRead(files.Directory.Exists(source) ? files.Path.Combine(source, path) : source))
                budget = CopyTo(input, target, budget, cancellationToken);
            progress?.Report(++done * 100 / targets.Count);
        }
    }

    private long CopyTo(Stream input, string target, long budget, CancellationToken cancellationToken)
    {
        using var output = files.File.Create(target);
        var buffer = new byte[1 << 16];
        while (input.Read(buffer) is > 0 and var count)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if ((budget -= count) < 0)
                throw new IOException(t("mods.too_large"));
            output.Write(buffer, 0, count);
        }

        return budget;
    }

    private void ClearLeftovers()
    {
        files.Directory.CreateDirectory(library.FolderPath);
        // Once: later on, a folder like that is another mod that is being unpacked right now.
        if (Interlocked.Exchange(ref _isCleared, 1) == 1)
            return;
        foreach (var folder in files.Directory.EnumerateDirectories(library.FolderPath, ".*").ToList())
            TryDelete(folder);
    }

    private void TryDelete(string folder)
    {
        try
        {
            if (files.Directory.Exists(folder))
                files.Directory.Delete(folder, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "What was left of a mod could not be deleted");
        }
    }
}
