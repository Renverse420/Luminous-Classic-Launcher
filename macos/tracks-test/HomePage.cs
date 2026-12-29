// The home page and new tracks (launcher 1.11.1): the launcher's own HomeViewModel, PackLauncher, PackDistribution and TrackUpdateService together, with the pretend server.
// Only what surrounds them is made up: the settings (all set up), GitHub (the installed beta is the newest), the windows (there are none) and the start of the game (it is only counted).
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using WheelWizard.CustomDistributions;
using WheelWizard.Launching;
using WheelWizard.Models.Enums;
using WheelWizard.Mods;
using WheelWizard.Native;
using WheelWizard.Settings;
using WheelWizard.Shared;
using WheelWizard.TrackUpdates;
using WheelWizard.Views.Shell.ViewModels;
using static WheelWizard.Shared.OperationResult;

internal static class HomePage
{
    public static async Task Try(PretendServer server, PackDefinition pack, string work, Action<string, bool, string> check)
    {
        Console.WriteLine($"-- the home page, {pack.Title}");
        server.Start(pack);
        server.Mode = Mode.Fine;
        var root = Path.Combine(work, "home " + pack.Id);
        var folder = Path.Combine(root, pack.PackFolder);
        void Put(string path, byte[] data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, data);
        }
        string At(string relative) => Path.Combine([folder, .. relative.Split('/')]);
        static byte[] Data(int seed, int size)
        {
            var data = new byte[size];
            new Random(seed).NextBytes(data);
            return data;
        }
        bool Has(string relative, byte[]? data) =>
            data is null
                ? !File.Exists(At(relative))
                : File.Exists(At(relative)) && File.ReadAllBytes(At(relative)).AsSpan().SequenceEqual(data);

        Put(Path.Combine(root, "Riivolution", pack.XmlFileName), "<wiidisc/>"u8.ToArray());
        Put(At("Binaries/Version.txt"), Encoding.ASCII.GetBytes("159\r\nBeta 159\r\n"));
        Put(At("Binaries/CodeR.pul"), server.Code());
        Put(At("Binaries/Config.pul"), Data(1, 100_000));
        for (var i = 0; i < 6; i++)
            Put(At($"Tracks/{i}.szs"), Data(10 + i, 700_000 + i));

        var (paths, settings, releases, game, rest) = (
            DispatchProxy.Create<ICustomDistributionPaths, Paths>(),
            DispatchProxy.Create<ISettingsManager, Made>(),
            DispatchProxy.Create<IPackReleaseService, Made>(),
            DispatchProxy.Create<IPackLaunchService, Made>(),
            new Rest()
        );
        (((Paths)(object)paths).Root, ((Paths)(object)paths).Folder, ((Paths)(object)paths).Work) = (
            root,
            folder,
            Path.Combine(work, "home")
        );
        ((Paths)(object)paths).Xml = Path.Combine(root, "Riivolution", pack.XmlFileName);
        ((Paths)(object)paths).Active = pack;
        ((Made)(object)settings).Say = rest.Setting;
        ((Made)(object)releases).Say = (_, _) =>
            Task.FromResult<OperationResult<IReadOnlyList<PackRelease>>>(
                rest.IsOffline
                    ? new OperationError { Message = "no internet" }
                    : new PackRelease[] { new(159, "beta-159", new("full.zip", "", 1, null), []) }
            );
        ((Made)(object)game).Say = (_, _) =>
        {
            rest.Starts++;
            return Task.FromResult(Ok());
        };
        var native = DispatchProxy.Create<INativeBuildService, Made>();
        ((Made)(object)native).Say = (method, _) => method == "get_IsSupported" ? false : throw new NotSupportedException(method);
        var mods = DispatchProxy.Create<IModLaunch, Made>();
        ((Made)(object)mods).Say = (_, _) => Task.FromResult(Ok());
        var placement = DispatchProxy.Create<WheelWizard.ApplicationData.Placement.ILauncherPlacement, Made>();
        ((Made)(object)placement).Say = (method, _) =>
            method == "get_IsGameRunning" ? rest.IsGameRunning : throw new NotSupportedException(method);

