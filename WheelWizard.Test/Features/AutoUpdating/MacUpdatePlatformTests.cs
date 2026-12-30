using System.Diagnostics;
using System.IO.Abstractions;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Testably.Abstractions;
using Testably.Abstractions.Testing;
using WheelWizard.AutoUpdating.Platforms;
using WheelWizard.GitHub.Domain;
using WheelWizard.Shared.Downloads;
using WheelWizard.Shared.Platform;
using WheelWizard.Shared.Processes;
using WheelWizard.Test.Shared;

namespace WheelWizard.Test.Features.AutoUpdating;

public class MacUpdatePlatformTests
{
    private const string Name = "LuminousClassicLauncher_macOS_arm64.dmg";

    private static GithubAsset Update(string? content = null) =>
        new()
        {
            Name = Name,
            BrowserDownloadUrl = $"https://example.test/{Name}",
            Digest = content is null ? null : $"sha256:{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)))}",
        };

    [Theory]
    [InlineData(Architecture.Arm64, "LuminousClassicLauncher_macOS_arm64.dmg")]
    [InlineData(Architecture.X64, "LuminousClassicLauncher_macOS_Intel.dmg")]
    public void AssetSelection_GoesByTheMac(Architecture mac, string name)
    {
        var fixture = new Fixture();
        // An Intel copy runs on Apple silicon too, so its own architecture says nothing.
        fixture.Application.Architecture.Returns(Architecture.X64);
        fixture.Environment.OSArchitecture.Returns(mac);
        string[] names =
        [
            "LuminousClassicLauncher.exe",
            "LuminousClassicLauncher_arm64_Linux",
            "LuminousClassicLauncher_Linux",
            "LuminousClassicLauncher_macOS_arm64.dmg",
            "LuminousClassicLauncher_macOS_Intel.dmg",
        ];
        var release = new GithubRelease
        {
            TagName = "v1.0.0",
            Assets = [.. names.Select(asset => new GithubAsset { Name = asset, BrowserDownloadUrl = $"https://example.test/{asset}" })],
        };

        Assert.Equal(name, fixture.Platform.GetAssetForCurrentPlatform(release)!.Name);
        release.Assets.RemoveAll(asset => asset.Name.EndsWith(".dmg"));
        Assert.Null(fixture.Platform.GetAssetForCurrentPlatform(release));
    }

    [Fact]
    public async Task Update_PutsTheNewAppInPlace_ThenRestarts()
    {
        var fixture = new Fixture();

        Assert.True((await fixture.Platform.ExecuteUpdateAsync(Update("image"))).IsSuccess);

        Assert.Equal("new", fixture.InstalledVersion);
        Received.InOrder(() =>
        {
            fixture.Processes.Start(Arg.Is<ProcessStartInfo>(info => info.FileName == "/bin/sh"));
            fixture.Application.Exit(0);
        });
        var start = (ProcessStartInfo)fixture.Processes.ReceivedCalls().Single().GetArguments()[0]!;
        Assert.Equal(["4711", Fixture.App, Fixture.WorkFolder], start.ArgumentList.Skip(3));
        Assert.DoesNotContain('\r', start.ArgumentList[1]);
        // The running copy still uses its old files; the script removes them once it is gone.
        Assert.Equal("old", fixture.Fs.File.ReadAllText($"{Fixture.WorkFolder}/previous.app/{Fixture.Executable}"));
        Assert.Contains(fixture.ToolCalls, call => call.StartsWith("hdiutil detach "));
    }

    [Fact]
    public async Task Update_ReplacesWhatAnInterruptedOneLeft()
    {
        var fixture = new Fixture();
        fixture.Fs.Directory.CreateDirectory($"{Fixture.WorkFolder}/previous.app/Contents");

        Assert.True((await fixture.Platform.ExecuteUpdateAsync(Update())).IsSuccess);

        Assert.Equal("new", fixture.InstalledVersion);
    }

    [Theory]
    [InlineData("download")]
    [InlineData("checksum")]
    [InlineData("hdiutil attach")]
    [InlineData("ditto")]
    [InlineData("codesign")]
    [InlineData("other image")]
    public async Task FailureBeforeTheSwap_LeavesTheInstalledAppAlone(string failing)
    {
        var fixture = new Fixture { Failing = failing };

        var result = await fixture.Platform.ExecuteUpdateAsync(Update(failing == "checksum" ? "another image" : "image"));

        Assert.True(result.IsFailure);
        fixture.AssertNothingChanged();
        if (failing is not ("download" or "checksum" or "hdiutil attach"))
            Assert.Contains(fixture.ToolCalls, call => call.StartsWith("hdiutil detach "));
    }

    [Fact]
    public async Task ReadOnlyFolder_IsExplainedBeforeAnythingIsDownloaded()
    {
        var fixture = new Fixture();
        fixture.Fs.Intercept.Creating(FileSystemTypes.Directory, _ => throw new IOException("Read-only file system"));

        var result = await fixture.Platform.ExecuteUpdateAsync(Update());

        Assert.True(result.IsFailure);
        Assert.Contains("move it to the Applications folder", result.Error.Message);
        Assert.Empty(fixture.Downloads.ReceivedCalls());
        fixture.AssertNothingChanged();
    }

