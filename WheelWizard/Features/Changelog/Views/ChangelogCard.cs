using System.Globalization;
using WheelWizard.CustomDistributions;

namespace WheelWizard.Changelog.Views;

/// <summary>One version on the page.</summary>
public sealed class ChangelogCard(PackChangelog changelog, ChangelogBeta beta)
{
    public string Name => beta.Name;
    public IReadOnlyList<ChangelogLine> Changes => beta.Changes;

    /// <summary>"1/1/2027", as the game writes it; empty for what has none.</summary>
    public string Date { get; } = beta.Date?.ToString("M'/'d'/'yyyy", CultureInfo.InvariantCulture) ?? string.Empty;
    public bool HasDate => Date.Length > 0;

    /// <summary>The beta that is on this computer, and the track update.</summary>
    public bool IsInstalled { get; } =
        changelog.Installed is { } installed
        && (beta.TrackUpdate is { } number ? number == changelog.InstalledTracks : beta.Number == installed.Number);

    /// <summary>Out, but not on this computer yet. Without the pack that is every beta, so none is marked.</summary>
    public bool IsNew { get; } = changelog.Installed is not null && !changelog.IsInstalled(beta);

    public bool LooksLike(ChangelogCard other) =>
        Name == other.Name && IsInstalled == other.IsInstalled && IsNew == other.IsNew && Changes.SequenceEqual(other.Changes);
}
