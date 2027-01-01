// Drives the launcher's NativeBuildService for real: WiiCompiled from GitHub, the J disc, both packs the launcher installed.
// usage: nativecheck <dataDir> <gameIso> <dolphinExe> <dolphinUser>
using Microsoft.Extensions.DependencyInjection;
using WheelWizard;
using WheelWizard.ApplicationData;
using WheelWizard.CustomDistributions;
using WheelWizard.Native;
using WheelWizard.Settings;
using WheelWizard.Shared;
using WheelWizard.Shared.IO;

var data = args[0];
var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok)
        failures++;
}

var services = new ServiceCollection();
services.AddWheelWizardServices(new FixedLocation(data));
using var provider = services.BuildServiceProvider();
var settings = provider.GetRequiredService<ISettingsManager>();
settings.LoadSettings();
settings.Set(settings.DOLPHIN_LOCATION, args[2]);
settings.Set(settings.USER_FOLDER_PATH, args[3]);
settings.Set(settings.GAME_LOCATION, args[1]);
var native = provider.GetRequiredService<INativeBuildService>();
var distributions = provider.GetRequiredService<ICustomDistributionSingletonService>();
Check(native.IsSupported, "supported here");
var packs = Packs.All.Where(pack => distributions.Get(pack).InstalledVersion != null).ToList();
Check(packs.Count != 0, "a pack is installed");
foreach (var pack in Packs.All)
    Console.WriteLine(
        $"     {pack.Title}: installed {distributions.Get(pack).InstalledVersion?.Name}, native: {native.GetStatus(pack).State} - {native.GetStatus(pack).Text}"
    );

var lastMessage = "";
var progress = new Progress<DistributionProgress>(p =>
{
    if (p.Message != null && p.Message != lastMessage)
    {
        lastMessage = p.Message;
        Console.WriteLine($"     {DateTime.Now:HH:mm:ss} {p.Message}{(p.Percent is { } pc ? $" ({pc}%)" : "")}");
    }
});
foreach (var pack in packs)
{
    Console.WriteLine($"== {pack.Title}: build");
    var started = DateTime.Now;
    var result = await native.BuildAsync(pack, new DistributionOperation(progress));
    await Task.Delay(200);
    Check(result.IsSuccess, $"built in {(DateTime.Now - started).TotalSeconds:0} s{(result.IsFailure ? ": " + result.Error.Message : "")}");
    var status = native.GetStatus(pack);
    Check(status.State == NativeBuildState.Ready, $"status: {status.State} - {status.Text}");
}

// (A pack with a single choice in its XML has no other one: both packs since Luminous Beta 175 and CTGP Classic v5 Beta 63)
if (packs.Contains(Packs.Luminous) && provider.GetRequiredService<ICustomDistributionPaths>().ReadXml(Packs.Luminous)?.Choices.Count > 1)
{
    // The save choice is built in: another choice makes the build out of date
    var choice = settings.Get(settings.LUMINOUS_SAVE_CHOICE);
    settings.Set(settings.LUMINOUS_SAVE_CHOICE, choice == 1 ? 2 : 1);
    Check(
        native.GetStatus(Packs.Luminous).State == NativeBuildState.Outdated,
        $"another save choice: {native.GetStatus(Packs.Luminous).Text}"
    );
    settings.Set(settings.LUMINOUS_SAVE_CHOICE, choice);
    Check(native.GetStatus(Packs.Luminous).State == NativeBuildState.Ready, "back to the built choice: ready");
}

// Retro WFC's login code: built in; Play asks the server once, and builds again for a new code, or for the first one after a build without a connection
foreach (var pack in packs)
{
    var file = Path.Combine(data, "Native", pack.Id == PackId.Classic ? "Classic" : "Luminous", "build.json");
    var built = File.ReadAllText(file);
    var info = System.Text.Json.Nodes.JsonNode.Parse(built)!;
    Check(
        (bool)info["RetroWfc"]! && ((string)info["LoginSha256"]!).Length == 64 && !native.GetStatus(pack).Text.Contains("without"),
        $"{pack.Title}: Retro WFC is built in - {native.GetStatus(pack).Text}"
    );
    foreach (
        var (sha, reason) in new[]
        {
            ((string)info["LoginSha256"]!, ""),
            (new string('0', 64), "new login code"),
            ("", "can be reached now"),
        }
    )
    {
        info["LoginSha256"] = sha;
        info["RetroWfc"] = sha.Length != 0;
        File.WriteAllText(file, info.ToJsonString());
        var later = new ServiceCollection();
        later.AddWheelWizardServices(new FixedLocation(data));
        using var again = later.BuildServiceProvider();
        var options = again.GetRequiredService<ISettingsManager>();
        options.LoadSettings();
        options.Set(options.GAME_LOCATION, args[1]);
        var service = again.GetRequiredService<INativeBuildService>();
        Check(service.GetStatus(pack).State == NativeBuildState.Ready, "  before asking the server: ready");
        await service.CheckLoginCodeAsync(pack);
        var status = service.GetStatus(pack);
        Check(
            reason.Length == 0
                ? status.State == NativeBuildState.Ready
                : status.State == NativeBuildState.Outdated && status.Text.Contains(reason),
            $"  after asking: {status.State} - {status.Text}"
        );
    }
    File.WriteAllText(file, built);
}

Console.WriteLine(failures == 0 ? "ALL PASSED" : $"{failures} FAILED");
return failures == 0 ? 0 : 1;

sealed class FixedLocation(string path) : IApplicationDataLocation
{
    public string DirectoryPath => path;
    public string DefaultDirectoryPath => path;
    public bool IsCustom => false;
    public string? PortableFolderPath => null;

    public bool TryUseExisting(string folderPath, out string errorMessage, bool remember = true) => throw new NotSupportedException();

    public bool TryMove(
        string requestedPath,
        out string errorMessage,
        out DirectoryMoveContentsResult moveResult,
        IProgress<double>? progress = null
    ) => throw new NotSupportedException();

    public bool TryReset(out string errorMessage) => throw new NotSupportedException();

    public bool TryRevertMove(string previousPath, string newPath, out string errorMessage) => throw new NotSupportedException();

    public bool TryCleanupPartialMove(string destinationPath, out string errorMessage) => throw new NotSupportedException();

    public bool TryValidateTarget(
        string requestedPath,
        out string normalizedTarget,
        out string currentPath,
        out string errorMessage,
        out bool requiresMove
    ) => throw new NotSupportedException();
}
