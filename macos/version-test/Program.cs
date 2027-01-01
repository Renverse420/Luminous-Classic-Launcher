// TEST ONLY: the launcher's own code installs v5 Beta 68 and updates it to v5.0.0.0 from a pretend GitHub: lclupd <work> <iso> <dolphin> <zip 68> <zip 5.0.0.0> <json 68> <json both> <json in use>
using System.IO.Compression;
using Microsoft.Extensions.DependencyInjection;
using WheelWizard;
using WheelWizard.ApplicationData;
using WheelWizard.CustomDistributions;
using WheelWizard.Settings;
using WheelWizard.Shared;
using WheelWizard.Shared.IO;
var (work, iso, dolphinExe, zip68, zip5, json68, jsonBoth, json) = (args[0], args[1], args[2], args[3], args[4], args[5], args[6], args[7]);
var failures = 0;
void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); if (!ok) failures++; }
var data = Path.Combine(work, "data"); var user = Path.Combine(work, "dolphin-user"); var card = Path.Combine(work, "card");
foreach (var d in new[] { data, Path.Combine(user, "Config"), card }) Directory.CreateDirectory(d);
var services = new ServiceCollection(); services.AddWheelWizardServices(new FixedLocation(data)); using var provider = services.BuildServiceProvider();
var settings = provider.GetRequiredService<ISettingsManager>(); settings.LoadSettings();
settings.Set(settings.DOLPHIN_LOCATION, dolphinExe); settings.Set(settings.USER_FOLDER_PATH, user); settings.Set(settings.GAME_LOCATION, iso);
var it = provider.GetRequiredService<ICustomDistributionSingletonService>().Get(Packs.Classic); var paths = provider.GetRequiredService<ICustomDistributionPaths>(); var releases = provider.GetRequiredService<IPackReleaseService>();
async Task<bool> Run(Func<DistributionOperation, Task<OperationResult>> action, string label) { var t = DateTime.Now; var r = await action(new DistributionOperation()); Console.WriteLine($"     {label}: {(r.IsSuccess ? "done" : "FAILED: " + r.Error.Message)} in {(DateTime.Now - t).TotalSeconds:0.0} s"); return r.IsSuccess; }
static uint Crc(string f) { var c = new System.IO.Hashing.Crc32(); using var s = File.OpenRead(f); c.Append(s); return BitConverter.ToUInt32(c.GetCurrentHash()); }
int Differs(string zip, string root, Func<string, bool>? skip = null) { using var a = ZipFile.OpenRead(zip); var n = 0; foreach (var e in a.Entries.Where(e => !e.FullName.EndsWith('/') && skip?.Invoke(e.FullName) != true)) { var p = Path.Combine(root, e.FullName); if (!File.Exists(p) || new FileInfo(p).Length != e.Length || Crc(p) != e.Crc32) { if (n++ < 4) Console.WriteLine($"     differs: {e.FullName}"); } } return n; }
File.Copy(json68, json, true);
var root68 = paths.GetRootFolderPath(Packs.Classic);
Check(await Run(it.InstallAsync, "install v5 Beta 68"), "installed"); Check(it.InstalledVersion?.Name == "v5 Beta 68", $"it is {it.InstalledVersion?.Name}"); Check(Differs(zip68, root68) == 0, "every file of Beta 68 is there");
var mine = Path.Combine(paths.GetMyStuffFolderPath(Packs.Classic), "n_Circuit32_n.brstm"); Directory.CreateDirectory(Path.GetDirectoryName(mine)!); File.WriteAllText(mine, "a mod"); Console.WriteLine($"     mod: {Path.GetRelativePath(root68, mine)}");
var save = Path.Combine(root68, "Riivolution", "save", "RetroWFC_NoVR", "RMCP", "rksys.dat"); Directory.CreateDirectory(Path.GetDirectoryName(save)!); File.WriteAllText(save, "save");
File.Copy(jsonBoth, json, true); var list = await releases.GetReleasesAsync(Packs.Classic, refresh: true); Console.WriteLine("     releases: " + string.Join(", ", list.Value.Select(r => $"{r.Tag} ({r.Number}: {r.Full?.Name})")));
var status = (await it.GetCurrentStatusAsync()).Value; Console.WriteLine($"     status: {status}"); var isOld = args.Length > 8;
if (isOld) { Check(status == WheelWizard.Models.Enums.WheelWizardStatus.Ready, "the launcher before 1.14 sees no new version, and no error"); Check(await Run(it.UpdateAsync, "update"), "its update does nothing"); Check(it.InstalledVersion?.Number == 68 && Differs(zip68, root68) == 0, "Beta 68 is untouched"); }
else
{
    Check(status == WheelWizard.Models.Enums.WheelWizardStatus.OutOfDate, "an update is offered"); Check(await Run(it.UpdateAsync, "update"), "updated"); Check(it.InstalledVersion?.Name == "v5.0.0", $"it is {it.InstalledVersion?.Name}");
    Check(Differs(zip5, root68) == 0, "every file of v5.0.0.0 is there"); Check(!Directory.Exists(Path.Combine(root68, "ctgpclassicB")), "the betas' folder is gone"); Check(File.Exists(Path.Combine(root68, "ctgpclassic", "My Stuff", "n_Circuit32_n.brstm")) && File.Exists(save), "the mod and the save are still there");
    Check((await it.GetCurrentStatusAsync()).Value == WheelWizard.Models.Enums.WheelWizardStatus.Ready, "status: ready");
    using var z = ZipFile.OpenRead(zip5); var names = z.Entries.Select(e => e.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase); var more = Directory.EnumerateFiles(Path.Combine(root68, "ctgpclassic"), "*", SearchOption.AllDirectories).Select(p => Path.GetRelativePath(root68, p).Replace('\\', '/')).Where(p => !names.Contains(p)).ToList(); Check(more.Count == 1, $"nothing is left over but the mod: {string.Join(", ", more.Take(5))}");
    // the card of a console that has played
    foreach (var (f, t) in new[] { ("ctgpclassic/Settings.pul", "settings"), ("ctgpclassic/Ghosts/00fd79a2/a.rkg", "time"), ("ctgpclassic/TrackUpdates/0123456789ab", "x") }) { var p = Path.Combine(card, f); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, t); }
    var sd = provider.GetRequiredService<ISdCardInstaller>(); var plan = sd.Plan(Packs.Classic, card, includeWads: true); Check(plan.IsSuccess && (await sd.CopyAsync(plan.Value, new DistributionOperation())).IsSuccess, $"copied to a card: {plan.Value.Files.Count} files");
    Check(Differs(zip5, card) == 0, "every file of v5.0.0.0 is on the card"); Check(File.ReadAllText(Path.Combine(card, "ctgpclassic/Settings.pul")) == "settings" && File.Exists(Path.Combine(card, "ctgpclassic/Ghosts/00fd79a2/a.rkg")), "what the console saved is untouched");
    Check(await Run(it.ReinstallAsync, "reinstall"), "reinstalled"); Check(Differs(zip5, root68) == 0 && File.Exists(Path.Combine(root68, "ctgpclassic", "My Stuff", "n_Circuit32_n.brstm")), "all there again, with the mod");
}
Console.WriteLine(failures == 0 ? "ALL PASSED" : $"{failures} FAILED"); return failures == 0 ? 0 : 1;
sealed class FixedLocation(string path) : IApplicationDataLocation
{
    public string DirectoryPath => path;
    public string DefaultDirectoryPath => path;
    public bool IsCustom => false;
    public bool TryMove(string requestedPath, out string errorMessage, out DirectoryMoveContentsResult moveResult, IProgress<double>? progress = null) => throw new NotSupportedException();
    public bool TryReset(out string errorMessage) => throw new NotSupportedException();
    public bool TryRevertMove(string previousPath, string newPath, out string errorMessage) => throw new NotSupportedException();
    public bool TryCleanupPartialMove(string destinationPath, out string errorMessage) => throw new NotSupportedException();
    public bool TryValidateTarget(string requestedPath, out string normalizedTarget, out string currentPath, out string errorMessage, out bool requiresMove) => throw new NotSupportedException();
    public bool TryUseExisting(string folderPath, out string errorMessage, bool remember = true) => throw new NotSupportedException();
    public string? PortableFolderPath => null!;
}
