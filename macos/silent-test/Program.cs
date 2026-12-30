// The launcher's own download service behind silent_proxy.py (see silent.sh): WiiCompiled's setup for this system, from GitHub, over connections that go silent as after a computer has slept.
// No window; everything in the folder that is given. Ends with "ALL FINE" or with what went wrong (exit code 1).
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using WheelWizard;
using WheelWizard.ApplicationData;
using WheelWizard.Native;
using WheelWizard.Shared.Downloads;
using WheelWizard.Shared.IO;

var bad = 0;
void Check(string what, bool isRight, string details = "")
{
    Console.WriteLine($"{(isRight ? "ok   " : "WRONG")} {what}{(details.Length > 0 ? $" ({details})" : "")}");
    if (!isRight)
        bad++;
}

Console.WriteLine($"{RuntimeInformation.OSDescription}, {RuntimeInformation.ProcessArchitecture}, .NET {Environment.Version}; proxy {Environment.GetEnvironmentVariable("HTTPS_PROXY") ?? "NONE"}");
var folder = Path.GetFullPath(args[0]);
Directory.CreateDirectory(folder);
// Each with connections of its own
IDownloadService Start()
{
    var services = new ServiceCollection();
    services.AddWheelWizardServices(new FixedLocation(Path.Combine(folder, "data")));
    return services.BuildServiceProvider().GetRequiredService<IDownloadService>();
}
var package = NativeToolchain.ForThisSystem()!.Package;
var clock = Stopwatch.StartNew();

Console.WriteLine($"-- {package.AssetName}, {package.Size:N0} bytes: silent after 40 MB, then silent from the first byte, then the rest");
var target = Path.Combine(folder, package.AssetName);
var notes = new List<string>();
long most = 0, back = 0;
var first = await Start().DownloadAsync(package.Url, target, true, new Reporter(value =>
{
    if (value.Retrying)
    {
        notes.Add(value.RetryNote);
        Console.WriteLine($"      {clock.Elapsed.TotalSeconds,5:0.0} s  {value.RetryNote}, {value.BytesReceived:N0} bytes are here");
    }
    back = Math.Max(back, most - value.BytesReceived);
    most = Math.Max(most, value.BytesReceived);
}));
Check("downloaded", first.IsSuccess, first.IsSuccess ? $"{clock.Elapsed.TotalSeconds:0} s" : first.Error.Message);
Check("the right file", File.Exists(target) && Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(target))) == package.Sha256);
Check("tried again twice", notes.SequenceEqual(["Retrying... Attempt 2", "Retrying... Attempt 3"]), string.Join(", ", notes));
Check("went on where it was", back == 0, $"{back:N0} bytes back at most");
Check("nothing else is left", Directory.GetFiles(folder).Length == 1, string.Join(", ", Directory.GetFiles(folder).Select(Path.GetFileName)));

Console.WriteLine("-- once more, silent after 10 MB, and Cancel in the silence");
using var cancel = new CancellationTokenSource();
var pressed = new Stopwatch();
var watch = new Reporter(value =>
{
    if (value.BytesReceived > 9_000_000 && !pressed.IsRunning)
    {
        pressed.Start();
        cancel.CancelAfter(3000);
    }
});
try
{
    await Start().DownloadAsync(package.Url, target + "2", true, watch, cancel.Token);
    Check("cancelled", false, "it went on");
}
catch (OperationCanceledException)
{
    Check("cancelled at once", pressed.ElapsedMilliseconds < 4000, $"{pressed.ElapsedMilliseconds - 3000} ms after Cancel");
}
Check("nothing of it is left", Directory.GetFiles(folder).Length == 1);
Console.WriteLine(bad == 0 ? "ALL FINE" : $"{bad} WRONG");
return bad == 0 ? 0 : 1;

sealed class Reporter(Action<DownloadProgress> report) : IProgress<DownloadProgress>
{
    public void Report(DownloadProgress value) => report(value);
}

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