    [Theory]
    [InlineData(Fixture.App)]
    [InlineData(Fixture.WorkFolder + "/" + MacUpdatePlatform.AppName)]
    public async Task RefusedSwap_KeepsTheOldApp(string refusedMove)
    {
        var fixture = new Fixture();
        fixture.Fs.Intercept.Event(
            _ => throw new UnauthorizedAccessException("Operation not permitted"),
            change => change.ChangeType == WatcherChangeTypes.Renamed && change.OldPath == refusedMove
        );

        var result = await fixture.Platform.ExecuteUpdateAsync(Update());

        Assert.True(result.IsFailure);
        Assert.Contains("did not let the launcher replace itself", result.Error.Message);
        fixture.AssertNothingChanged();
    }

    [Fact]
    public async Task FailedRestart_PutsTheOldAppBack()
    {
        var fixture = new Fixture();
        fixture.Processes.When(value => value.Start(Arg.Any<ProcessStartInfo>())).Do(_ => throw new IOException("blocked"));

        Assert.True((await fixture.Platform.ExecuteUpdateAsync(Update())).IsFailure);

        Assert.Equal("old", fixture.InstalledVersion);
        Assert.False(fixture.Fs.Directory.Exists(Fixture.WorkFolder));
        fixture.Application.DidNotReceive().Exit(Arg.Any<int>());
    }

    [Fact]
    public async Task CancelledDownload_LeavesTheInstalledAppAlone()
    {
        var fixture = new Fixture();
        using var cancellation = new CancellationTokenSource();
        fixture.DuringDownload = cancellation.Cancel;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => fixture.Platform.ExecuteUpdateAsync(Update(), cancellationToken: cancellation.Token)
        );

