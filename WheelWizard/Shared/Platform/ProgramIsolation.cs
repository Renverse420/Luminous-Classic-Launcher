using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace WheelWizard.Shared.Platform;

/// <summary>What may keep the launcher's files to itself: a Store app's environment or a security program's sandbox.</summary>
/// <param name="Name">The program that isolates the launcher, or <c>null</c> when it was not recognized.</param>
/// <param name="IsStoreApp">Whether <paramref name="Name"/> is a Microsoft Store app.</param>
/// <param name="LoadedLibraries">Libraries of other companies inside the launcher: a sandbox usually is one of them.</param>
public sealed record ProgramIsolation(string? Name, bool IsStoreApp, IReadOnlyList<string> LoadedLibraries)
{
    // The libraries these programs load into what they run in a sandbox.
    private static readonly Dictionary<string, string> Sandboxes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["cmdvrt64.dll"] = "Comodo",
        ["SbieDll.dll"] = "Sandboxie",
    };

    public static bool IsInStoreApp => OperatingSystem.IsWindows() && GetStoreApp() is not null;

    public static ProgramIsolation Inspect()
    {
        if (!OperatingSystem.IsWindows())
            return new(null, false, []);

        var libraries = ReadLibraries();
        var storeApp = GetStoreApp();
        var sandbox = libraries.Select(library => Sandboxes.GetValueOrDefault(library.Name)).FirstOrDefault(name => name is not null);
        return new(
            storeApp ?? sandbox,
            storeApp is not null,
            libraries
                .Where(library => library.IsForeign)
                .Select(library => $"{library.Name} ({library.Company})")
                .Distinct()
                .Order()
                .ToList()
        );
    }

    private static List<(string Name, string Company, bool IsForeign)> ReadLibraries()
    {
        var result = new List<(string Name, string Company, bool IsForeign)>();
        try
        {
            using var process = Process.GetCurrentProcess();
            foreach (ProcessModule module in process.Modules)
            {
                using (module)
                {
                    var company = module.FileVersionInfo.CompanyName?.Trim();
                    // The launcher's own libraries are unpacked to a folder named .net.
                    var isOwn =
                        module.FileName == Environment.ProcessPath
                        || module.FileName.Contains(
                            $"{Path.DirectorySeparatorChar}.net{Path.DirectorySeparatorChar}",
                            StringComparison.Ordinal
                        )
                        || module.FileName.StartsWith(AppContext.BaseDirectory, StringComparison.OrdinalIgnoreCase);
                    var isWindows = company?.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) == true;
                    result.Add((module.ModuleName, string.IsNullOrEmpty(company) ? "unknown" : company, !isOwn && !isWindows));
                }
            }
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or IOException)
        {
            // The list only helps to find the cause; what was read until here is still useful.
        }
        return result;
    }

    private static string? GetStoreApp()
    {
        var length = 256u;
        var name = new StringBuilder((int)length);
        return GetCurrentPackageFamilyName(ref length, name) == 0 ? name.ToString().Split('_')[0] : null;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFamilyName(ref uint length, StringBuilder name);
}
