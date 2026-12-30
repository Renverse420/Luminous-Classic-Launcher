using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Testably.Abstractions.Testing;
using WheelWizard.AutoUpdating;
using WheelWizard.AutoUpdating.Platforms;
using WheelWizard.GitHub.Domain;
using WheelWizard.Shared.Downloads;
using WheelWizard.Shared.Processes;

namespace WheelWizard.Test.Features.AutoUpdating;

public class UpdatePlatformTests
{
    private static GithubAsset Update(string? digest = null) =>
        new()
        {
            Name = "update",
            BrowserDownloadUrl = "https://example.test/update",
            Digest = digest,
        };

    /// <summary>
    /// What came is compared with GitHub's checksum before anything is changed, and before anybody is asked for administrator rights. Without a checksum it is
    /// taken as it was before.
    /// </summary>
    [Theory]
    [InlineData("windows")]
    [InlineData("windows, protected folder")]
    [InlineData("linux")]
    public async Task OnlyTheFileThatGitHubHas_IsInstalled(string system)
    {
        var right = Convert.ToHexString(SHA256.HashData("new"u8));
        foreach (
            var (digest, isTaken) in new[]
            {
                ($"sha256:{right.ToLowerInvariant()}", true),
                ($"SHA256:{right}", true),
                ("sha512:00", true), // one that this version doesn't know
                (null, true),
                ($"sha256:{new string('0', 64)}", false),
                ($"sha256:{new string('0', 63)}", true), // no checksum, but a mistake of whoever wrote it down
                ($"sha256:{new string('x', 64)}", true),
            }
        )
        {
            var fixture = new Fixture(system != "linux");
            if (system == "windows, protected folder")
                fixture.ProtectFolder();
            fixture.Presentation.ConfirmElevationAsync().Returns(true);
            fixture.DownloadSucceeds();

            var result = await fixture.Platform.ExecuteUpdateAsync(Update(digest));

            Assert.Equal((digest, isTaken), (digest, result.IsSuccess));
            fixture.Application.Received(isTaken ? 1 : 0).Exit(0);
            if (isTaken)
                continue;
            Assert.Contains("isn't the file that GitHub has", result.Error!.Message);
            Assert.Empty(fixture.Processes.ReceivedCalls());
            Assert.Equal([fixture.Application.ExecutablePath!], fixture.Fs.Directory.GetFiles(fixture.Directory));
            Assert.Equal("old", fixture.Fs.File.ReadAllText(fixture.Application.ExecutablePath!));
            if (fixture.Fs.Directory.Exists(fixture.Fs.Path.GetTempPath()))
                Assert.Empty(fixture.Fs.Directory.EnumerateDirectories(fixture.Fs.Path.GetTempPath(), "LuminousClassicLauncher-update-*"));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompletedDownload_StartsScriptBeforeExiting(bool windows)
    {
        var fixture = new Fixture(windows);
        fixture
            .Downloads.DownloadAsync(
                Arg.Any<string>(),
                Arg.Any<string>(),
                true,
                Arg.Any<IProgress<DownloadProgress>>(),
                Arg.Any<CancellationToken>()
            )
            .Returns(call =>
            {
                fixture.Fs.File.WriteAllText(call.ArgAt<string>(1), "new");
                return Ok(call.ArgAt<string>(1));
            });

        Assert.True((await fixture.Platform.ExecuteUpdateAsync(Update())).IsSuccess);

        Received.InOrder(() =>
        {
            fixture.Processes.Start(Arg.Is<ProcessStartInfo>(info => info.FileName == (windows ? "powershell.exe" : "/usr/bin/env")));
            fixture.Application.Exit(0);
        });
        var scriptPath = fixture.Fs.Path.Combine(fixture.Directory, windows ? "update.ps1" : "update.sh");
        var script = fixture.Fs.File.ReadAllText(scriptPath);
        Assert.Contains(windows ? "Rename-Item" : "mv ", script);
        Assert.Contains(windows ? "WheelWizard_new.exe" : "WheelWizard_new", script);
        Assert.Equal("old", fixture.Fs.File.ReadAllText(fixture.Application.ExecutablePath!));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedDownload_DoesNotStartScriptOrExit(bool windows)
    {
        var fixture = new Fixture(windows);
        fixture
            .Downloads.DownloadAsync(
                Arg.Any<string>(),
                Arg.Any<string>(),
                true,
                Arg.Any<IProgress<DownloadProgress>>(),
                Arg.Any<CancellationToken>()
            )
            .Returns(Fail("offline"));

        var result = await fixture.Platform.ExecuteUpdateAsync(Update());

        Assert.True(result.IsFailure);
        Assert.Equal("offline", result.Error.Message);
        Assert.Empty(fixture.Processes.ReceivedCalls());
        fixture.Application.DidNotReceive().Exit(Arg.Any<int>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancelledDownload_DoesNotStartScriptOrExit(bool windows)
    {
        var fixture = new Fixture(windows);
        using var cancellation = new CancellationTokenSource();
        fixture
            .Downloads.DownloadAsync(Arg.Any<string>(), Arg.Any<string>(), true, Arg.Any<IProgress<DownloadProgress>>(), cancellation.Token)
            .Returns(call =>
            {
                cancellation.Cancel();
                fixture.Fs.File.WriteAllText(call.ArgAt<string>(1), "new");
                return Ok(call.ArgAt<string>(1));
            });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => fixture.Platform.ExecuteUpdateAsync(Update(), cancellationToken: cancellation.Token)
        );

        Assert.Empty(fixture.Processes.ReceivedCalls());
        fixture.Application.DidNotReceive().Exit(Arg.Any<int>());
    }

    [Fact]
    public async Task FolderThatCanBeChanged_IsNotAskedAbout()
    {
        var fixture = new Fixture(true);
        fixture.Application.IsAdministrator.Returns(false);
        fixture.DownloadSucceeds();

        Assert.True((await fixture.Platform.ExecuteUpdateAsync(Update())).IsSuccess);

        await fixture.Presentation.DidNotReceive().ConfirmElevationAsync();
        fixture.Processes.Received(1).Start(Arg.Is<ProcessStartInfo>(info => info.Verb != "runas"));
        fixture.Application.Received(1).Exit(0);
    }

    // As administrator the launcher could be another Windows account, which has none of the player's settings.
    [Fact]
    public async Task ProtectedFolder_OnlyTheExchangeIsElevated()
    {
        var fixture = new Fixture(true);
        fixture.ProtectFolder();
        fixture.Presentation.ConfirmElevationAsync().Returns(true);
        fixture.DownloadSucceeds();
        var started = new List<ProcessStartInfo>();
        fixture.Processes.Start(Arg.Do<ProcessStartInfo>(started.Add));

        Assert.True((await fixture.Platform.ExecuteUpdateAsync(Update())).IsSuccess);

        Assert.Equal(2, started.Count);
        Assert.All(started, info => Assert.Equal("powershell.exe", info.FileName));
        Assert.Equal("runas", started[0].Verb);
        Assert.DoesNotContain("Start-Process", Script(started[0]));
        Assert.Contains(Convert.ToHexString(SHA256.HashData("new"u8)), Script(started[0]));
        Assert.NotEqual("runas", started[1].Verb);
        Assert.Contains($"Start-Process -FilePath '{fixture.Application.ExecutablePath}'", Script(started[1]));
        fixture.Application.Received(1).Exit(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProtectedFolder_WithoutTheRights_TheLauncherGoesOn(bool confirmed)
    {
        var fixture = new Fixture(true);
        fixture.ProtectFolder();
        fixture.Presentation.ConfirmElevationAsync().Returns(confirmed);
        fixture.DownloadSucceeds();
        fixture.Processes.When(value => value.Start(Arg.Any<ProcessStartInfo>())).Do(_ => throw new Win32Exception(1223));

        Assert.True((await fixture.Platform.ExecuteUpdateAsync(Update())).IsFailure);

        await fixture.Presentation.Received(1).ConfirmElevationAsync();
        fixture.Application.DidNotReceive().Exit(Arg.Any<int>());
        Assert.Empty(fixture.Fs.Directory.EnumerateDirectories(fixture.Fs.Path.GetTempPath(), "LuminousClassicLauncher-update-*"));
    }

    private static string Script(ProcessStartInfo info) =>
        Encoding.Unicode.GetString(Convert.FromBase64String(info.Arguments.Split(' ')[^1]));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedScriptStart_DoesNotExit(bool windows)
    {
        var fixture = new Fixture(windows);
        fixture
            .Downloads.DownloadAsync(
                Arg.Any<string>(),
                Arg.Any<string>(),
                true,
                Arg.Any<IProgress<DownloadProgress>>(),
                Arg.Any<CancellationToken>()
            )
            .Returns(call =>
            {
                fixture.Fs.File.WriteAllText(call.ArgAt<string>(1), "new");
                return Ok(call.ArgAt<string>(1));
            });
        fixture.Processes.When(value => value.Start(Arg.Any<ProcessStartInfo>())).Do(_ => throw new IOException("blocked"));

        Assert.True((await fixture.Platform.ExecuteUpdateAsync(Update())).IsFailure);

        fixture.Application.DidNotReceive().Exit(Arg.Any<int>());
    }

    [Theory]
    [InlineData(Architecture.X64, "LuminousClassicLauncher_Linux")]
    [InlineData(Architecture.Arm64, "LuminousClassicLauncher_arm64_Linux")]
    public void LinuxAssetSelection_UsesInjectedProcessArchitecture(Architecture architecture, string name)
    {
        var fixture = new Fixture(false);
        fixture.Application.Architecture.Returns(architecture);
        var release = new GithubRelease
        {
            TagName = "v1.0.0",
            Assets =
            [
                new() { Name = "LuminousClassicLauncher_Linux", BrowserDownloadUrl = "https://example.test/LuminousClassicLauncher_Linux" },
                new()
                {
                    Name = "LuminousClassicLauncher_arm64_Linux",
                    BrowserDownloadUrl = "https://example.test/LuminousClassicLauncher_arm64_Linux",
                },
            ],
        };
        Assert.Equal(name, fixture.Platform.GetAssetForCurrentPlatform(release)!.Name);
    }

    private sealed class Fixture
    {
        public MockFileSystem Fs { get; }
        public IDownloadService Downloads { get; } = Substitute.For<IDownloadService>();
        public IApplicationProcess Application { get; } = Substitute.For<IApplicationProcess>();
        public IProcessLauncher Processes { get; } = Substitute.For<IProcessLauncher>();
        public IUpdatePresentation Presentation { get; } = Substitute.For<IUpdatePresentation>();
        public IUpdatePlatform Platform { get; }
        public string Directory { get; }

        public void DownloadSucceeds() =>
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
                    Fs.File.WriteAllText(call.ArgAt<string>(1), "new");
                    return Ok(call.ArgAt<string>(1));
                });

        public void ProtectFolder()
        {
            Application.IsAdministrator.Returns(false);
            Fs.Directory.CreateDirectory(Fs.Path.GetTempPath());
            Fs.Intercept.Event(
                _ => throw new UnauthorizedAccessException(),
                change =>
                    change.ChangeType == WatcherChangeTypes.Created && change.Path.StartsWith(Directory, StringComparison.OrdinalIgnoreCase)
            );
        }

        public Fixture(bool windows)
        {
            Fs = new MockFileSystem(options => options.SimulatingOperatingSystem(windows ? SimulationMode.Windows : SimulationMode.Linux));
            Directory = windows ? "C:\\Application Files" : "/application files";
            Fs.Directory.CreateDirectory(Directory);
            var executable = Fs.Path.Combine(Directory, windows ? "WheelWizard.exe" : "WheelWizard");
            Fs.File.WriteAllText(executable, "old");
            Application.ExecutablePath.Returns(executable);
            Application.WorkingDirectory.Returns(Directory);
            Application.IsAdministrator.Returns(true);
            Platform = windows
                ? new WindowsUpdatePlatform(Fs, Downloads, Application, Processes, Presentation)
                : new LinuxUpdatePlatform(Fs, Downloads, Application, Processes);
        }
    }
}