        fixture.AssertNothingChanged();
    }

    [Fact]
    public async Task CopyOutsideAnApp_IsNotUpdated()
    {
        var fixture = new Fixture();
        fixture.Application.ExecutablePath.Returns("/Users/player/LuminousClassicLauncher");

        Assert.True((await fixture.Platform.ExecuteUpdateAsync(Update())).IsFailure);

        Assert.Empty(fixture.Downloads.ReceivedCalls());
    }

    [MacFact]
    public async Task RealTools_ReplaceTheAppAndStartTheNewOne()
    {
        var files = new RealFileSystem();
        // With a space, as the app's own name has them too.
        var root = files.Directory.CreateTempSubdirectory("lcl update ").FullName;
        // Stands for the running launcher: the new one may only start once it is gone.
        using var launcher = Process.Start("/bin/sleep", "60");
        try
        {
            var started = files.Path.Combine(root, "started.txt");
            var image = files.Path.Combine(root, "release.dmg");
            var source = files.Path.Combine(root, "image");
            var app = files.Path.Combine(root, "Applications", MacUpdatePlatform.AppName);
            WriteRealApp(files, app, "old", started);
            WriteRealApp(files, files.Path.Combine(source, MacUpdatePlatform.AppName), "new", started);
            RunTool("hdiutil", "create", "-srcfolder", source, "-volname", "Launcher test", image);

            var fixture = new Fixture();
            fixture.Application.ExecutablePath.Returns(files.Path.Combine(app, Fixture.Executable));
            fixture.Application.Id.Returns(launcher.Id);
            fixture.Application.When(application => application.Exit(0)).Do(_ => launcher.Kill());
            var downloads = Substitute.For<IDownloadService>();
            downloads
                .DownloadAsync(
                    Update().BrowserDownloadUrl,
                    Arg.Any<string>(),
                    true,
                    Arg.Any<IProgress<DownloadProgress>>(),
                    Arg.Any<CancellationToken>()
                )
                .Returns(call =>
                {
                    files.File.Copy(image, call.ArgAt<string>(1));
                    return Ok(call.ArgAt<string>(1));
                });
            var platform = new MacUpdatePlatform(
                files,
                downloads,
                fixture.Application,
                new ProcessLauncher(),
                new UnixProcessService(),
                fixture.Environment,
                NullLogger<MacUpdatePlatform>.Instance
            );

            var result = await platform.ExecuteUpdateAsync(Update());

            Assert.True(result.IsSuccess, result.Error?.Message);
            var workFolder = files.Path.Combine(root, "Applications", MacUpdatePlatform.WorkFolderName);
            for (var tries = 0; tries < 150 && (!files.File.Exists(started) || files.Directory.Exists(workFolder)); tries++)
                await Task.Delay(200);
            Assert.Equal("new", files.File.ReadAllText(started).Trim());
            Assert.Equal([app], files.Directory.GetFileSystemEntries(files.Path.Combine(root, "Applications")));
        }
        finally
        {
            if (!launcher.HasExited)
                launcher.Kill();
            files.Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>A signed app that writes its version into a file when it is started.</summary>
    private static void WriteRealApp(IFileSystem files, string app, string version, string startedFile)
    {
        var executable = files.Path.Combine(app, Fixture.Executable);
        files.Directory.CreateDirectory(files.Path.GetDirectoryName(executable)!);
        files.File.WriteAllText(executable, $"#!/bin/sh\necho {version} > '{startedFile}'\n");
        RunTool("chmod", "+x", executable);
        // A script names no architecture; without the list, Apple silicon would ask for Rosetta.
        files.File.WriteAllText(
            files.Path.Combine(app, "Contents", "Info.plist"),
            $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <plist version="1.0"><dict>
              <key>CFBundleExecutable</key><string>LuminousClassicLauncher</string>
              <key>CFBundleIdentifier</key><string>io.github.renverse420.LuminousClassicLauncher.UpdateTest</string>
              <key>CFBundlePackageType</key><string>APPL</string>
              <key>CFBundleVersion</key><string>{version}</string>
              <key>LSArchitecturePriority</key><array><string>arm64</string><string>x86_64</string></array>
            </dict></plist>
            """
        );
        RunTool("codesign", "--force", "--sign", "-", app);
    }

    private static void RunTool(string tool, params string[] arguments)
    {
        var result = new UnixProcessService().Run(tool, arguments, out _, out var error);
        Assert.True(result.IsSuccess && result.Value == 0, $"{tool}: {error}");
    }

    /// <summary>An installed app on a fake Mac, whose disk image tools hand out a new one.</summary>
    private sealed class Fixture
    {
        // Renamed by its player, which the update keeps.
        public const string App = "/Applications/My Launcher.app";
        public const string WorkFolder = "/Applications/" + MacUpdatePlatform.WorkFolderName;
        public const string Executable = "Contents/MacOS/LuminousClassicLauncher";

        public MockFileSystem Fs { get; } = new(options => options.SimulatingOperatingSystem(SimulationMode.MacOS));
        public IDownloadService Downloads { get; } = Substitute.For<IDownloadService>();
        public IApplicationProcess Application { get; } = Substitute.For<IApplicationProcess>();
        public IProcessLauncher Processes { get; } = Substitute.For<IProcessLauncher>();
        public IUnixProcessService Tools { get; } = Substitute.For<IUnixProcessService>();
        public IRuntimeEnvironment Environment { get; } = Substitute.For<IRuntimeEnvironment>();
        public IUpdatePlatform Platform { get; }
        public List<string> ToolCalls { get; } = [];
        public string? Failing { get; init; }
        public Action? DuringDownload { get; set; }
        public string InstalledVersion => Fs.File.ReadAllText($"{App}/{Executable}");

        public Fixture()
        {
            WriteApp(App, "old");
            Application.ExecutablePath.Returns($"{App}/{Executable}");
            Application.Id.Returns(4711);
            Environment.OSArchitecture.Returns(Architecture.Arm64);
            Downloads
                .DownloadAsync(
                    Arg.Any<string>(),
                    Arg.Any<string>(),
                    true,
                    Arg.Any<IProgress<DownloadProgress>>(),
                    Arg.Any<CancellationToken>()
                )
                .Returns(call =>
                {
                    if (Failing == "download")
                        return Fail("offline");
                    Fs.File.WriteAllText(call.ArgAt<string>(1), "image");
                    DuringDownload?.Invoke();
                    return Ok(call.ArgAt<string>(1));
                });
            Tools
                .Run(Arg.Any<string>(), Arg.Any<IEnumerable<string>>(), out Arg.Any<string>(), out Arg.Any<string>())
                .Returns(call =>
                {
                    var arguments = call.ArgAt<IEnumerable<string>>(1).ToArray();
                    var line = $"{call.ArgAt<string>(0)} {string.Join(' ', arguments)}";
                    ToolCalls.Add(line);
                    call[2] = "";
                    call[3] = "";
                    if (Failing is not null && line.StartsWith(Failing))
                        return Ok(1);
                    if (line.StartsWith("hdiutil attach"))
                        WriteApp(Fs.Path.Combine(arguments[^2], Failing == "other image" ? "Other.app" : MacUpdatePlatform.AppName), "new");
                    if (line.StartsWith("ditto"))
                        WriteApp(arguments[1], Fs.File.ReadAllText($"{arguments[0]}/{Executable}"));
                    return Ok(0);
                });
            Platform = new MacUpdatePlatform(
                Fs,
                Downloads,
                Application,
                Processes,
                Tools,
                Environment,
                NullLogger<MacUpdatePlatform>.Instance
            );
        }

        public void AssertNothingChanged()
        {
            Assert.Equal("old", InstalledVersion);
            Assert.Equal([App], Fs.Directory.GetFileSystemEntries("/Applications"));
            Assert.Empty(Processes.ReceivedCalls());
            Application.DidNotReceive().Exit(Arg.Any<int>());
        }

        private void WriteApp(string app, string version)
        {
            Fs.Directory.CreateDirectory(Fs.Path.GetDirectoryName($"{app}/{Executable}")!);
            Fs.File.WriteAllText($"{app}/{Executable}", version);
        }
    }
}