        var services = new ServiceCollection();
        services.AddLogging(logging => logging.AddProvider(NullLoggerProvider.Instance)); // what goes wrong here is meant to
        services.AddTrackUpdates();
        services.AddSingleton(paths);
        services.AddSingleton(placement);
        services.AddSingleton<System.IO.Abstractions.IFileSystem>(new Testably.Abstractions.RealFileSystem());
        using var provider = services.BuildServiceProvider();
        var tracks = provider.GetRequiredService<ITrackUpdateService>();
        var distributions = new CustomDistributionSingletonService(
            provider.GetRequiredService<System.IO.Abstractions.IFileSystem>(),
            NullLoggerFactory.Instance,
            settings,
            DispatchProxy.Create<WheelWizard.Shared.Downloads.IDownloadService, Made>(),
            paths,
            releases,
            tracks
        );
        var launchers = DispatchProxy.Create<ILauncherProvider, Made>();
        ILauncher launcher = new PackLauncher(pack, game, distributions, rest, native, mods, tracks, settings);
        ((Made)(object)launchers).Say = (_, _) => launcher;
        using var home = new HomeViewModel(
            launchers,
            paths,
            distributions,
            DispatchProxy.Create<IDolphinLaunchService, Made>(),
            settings,
            rest,
            rest
        );

        async Task<bool> Until(Func<bool> done)
        {
            for (var i = 0; i < 300 && !done(); i++)
                await Task.Delay(50);
            return done();
        }
        string Now() => $"{home.Status}, \"{home.VersionText}\"";
        void Check(string what, bool isRight) =>
            check(what, isRight, Now() + (rest.Errors.Count > 0 ? ", said: " + rest.Errors[^1].Replace(work, "<temp folder>") : ""));

        // nothing new
        await home.RefreshAsync();
        Check("nothing new: Play", home.Status == WheelWizardStatus.Ready && home.VersionText.EndsWith(" · newest"));

        // tracks come out while the page is open: found after ten minutes, not before
        (string, byte[]?)[] one =
        [
            ("/Binaries/Config.pul", Data(2, 101_000)),
            ("/Race/Course/572.szs", Data(5, 9_500_000)),
            ("/Race/Course/3.szs", Data(6, 6_000_000)),
            ("/Race/Course/5.szs", null),
            ("/Binaries/Tracks.txt", "1 1A2B3C4D\n#159 2026-12-26\nTrack Update 1\n- New: A Track by Somebody\n"u8.ToArray()),
        ];
        server.Publish(1, one);
        server.Asked.Clear();
        await home.CheckForNewsAsync();
        await Task.Delay(300);
        Check("a look right after the last one: the server isn't asked", home.Status == WheelWizardStatus.Ready && server.Asked.Count == 0);
        rest.Ahead += TimeSpan.FromMinutes(11);
        await home.CheckForNewsAsync();
        Check(
            "ten minutes later: Update",
            await Until(() => home.Status == WheelWizardStatus.NewTracks)
                && home.VersionText == "Beta 159 · Track Update 1 is out"
                && home.CanExecuteMain
        );

        // Update brings them, nothing is started
        await home.ExecuteMainAsync();
        await Until(() => home.Status == WheelWizardStatus.Ready);
        Check(
            "pressed: the tracks are in, the button is Play, no game was started",
            home.Status == WheelWizardStatus.Ready
                && home.VersionText.EndsWith(", Track Update 1 · newest")
                && one.All(file => Has(TrackUpdate.InPackFolder(file.Item1), file.Item2))
                && Has("Tracks/4.szs", Data(14, 700_004))
                && rest is { Starts: 0, Errors.Count: 0, Warnings.Count: 0 }
        );
        check(
            "in a window of its own",
            rest.Titles is [var title] && title == $"Track Update 1 for {pack.Title}" && rest.Guards == 0,
            string.Join(" | ", rest.Titles)
        );

        // a fresh page (the launcher was started again): it says so by itself
        (string, byte[]?)[] Next(int number) =>
            [
                ("/Binaries/Config.pul", Data(22 + number, 102_000)),
                ("/Race/Course/572.szs", Data(25, 9_000_000)),
                ("/Race/Course/3.szs", Data(6, 6_000_000)),
                ("/Race/Course/5.szs", null),
                ("/Race/Course/573.szs", Data(26, 8_000_000)),
                (
                    "/Binaries/Tracks.txt",
                    Encoding.ASCII.GetBytes($"{number} 5E6F7A8B\n#159 2026-12-27\nTrack Update {number}\n- Updated\n")
                ),
            ];
        server.Publish(2, Next(2));
        await home.RefreshAsync();
        Check(
            "the next update: Play at first, then Update",
            await Until(() => home.Status == WheelWizardStatus.NewTracks) && home.VersionText.EndsWith(" · Track Update 2 is out")
        );

