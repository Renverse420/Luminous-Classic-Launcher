namespace WheelWizard.Branding;

/// <summary>
/// Represents the branding information for the application.
/// </summary>
public class Branding
{
    /// <summary>
    /// The display name of the application.
    /// </summary>
    public required string DisplayName { get; init; }

    /// <summary>
    /// The technical identifier for the application.
    /// </summary>
    public required string Identifier { get; init; }

    /// <summary>
    /// The version of the application.
    /// </summary>
    public required string Version { get; init; }

    /// <summary>
    /// The URL of the repository for the application.
    /// </summary>
    public required Uri RepositoryUrl { get; init; }

    /// <summary>The owner and name of that repository on GitHub, whose releases the self-update reads.</summary>
    public required string RepositoryOwner { get; init; }

    public required string RepositoryName { get; init; }

    /// <summary>The project this launcher is based on (GPL-3.0), named in About and the sidebar.</summary>
    public required Uri UpstreamUrl { get; init; }
}
