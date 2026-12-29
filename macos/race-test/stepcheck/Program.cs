// TEST ONLY (branch dev): single steps of the launcher's own NativeBuildService. stepcheck <data folder> <game file> <step> ...     steps: status:<pack> | build:<pack> | rate:<pack>[:<number>]
// (Enhanced Frame Interpolation as Settings > Packs reads and writes it: 0 off, 1 My monitor, "none" = this build can't). <pack>: luminous or classic
using Microsoft.Extensions.DependencyInjection;
using WheelWizard;
using WheelWizard.ApplicationData;
using WheelWizard.CustomDistributions;
using WheelWizard.Native;
using WheelWizard.Settings;
using WheelWizard.Shared.IO;

var failures = 0;
void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); if (!ok) failures++; }
var services = new ServiceCollection();
services.AddWheelWizardServices(new FixedLocation(args[0]));
using var provider = services.BuildServiceProvider();
var settings = provider.GetRequiredService<ISettingsManager>();
settings.LoadSettings();
settings.Set(settings.GAME_LOCATION, args[1]);
var native = provider.GetRequiredService<INativeBuildService>();
foreach (var step in args.Skip(2))
{
    var parts = step.Split(':');
    var pack = Packs.FromKey(parts[1]);
    var started = DateTime.Now;
    switch (parts[0])
    {
        case "status": Console.WriteLine($"     {pack.Title}: {native.GetStatus(pack).State} - {native.GetStatus(pack).Text}"); break;
        case "build":
            var result = await native.BuildAsync(pack, new DistributionOperation(null));
            Check(result.IsSuccess, $"built in {(DateTime.Now - started).TotalSeconds:0} s{(result.IsFailure ? ": " + result.Error.Message : "")}");
            Check(native.GetStatus(pack).State == NativeBuildState.Ready, $"{native.GetStatus(pack).State} - {native.GetStatus(pack).Text}");
            break;
        case "postpone": // "Play as it is"
            native.Postpone(pack);
            Check(native.GetStatus(pack).State == NativeBuildState.Ready, $"{native.GetStatus(pack).State} - {native.GetStatus(pack).Text}");
            break;
        case "rate":
            if (parts.Length > 2) Check(native.SetFrameRate(pack, uint.Parse(parts[2])).IsSuccess, $"written: {parts[2]}");
            Console.WriteLine($"     setting: {native.GetFrameRate(pack)?.ToString() ?? "none"}");
            break;
        default: Check(false, "unknown step"); break;
    }
}
return failures;

sealed class FixedLocation(string path) : IApplicationDataLocation
{
    public string DirectoryPath => path;
    public string DefaultDirectoryPath => path;
    public bool IsCustom => false;
    public string? PortableFolderPath => null;
    public bool TryUseExisting(string folderPath, out string errorMessage, bool remember = true) => throw new NotSupportedException();
    public bool TryMove(string requestedPath, out string errorMessage, out DirectoryMoveContentsResult moveResult, IProgress<double>? progress = null) => throw new NotSupportedException();
    public bool TryReset(out string errorMessage) => throw new NotSupportedException();
    public bool TryRevertMove(string previousPath, string newPath, out string errorMessage) => throw new NotSupportedException();
    public bool TryCleanupPartialMove(string destinationPath, out string errorMessage) => throw new NotSupportedException();
    public bool TryValidateTarget(string requestedPath, out string normalizedTarget, out string currentPath, out string errorMessage, out bool requiresMove) => throw new NotSupportedException();
}