        // Cancel: no error, Play again, and the tracks are as before
        rest.StopAt = 40;
        await home.ExecuteMainAsync();
        rest.StopAt = 1000;
        await Until(() => home.VersionText.EndsWith(" is out"));
        Check(
            "cancelled: nobody is told off, the button is Play, the tracks are as before",
            home.Status == WheelWizardStatus.Ready
                && home.VersionText.EndsWith(" · Track Update 2 is out")
                && one.All(file => Has(TrackUpdate.InPackFolder(file.Item1), file.Item2))
                && !File.Exists(At("Tracks/573.szs"))
                && rest is { Starts: 0, Errors.Count: 0, Warnings.Count: 0 }
        );

        // Play tries it once more: with a server that sends damaged files the game starts on the old tracks, with a note
        server.Mode = Mode.DamagedFile;
        await home.ExecuteMainAsync();
        await Until(() => home.VersionText.EndsWith(" is out"));
        Check(
            "Play while the download fails: a note, and the game starts on the tracks that are there",
            rest is { Starts: 1, Errors.Count: 0, Warnings.Count: 1 }
                && one.All(file => Has(TrackUpdate.InPackFolder(file.Item1), file.Item2))
        );

        // the same with Update: one error, then Play
        server.Publish(3, Next(3));
        rest.Ahead += TimeSpan.FromMinutes(11);
        await home.CheckForNewsAsync();
        await Until(() => home.Status == WheelWizardStatus.NewTracks);
        await home.ExecuteMainAsync();
        await Until(() => home.VersionText.EndsWith(" is out"));
        Check(
            "Update while the download fails: one error, then Play",
            home.Status == WheelWizardStatus.Ready && rest is { Starts: 1, Errors.Count: 1 }
        );
        rest.Errors.Clear();

        // a game is open: said in words, nothing changed; when it is closed, Play brings them and starts the game
        server.Mode = Mode.Fine;
        server.Publish(4, Next(4));
        rest.Ahead += TimeSpan.FromMinutes(11);
        await home.CheckForNewsAsync();
        await Until(() => home.Status == WheelWizardStatus.NewTracks);
        rest.IsGameRunning = true;
        await home.ExecuteMainAsync();
        rest.IsGameRunning = false;
        await Until(() => home.VersionText.EndsWith(" is out"));
        Check(
            "Update while a game is open: it says so",
            home.Status == WheelWizardStatus.Ready
                && rest.Errors is [var error]
                && error.Contains("still open. When it is closed, Play brings")
                && !File.Exists(At("Tracks/573.szs"))
        );
        rest.Errors.Clear();
        await home.ExecuteMainAsync();
        await Until(() => home.VersionText.EndsWith(" · newest"));
        Check(
            "Play after that: the tracks first, then the game",
            home.VersionText.EndsWith(", Track Update 4 · newest")
                && rest is { Starts: 2, Errors.Count: 0, Warnings.Count: 1 }
                && Next(4).All(file => Has(TrackUpdate.InPackFolder(file.Item1), file.Item2))
        );

