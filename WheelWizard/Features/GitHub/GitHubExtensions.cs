using System.Text.Json;
using WheelWizard.GitHub.Domain;

namespace WheelWizard.GitHub;

public static class GitHubExtensions
{
    /// <summary>For tests: a server that answers like GitHub's API, so a self-update can be tried before it is released.</summary>
    public const string ApiUrlEnvironmentVariable = "LCL_GITHUB_API_URL";

    public static IServiceCollection AddGitHub(this IServiceCollection services)
    {
        var url = Environment.GetEnvironmentVariable(ApiUrlEnvironmentVariable) is { Length: > 0 } testUrl
            ? testUrl
            : "https://api.github.com";
        services.AddWhWzRefitApi<IGitHubApi>(url, new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower });

        services.AddSingleton<IGitHubSingletonService, GitHubSingletonService>();
        return services;
    }
}
