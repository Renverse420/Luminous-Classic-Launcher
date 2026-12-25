using System.IO.Abstractions;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using WheelWizard.ApplicationData;
using WheelWizard.Shared.Downloads;
using WheelWizard.Shared.Services;

namespace WheelWizard.Mods.GameBanana;

public enum ModOrder
{
    Newest,
    MostDownloaded,
    MostLiked,
}

public sealed record OnlineMod(int Id, string Name, string Author, string? PictureUrl, int Likes);

public sealed record OnlineModList(IReadOnlyList<OnlineMod> Mods, bool HasMore);

public sealed record OnlineModDetails(
    int Id,
    string Name,
    string Author,
    string? Version,
    string Text,
    IReadOnlyList<string> PictureUrls,
    int Likes,
    int Downloads,
    IReadOnlyList<OnlineModFile> Files
)
{
    public string PageUrl => $"https://gamebanana.com/mods/{Id}";
}

public sealed record OnlineModFile(int Id, string Name, string? Description, long Size, string? Md5, bool IsClean);

/// <param name="Url">Without a slash at the end.</param>
public sealed record GameBananaAddress(string Url);

/// <summary>
/// GameBanana's mods for Mario Kart Wii. Those with an age rating are left out, because many who play this game are children, and
/// so is what My Stuff has no use for: tracks, and mods named after another pack, which add to what only that pack has.
/// </summary>
public interface IGameBananaMods
{
    /// <param name="page">From 1.</param>
    Task<OperationResult<OnlineModList>> FindAsync(string? search, ModOrder order, int page);

    Task<OperationResult<OnlineModDetails>> GetAsync(int id);

    /// <summary>What an archive brings for the game, before it is downloaded; <see langword="null"/> when GameBanana doesn't tell.</summary>
    Task<ModContent?> GetContentAsync(OnlineModFile file);

    /// <summary>Downloads an archive, checks it and unpacks it. Not on the list of mods yet: see <see cref="IModInstaller"/>.</summary>
    Task<OperationResult<InstalledMod>> InstallAsync(
        OnlineModDetails mod,
        OnlineModFile file,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default
    );
}

