using System.Reflection;

namespace WheelWizard.Branding;

/// <summary>
/// A service that provides branding information for the application.
/// </summary>
public interface IBrandingSingletonService
{
    /// <summary>
    /// The branding information for the application.
    /// </summary>
    Branding Branding { get; }
}

public class BrandingSingletonService : IBrandingSingletonService
{
    public Branding Branding { get; } =
        new()
        {
            DisplayName = "Luminous & Classic Launcher",
            Identifier = "LuminousClassicLauncher",
            Version = string.Join('.', Assembly.GetExecutingAssembly().GetName().Version?.ToString().Split('.')[..3] ?? ["0.0.0"]),

            RepositoryUrl = new("https://github.com/Renverse420/Luminous-Classic-Launcher"),
            RepositoryOwner = "Renverse420",
            RepositoryName = "Luminous-Classic-Launcher",
            UpstreamUrl = new("https://github.com/TeamWheelWizard/WheelWizard"),
        };
}
