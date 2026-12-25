using System.Text.Json.Serialization;
using Refit;

namespace WheelWizard.Mods.GameBanana;

/// <summary>What the launcher reads from GameBanana. It only reads: there is no account and nothing is sent but the search.</summary>
public interface IGameBananaApi
{
    [Get("/apiv12/Mod/Index")]
    Task<ModListAnswer> GetModsAsync(
        [AliasAs("_aFilters[Generic_Game]")] int game,
        [AliasAs("_sSort")] string sort,
        [AliasAs("_nPage")] int page,
        [AliasAs("_nPerpage")] int perPage
    );

    [Get("/apiv12/Util/Search/Results")]
    Task<ModListAnswer> SearchAsync(
        [AliasAs("_sSearchString")] string text,
        [AliasAs("_idGameRow")] int game,
        [AliasAs("_sModelName")] string kind,
        [AliasAs("_nPage")] int page
    );

    [Get("/apiv12/Mod/{id}/ProfilePage")]
    Task<ModAnswer> GetModAsync(int id);

    /// <summary>The names of the files inside an archive, one per line.</summary>
    [Get("/apiv11/File/{id}/RawFileList")]
    Task<string> GetFileListAsync(int id);
}

public sealed class ModListAnswer
{
    [JsonPropertyName("_aMetadata")]
    public ListInfo? Info { get; init; }

    [JsonPropertyName("_aRecords")]
    public List<ModRecord>? Mods { get; init; }

    public sealed class ListInfo
    {
        [JsonPropertyName("_bIsComplete")]
        public bool IsLastPage { get; init; }
    }
}

public sealed class ModRecord
{
    [JsonPropertyName("_idRow")]
    public int Id { get; init; }

    [JsonPropertyName("_sName")]
    public string? Name { get; init; }

    [JsonPropertyName("_sVersion")]
    public string? Version { get; init; }

    [JsonPropertyName("_aSubmitter")]
    public Member? Author { get; init; }

    [JsonPropertyName("_aRootCategory")]
    public ModCategory? Category { get; init; }

    [JsonPropertyName("_aPreviewMedia")]
    public PreviewMedia? Media { get; init; }

    [JsonPropertyName("_nLikeCount")]
    public int Likes { get; init; }

    /// <summary>It has an age rating, for violence for example.</summary>
    [JsonPropertyName("_bHasContentRatings")]
    public bool IsRated { get; init; }

    [JsonPropertyName("_bHasFiles")]
    public bool? HasFiles { get; init; }
}

public sealed class ModAnswer
{
    [JsonPropertyName("_idRow")]
    public int Id { get; init; }

    [JsonPropertyName("_sName")]
    public string? Name { get; init; }

    [JsonPropertyName("_sVersion")]
    public string? Version { get; init; }

    [JsonPropertyName("_sText")]
    public string? Html { get; init; }

    [JsonPropertyName("_aSubmitter")]
    public Member? Author { get; init; }

    [JsonPropertyName("_aPreviewMedia")]
    public PreviewMedia? Media { get; init; }

    [JsonPropertyName("_nLikeCount")]
    public int Likes { get; init; }

    [JsonPropertyName("_nDownloadCount")]
    public int Downloads { get; init; }

    [JsonPropertyName("_aFiles")]
    public List<ModFileRecord>? Files { get; init; }
}

/// <summary>"Skins", "UI", "Tracks" and so on</summary>
public sealed class ModCategory
{
    [JsonPropertyName("_sName")]
    public string? Name { get; init; }
}

public sealed class Member
{
    [JsonPropertyName("_sName")]
    public string? Name { get; init; }
}

public sealed class PreviewMedia
{
    [JsonPropertyName("_aImages")]
    public List<Picture>? Pictures { get; init; }

    public sealed class Picture
    {
        [JsonPropertyName("_sBaseUrl")]
        public string? Folder { get; init; }

        [JsonPropertyName("_sFile")]
        public string? File { get; init; }

        /// <summary>530 pixels wide. Only a mod's first picture has copies in other sizes, and only those smaller than itself.</summary>
        [JsonPropertyName("_sFile530")]
        public string? Medium { get; init; }

        /// <summary>800 pixels wide.</summary>
        [JsonPropertyName("_sFile800")]
        public string? Large { get; init; }
    }
}

public sealed class ModFileRecord
{
    [JsonPropertyName("_idRow")]
    public int Id { get; init; }

    [JsonPropertyName("_sFile")]
    public string? Name { get; init; }

    [JsonPropertyName("_sDescription")]
    public string? Description { get; init; }

    [JsonPropertyName("_nFilesize")]
    public long Size { get; init; }

    [JsonPropertyName("_sMd5Checksum")]
    public string? Md5 { get; init; }

    [JsonPropertyName("_sAvResult")]
    public string? VirusScan { get; init; }
}