public sealed partial class GameBananaMods(
    GameBananaAddress address,
    IApiCaller<IGameBananaApi> api,
    IDownloadService downloads,
    IModInstaller installer,
    IApplicationDataLocation applicationData,
    IFileSystem files,
    ILogger<GameBananaMods> logger
) : IGameBananaMods
{
    private const int MarioKartWii = 5896;
    private const int PerPage = 24;

    public async Task<OperationResult<OnlineModList>> FindAsync(string? search, ModOrder order, int page)
    {
        var sort = order switch
        {
            ModOrder.MostDownloaded => "Generic_MostDownloaded",
            ModOrder.MostLiked => "Generic_MostLiked",
            _ => "Generic_Newest",
        };
        var text = search?.Trim() ?? "";
        var answer = await (
            text.Length == 0
                ? api.CallApiAsync(gameBanana => gameBanana.GetModsAsync(MarioKartWii, sort, page, PerPage))
                : api.CallApiAsync(gameBanana => gameBanana.SearchAsync(text, MarioKartWii, "Mod", page))
        );
        if (answer.IsFailure)
            return answer.Error;
        var records = answer.Value.Mods ?? [];
        return new OnlineModList(
            [
                .. records
                    .Where(mod => mod is { IsRated: false, Id: > 0, Name.Length: > 0 } && mod.HasFiles != false)
                    .Where(mod => mod.Category?.Name != "Tracks" && !AnotherPack().IsMatch(mod.Name!))
                    .Select(mod => new OnlineMod(
                        mod.Id,
                        mod.Name!,
                        mod.Author?.Name ?? "",
                        PicturesOf(mod.Media, picture => picture.Medium).FirstOrDefault(),
                        mod.Likes
                    )),
            ],
            records.Count > 0 && answer.Value.Info?.IsLastPage != true
        );
    }

    public async Task<OperationResult<OnlineModDetails>> GetAsync(int id)
    {
        var answer = await api.CallApiAsync(gameBanana => gameBanana.GetModAsync(id));
        if (answer.IsFailure)
            return answer.Error;
        var mod = answer.Value;
        return new OnlineModDetails(
            id,
            mod.Name ?? "",
            mod.Author?.Name ?? "",
            string.IsNullOrWhiteSpace(mod.Version) ? null : mod.Version.Trim(),
            ToText(mod.Html ?? ""),
            PicturesOf(mod.Media, picture => picture.Large),
            mod.Likes,
            mod.Downloads,
            [
                .. (mod.Files ?? [])
                    .Where(file => file is { Id: > 0, Name.Length: > 0 })
                    .Select(file => new OnlineModFile(
                        file.Id,
                        file.Name!,
                        string.IsNullOrWhiteSpace(file.Description) ? null : WebUtility.HtmlDecode(file.Description).Trim(),
                        file.Size,
                        file.Md5,
                        file.VirusScan is null or "" or "clean"
                    )),
            ]
        );
    }

    public async Task<ModContent?> GetContentAsync(OnlineModFile file)
    {
        var id = file.Id;
        var answer = await api.CallApiAsync(gameBanana => gameBanana.GetFileListAsync(id));
        var names = answer.IsSuccess
            ? answer.Value.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            : [];
        return names.Length == 0 ? null : await Task.Run(() => ModContent.Read(names));
    }

    public async Task<OperationResult<InstalledMod>> InstallAsync(
        OnlineModDetails mod,
        OnlineModFile file,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        if (!file.IsClean)
            return Fail(t("mods.virus_scan"));
        var folder = files.Path.Combine(applicationData.DirectoryPath, "Downloads", "Mods");
        // The type decides how it is unpacked; the rest of the name stays out of the file system.
        var archive = files.Path.Combine(folder, file.Id + files.Path.GetExtension(file.Name).ToLowerInvariant());
        try
        {
            // The address is made here instead of taken from the answer, so that it can't lead anywhere else.
            var downloaded = await downloads.DownloadAsync(
                $"{address.Url}/dl/{file.Id}",
                archive,
                useExactPath: true,
                progress,
                cancellationToken
            );
            if (downloaded.IsFailure)
                return downloaded.Error;
            if (!await IsIntactAsync(archive, file, cancellationToken))
                return Fail(t("mods.damaged_download"));
            return await installer.UnpackAsync(
                archive,
                new(mod.Name, mod.Author, mod.Version, mod.Id, file.Id),
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // An antivirus has taken it away, for example.
            logger.LogWarning(exception, "A mod's download could not be opened");
            return new OperationError { Message = t("mods.unreadable", new { reason = exception.Message }), Exception = exception };
        }
        finally
        {
            // With what is left of a download that was cut off when the launcher ended
            TryDelete(folder);
        }
    }

    private async Task<bool> IsIntactAsync(string archive, OnlineModFile file, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(file.Md5))
            return files.FileInfo.New(archive).Length == file.Size;
        await using var stream = files.File.OpenRead(archive);
        var hash = Convert.ToHexString(await MD5.HashDataAsync(stream, cancellationToken));
        return hash.Equals(file.Md5, StringComparison.OrdinalIgnoreCase);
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
            logger.LogWarning(exception, "A mod's download could not be deleted");
        }
    }

    /// <param name="size">One of its smaller copies. A picture that isn't larger than that has none.</param>
    private static List<string> PicturesOf(PreviewMedia? media, Func<PreviewMedia.Picture, string?> size) =>
        [
            .. (media?.Pictures ?? [])
                .Where(picture =>
                    Uri.TryCreate(picture.Folder, UriKind.Absolute, out var folder)
                    && folder.Scheme == Uri.UriSchemeHttps
                    && (folder.Host == "gamebanana.com" || folder.Host.EndsWith(".gamebanana.com", StringComparison.Ordinal))
                    && !string.IsNullOrEmpty(picture.File)
                )
                .Select(picture => $"{picture.Folder}/{size(picture) ?? picture.File}"),
        ];

    /// <summary>The description as plain text: no pictures, links or colors from a web page inside the launcher.</summary>
    public static string ToText(string html)
    {
        var text = HiddenParts().Replace(html, "");
        text = Spaces().Replace(text, " ");
        text = ListItems().Replace(text, "\n• ");
        text = LineBreaks().Replace(text, "\n");
        text = WebUtility.HtmlDecode(Tags().Replace(text, "")).Replace('\u00A0', ' ');
        text = string.Join('\n', text.Split('\n').Select(line => line.Trim()));
        return EmptyLines().Replace(text, "\n\n").Trim();
    }

    [GeneratedRegex(@"\bretro ?rewind\b|\bRR\b", RegexOptions.IgnoreCase)]
    private static partial Regex AnotherPack();

    [GeneratedRegex(@"<(script|style)\b.*?</\1\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex HiddenParts();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"<li\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex ListItems();

    [GeneratedRegex(@"<br\s*/?>|</(p|div|h[1-6]|ul|ol|tr|blockquote)\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex LineBreaks();

    [GeneratedRegex(@"<[^>]*>")]
    private static partial Regex Tags();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex EmptyLines();
}
