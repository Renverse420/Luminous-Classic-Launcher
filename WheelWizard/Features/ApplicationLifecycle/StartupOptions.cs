using WheelWizard.ApplicationData.Placement;
using WheelWizard.CustomDistributions;

namespace WheelWizard.ApplicationLifecycle;

/// <param name="LaunchPack">The pack <c>--launch luminous|classic</c> asked to start, or <see langword="null"/>.</param>
/// <param name="Uninstall">Windows' list of installed apps started the program to uninstall it.</param>
public sealed record StartupOptions(PackDefinition? LaunchPack, bool Uninstall = false)
{
    public static StartupOptions Parse(IReadOnlyList<string> arguments)
    {
        PackDefinition? launch = null;
        var uninstall = false;
        for (var index = 0; index < arguments.Count; ++index)
        {
            var argument = arguments[index];
            string? target = null;
            if (
                argument.Equals("--launch", StringComparison.OrdinalIgnoreCase) || argument.Equals("-l", StringComparison.OrdinalIgnoreCase)
            )
            {
                if (index + 1 < arguments.Count)
                    target = arguments[++index];
            }
            else if (argument.Equals(WindowsInstalledAppEntry.UninstallArgument, StringComparison.OrdinalIgnoreCase))
                uninstall = true;
            else if (argument.StartsWith("--launch=", StringComparison.OrdinalIgnoreCase))
                target = argument["--launch=".Length..].Trim();

            launch = target?.ToLowerInvariant() switch
            {
                "luminous" or "lum" or "luminousredux" => Packs.Luminous,
                "classic" or "ctgpc" or "ctgpclassic" => Packs.Classic,
                _ => launch,
            };
        }

        return new StartupOptions(launch, uninstall);
    }
}