        // no internet, or a drive that isn't back yet, when the page looks: it stays as it is and looks again a minute later
        server.Publish(5, Next(5));
        foreach (
            var (what, broken) in new (string, Action<bool>)[]
            {
                ("no internet during a look", off => rest.IsOffline = off),
                ("the game's drive isn't there during a look", off => rest.IsUnplugged = off),
            }
        )
        {
            var (before, changes) = (Now(), 0);
            home.PropertyChanged += Count;
            broken(true);
            rest.Ahead += TimeSpan.FromMinutes(11);
            await home.CheckForNewsAsync();
            await Task.Delay(200);
            home.PropertyChanged -= Count;
            Check(what + ": the page stays as it is", Now() == before && changes == 0 && home.CanExecuteMain);
            broken(false);
            void Count(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => changes++;
        }
        await home.CheckForNewsAsync();
        await Task.Delay(200);
        Check("a moment later: not yet", home.Status == WheelWizardStatus.Ready);
        rest.Ahead += TimeSpan.FromMinutes(2);
        await home.CheckForNewsAsync();
        Check(
            "two minutes later (the second look without an answer in a row): Update",
            await Until(() => home.Status == WheelWizardStatus.NewTracks) && home.VersionText.EndsWith(" · Track Update 5 is out")
        );

        // the drive with the pack is away for a moment: the page doesn't offer to install the pack
        Directory.Move(root, root + " away");
        await home.CheckForNewsAsync();
        await Task.Delay(300);
        Check(
            "the pack's own drive is away while the button is Update: it stays",
            home.Status == WheelWizardStatus.NewTracks && home.VersionText.EndsWith(" · Track Update 5 is out")
        );
        Directory.Move(root + " away", root);

        // somebody else brings them: "Launch on startup" does, before the game starts
        await tracks.InstallAsync(pack, (await tracks.FindAsync(pack))!, new());
        await home.CheckForNewsAsync();
        await Until(() => home.Status == WheelWizardStatus.Ready);
        Check(
            "they came in without this page: Play",
            home.Status == WheelWizardStatus.Ready && home.VersionText.EndsWith(", Track Update 5 · newest")
        );

        // Play brings tracks after all, then the game starts
        server.Publish(6, Next(6));
        await home.RefreshAsync();
        await Until(() => home.Status == WheelWizardStatus.NewTracks);
        rest.StopAt = 40;
        await home.ExecuteMainAsync();
        rest.StopAt = 1000;
        await Until(() => home.VersionText.EndsWith(" is out"));
        await home.ExecuteMainAsync();
        await Until(() => home.VersionText.EndsWith(" · newest"));
        Check(
            "cancelled, then Play: the tracks first, then the game",
            home.Status == WheelWizardStatus.Ready
                && rest is { Starts: 3, Errors.Count: 0, Warnings.Count: 1 }
                && home.VersionText.EndsWith(", Track Update 6 · newest")
                && Next(6).All(file => Has(TrackUpdate.InPackFolder(file.Item1), file.Item2))
        );

        // no server
        server.Stop();
        await home.RefreshAsync();
        await Task.Delay(500);
        Check(
            "no room server: Play, as ever",
            home.Status == WheelWizardStatus.Ready && home.VersionText.EndsWith(" · newest") && home.CanExecuteMain
        );
    }
}

/// <summary>The windows (none), the notes and errors (written down), and a clock that can be put forward.</summary>
internal sealed class Rest : TimeProvider, IDistributionOperationPresentation, IHomePresentation
{
    public List<string> Titles { get; } = [];
    public List<string> Warnings { get; } = [];
    public List<string> Errors { get; } = [];
    public TimeSpan Ahead { get; set; }
    public int Starts { get; set; }
    public int StopAt { get; set; } = 1000;
    public int Guards { get; private set; }
    public bool IsGameRunning { get; set; }
    public bool IsOffline { get; set; }
    public bool IsUnplugged { get; set; }

    public override long GetTimestamp() => base.GetTimestamp() + (long)(Ahead.TotalSeconds * TimestampFrequency);

    public object? Setting(string method, object?[] args) =>
        method switch
        {
            "CheckExtensionConfiguration" => ExtensionConfigurationInfo.ExtensionFoundOrNotNeeded,
            "PathsSetupCorrectly" => !IsUnplugged,
            "ValidateCorePathSettings" => Ok(new SettingsValidationReport([])),
            _ => throw new NotSupportedException(method),
        };

    public Task<OperationResult> RunAsync(IDistribution distribution, DistributionAction action) => throw new NotSupportedException();

    public Task<bool?> AskAsync(string question, string text, string yes, string no) => throw new NotSupportedException(question); // only for the native version

    public async Task<OperationResult> RunAsync(string title, Func<DistributionOperation, Task<OperationResult>> action)
    {
        Titles.Add(title);
        using var stop = new CancellationTokenSource();
        return await action(
            new(
                new Tell(progress =>
                {
                    if (progress.Percent >= StopAt)
                        stop.Cancel();
                }),
                stop.Token
            )
        );
    }

    public void Warn(string text) => Warnings.Add(text);

    public void ShowError(OperationError error) => Errors.Add(error.Message);

    public void OpenSettings() => throw new NotSupportedException();

    public void SetCloseGuarded(bool guarded) => Guards += guarded ? 1 : -1;
}

/// <summary>Stands in for a service of the launcher: every call is answered by <see cref="Say"/>.</summary>
public class Made : DispatchProxy
{
    public Func<string, object?[], object?> Say = (method, _) => throw new NotSupportedException(method);

    protected override object? Invoke(MethodInfo? method, object?[]? args) => Say(method!.Name, args ?? []);
}
