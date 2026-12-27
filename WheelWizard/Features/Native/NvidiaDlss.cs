using System.Security.Cryptography;
using WheelWizard.CustomDistributions;
using WheelWizard.Shared.Downloads;
using WheelWizard.Shared.Platform;

namespace WheelWizard.Native;

/// <summary>One of NVIDIA's files, with its exact size and SHA-256.</summary>
/// <param name="Path">Its place in NVIDIA's repository.</param>
public sealed record NvidiaDlssFile(string Path, long Size, string Sha256)
{
    public string Name => Path[(Path.LastIndexOf('/') + 1)..];
}

/// <summary>
/// NVIDIA's own files for DLSS, which the native version loads when it has them: the license, DLSS itself and its frame generation. They are
/// under NVIDIA's license and no part of the launcher: it downloads them from NVIDIA's repository for a player who wants them.
/// </summary>
public sealed record NvidiaDlssRelease(string Version, string Commit, IReadOnlyList<NvidiaDlssFile> Files)
{
    private const string Repository = "NVIDIA/DLSS";

    /// <summary>The one this launcher uses, pinned like WiiCompiled (<see cref="NativeToolkitRelease"/>).</summary>
    public static readonly NvidiaDlssRelease Pinned = new(
        "310.9.16",
        "9981c6350dc58c0ce21f024fd65e31e851c31689",
        [
            new("LICENSE.txt", 26620, "d4216e39ebef5f9b50a6712ebb37beeb5379862a67733a9999c651f21592aaf0"),
            new("lib/Windows_x86_64/rel/nvngx_dlss.dll", 58956912, "d00b5b0ab29c3ca101b70c3a5ecb3a01b7ef33766a3383a28a18623083e6123e"),
            new("lib/Windows_x86_64/rel/nvngx_dlssg.dll", 7506544, "8d59d49b36410dd6b62fef2503a5871d347415bd85d943fa0848563a95dd50c7"),
        ]
    );

    /// <summary>Tests: a folder with local copies of the files instead of the downloads (still checked against the SHA-256).</summary>
    public const string LocalFolderEnvironmentVariable = "LCL_DLSS_FOLDER";

    public int Megabytes => (int)Math.Round(Files.Sum(file => file.Size) / 1e6);

    public string LicenseUrl => $"https://github.com/{Repository}/blob/{Commit}/LICENSE.txt";

    public string UrlOf(NvidiaDlssFile file) => $"https://raw.githubusercontent.com/{Repository}/{Commit}/{file.Path}";
}

public interface INvidiaDlss
{
    /// <summary>
    /// Whether this computer has a graphics card that DLSS is made for: an NVIDIA RTX. That only decides whether it is offered; what this card
    /// and its driver can really do is the game's question to them.
    /// </summary>
    bool HasCard { get; }

    /// <summary>The folder with all of NVIDIA's files, somewhere in <paramref name="folder"/>; null when some are missing.</summary>
    string? Find(string folder);

    /// <summary>Downloads into <paramref name="folder"/> what is missing there, and checks it.</summary>
    /// <param name="downloads">Where a file is until it is checked.</param>
    Task<OperationResult> DownloadAsync(string folder, string downloads, DistributionOperation operation);
}

public sealed class NvidiaDlss(IDownloadService downloadService, IGraphicsCards cards, NvidiaDlssRelease? release = null) : INvidiaDlss
{
    private const uint Nvidia = 0x10DE;

    private readonly NvidiaDlssRelease _release = release ?? NvidiaDlssRelease.Pinned;

    public bool HasCard => cards.All.Any(RunsOn);

    /// <summary>GeForce RTX, RTX A2000, Quadro RTX 4000 and TITAN RTX; not GTX, MX or T1000, and nobody else's.</summary>
    public static bool RunsOn(GraphicsCard card) => card.Vendor == Nvidia && card.Name.Contains("RTX", StringComparison.OrdinalIgnoreCase);

    public string? Find(string folder)
    {
        var version = Path.Combine(folder, _release.Version);
        return _release.Files.All(file => IsThere(version, file)) ? version : null;
    }

    // They were checked when they came; their size is enough for every start
    private static bool IsThere(string folder, NvidiaDlssFile file) =>
        new FileInfo(Path.Combine(folder, file.Name)) is { Exists: true } found && found.Length == file.Size;

    public async Task<OperationResult> DownloadAsync(string folder, string downloads, DistributionOperation operation)
    {
        try
        {
            var version = Path.Combine(folder, _release.Version);
            Directory.CreateDirectory(version);
            Directory.CreateDirectory(downloads);
            var missing = _release.Files.Where(file => !IsThere(version, file)).ToList();
            var total = missing.Sum(file => file.Size);
            var done = 0L;
            foreach (var file in missing)
            {
                var download = Path.Combine(downloads, file.Name);
                var part = operation with { Progress = new PartOf(operation, done, file.Size, total) };
                var result = await DownloadAsync(file, download, part);
                if (result.IsFailure)
                    return result;
                File.Move(download, Path.Combine(version, file.Name), overwrite: true);
                done += file.Size;
            }
            foreach (var other in Directory.GetDirectories(folder).Where(other => Path.GetFileName(other) != _release.Version))
                TryDelete(other);
            return Ok();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new OperationError { Message = $"NVIDIA's DLSS files could not be put in place: {ex.Message}", Exception = ex };
        }
    }

    private async Task<OperationResult> DownloadAsync(NvidiaDlssFile file, string target, DistributionOperation operation)
    {
        // A download that an earlier try left behind is used when it is the right file
        if (await Sha256OfAsync(target) == file.Sha256)
            return Ok();
        operation.Report(new(Message: $"Downloading {file.Name} from NVIDIA", Percent: 0));
        var local = Environment.GetEnvironmentVariable(NvidiaDlssRelease.LocalFolderEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(local) && File.Exists(Path.Combine(local, file.Name)))
            File.Copy(Path.Combine(local, file.Name), target, overwrite: true);
        else
        {
            var result = await downloadService.DownloadDistributionAsync(_release.UrlOf(file), target, operation, useExactPath: true);
            if (result.IsFailure)
                return result.Error;
        }
        var sha = await Sha256OfAsync(target);
        if (sha == file.Sha256)
            return Ok();
        File.Delete(target);
        return Fail($"NVIDIA's {file.Name} isn't the file this launcher was made for (SHA-256 {sha}).");
    }

    /// <summary>One file's progress as that of all of them: the window works out its speed and the time left from the first file on.</summary>
    private sealed class PartOf(DistributionOperation all, long done, long size, long total) : IProgress<DistributionProgress>
    {
        public void Report(DistributionProgress value) =>
            all.Report(
                value with
                {
                    Percent = value.Percent is { } percent ? (int)((done * 100 + size * percent) / total) : null,
                    TotalBytes = value.TotalBytes is null ? null : total,
                }
            );
    }

    private static async Task<string?> Sha256OfAsync(string file)
    {
        if (!File.Exists(file))
            return null;
        await using var stream = File.OpenRead(file);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream));
    }

    private static void TryDelete(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // An open game still uses it; switching DLSS off takes it away at the latest
        }
    }
}
