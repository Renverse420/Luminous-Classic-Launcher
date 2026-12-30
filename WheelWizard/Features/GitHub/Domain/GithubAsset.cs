namespace WheelWizard.GitHub.Domain;

public class GithubAsset
{
    public required string BrowserDownloadUrl { get; set; }

    public required string Name { get; set; }

    /// <summary>"sha256:" and the file's checksum; null for files from before GitHub had it.</summary>
    public string? Digest { get; set; }

    private const string Sha256Mark = "sha256:";

    /// <summary>
    /// The checksum alone, in small letters. Null when there is none, and when it isn't one: with a mistake there nobody could update any more.
    /// </summary>
    public string? Sha256 =>
        Digest is not null
        && Digest.StartsWith(Sha256Mark, StringComparison.OrdinalIgnoreCase)
        && Digest.Length == Sha256Mark.Length + 64
        && Digest.AsSpan(Sha256Mark.Length).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0
            ? Digest[Sha256Mark.Length..].ToLowerInvariant()
            : null;
}
