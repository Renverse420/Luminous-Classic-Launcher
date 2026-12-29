// The launcher's track updates for real: its own service, files on this computer's disk, a connection, signatures. Everything is made up here: a throwaway key, a small "pack" in a
// temporary folder, and a server on 127.0.0.1. Nothing of the packs, no window, nothing outside that folder. Ends with "ALL FINE" or with what went wrong (exit code 1).
using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WheelWizard.CustomDistributions;
using WheelWizard.Shared;
using WheelWizard.TrackUpdates;

var bad = 0;
void Check(string what, bool isRight, string details = "")
{
    Console.WriteLine($"{(isRight ? "ok   " : "WRONG")} {what}{(details.Length > 0 ? $" ({details})" : "")}");
    if (!isRight)
        bad++;
}

Console.WriteLine($"{RuntimeInformation.OSDescription}, {RuntimeInformation.ProcessArchitecture}, .NET {Environment.Version}");
var work = Directory.CreateTempSubdirectory("lcl tracks ").FullName; // with a space, as "Application Support" has one
try
{
    using var server = new PretendServer();
    Environment.SetEnvironmentVariable(TrackUpdateService.UrlEnvironmentVariable, server.Url);
    foreach (var pack in Packs.All)
    {
        Console.WriteLine($"-- {pack.Title}");
        server.Start(pack);
        var root = Path.Combine(work, pack.Id.ToString());
        var folder = Path.Combine(root, pack.PackFolder);
        var paths = DispatchProxy.Create<ICustomDistributionPaths, Paths>();
        (((Paths)(object)paths).Root, ((Paths)(object)paths).Folder, ((Paths)(object)paths).Work) = (root, folder, work);
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.AddProvider(new Said()));
        services.AddTrackUpdates();
        services.AddSingleton(paths);
        services.AddSingleton(DispatchProxy.Create<WheelWizard.ApplicationData.Placement.ILauncherPlacement, NoGame>());
        services.AddSingleton<System.IO.Abstractions.IFileSystem>(new Testably.Abstractions.RealFileSystem());
        using var provider = services.BuildServiceProvider();
        var tracks = provider.GetRequiredService<ITrackUpdateService>();

        string At(string relative) => Path.Combine([folder, .. relative.Split('/')]);
        void Put(string relative, byte[] data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(At(relative))!);
            File.WriteAllBytes(At(relative), data);
        }
        Dictionary<string, string> Hashes() =>
            Directory
                .EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                .ToDictionary(
                    path => Path.GetRelativePath(folder, path).Replace('\\', '/'),
                    path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))
                );
        bool Same(Dictionary<string, string> a, Dictionary<string, string> b) =>
            a.Count == b.Count && a.All(file => b.GetValueOrDefault(file.Key) == file.Value);
        static byte[] Data(int seed, int size)
        {
            var data = new byte[size];
            new Random(seed).NextBytes(data);
            return data;
        }
        async Task<OperationResult> Install(
            TrackUpdate update,
            List<DistributionProgress>? told = null,
            CancellationTokenSource? stop = null,
            int stopAt = 50
        ) =>
            await tracks.InstallAsync(
                pack,
                update,
                new(
                    new Tell(p =>
                    {
                        lock (server)
                            told?.Add(p);
                        if (stop is not null && p.Percent >= stopAt)
                            stop.Cancel();
                    }),
                    stop?.Token ?? default
                )
            );

        // the pack as its beta's zip has it
        Put("Binaries/Version.txt", Encoding.ASCII.GetBytes("159\r\nBeta 159\r\n"));
        Put("Binaries/CodeR.pul", server.Code());
        Put("Binaries/Config.pul", Data(1, 100_000));
        for (var i = 0; i < 12; i++)
            Put($"Tracks/{i}.szs", Data(10 + i, 700_000 + i));
        Put("Ghosts/Experts/3_150.rkg", Data(50, 7000));
        Put("CTBRSTM/Some Arena_n.brstm", Data(51, 900_000));
        Put("My Stuff/mine.txt", "somebody's own"u8.ToArray());
        var before = Hashes();

        server.Mode = Mode.Old;
        Check("a server from before track updates: nothing", await tracks.FindAsync(pack) is null);
        server.Mode = Mode.Fine;

        // update 1: a new track, a replaced one whose ghost goes, an arena with a space in its name and its song, two files with the same contents
        var one = new (string, byte[]?)[]
        {
            ("/Binaries/Config.pul", Data(2, 101_000)),
            ("/Binaries/Arenas.pul", Data(3, 1936)),
            ("/Binaries/CupIcons.pul", Data(4, 4288)),
            (
                "/Binaries/Tracks.txt",
                Encoding.ASCII.GetBytes("1 1A2B3C4D\n#159 2026-12-26\nTrack Update 1\n- New: A Track by Somebody\n- Removed: Another\n")
            ),
            ("/Race/Course/572.szs", Data(5, 9_500_000)),
            ("/Race/Course/3.szs", Data(6, 6_000_000)),
            ("/Experts/3_150.rkg", null),
            ("/Race/Course/7.szs", null),
            ("/Race/Course/arena 2.szs", Data(7, 3_000_000)),
            ("/sound/strm/arena 2_n.brstm", Data(8, 4_000_000)),
            ("/sound/strm/arena 3_n.brstm", Data(8, 4_000_000)),
            ("/Experts/572_150.rkg", Data(9, 6500)),
            ("/Race/Course/573.szs", []),
        };
        server.Publish(1, one);
        var update = await tracks.FindAsync(pack);
        Check("finds update 1", update is { Number: 1, Files.Count: 13 }, update?.Name ?? "nothing");
        var told = new List<DistributionProgress>();
        server.Asked.Clear();
        var clock = Stopwatch.StartNew();
        var result = await Install(update!, told);
        Check(
            "installs it",
            result.IsSuccess,
            result.IsSuccess
                ? $"{clock.ElapsedMilliseconds} ms, {told.Count} times progress, up to {told.Max(p => p.Percent)} %"
                : result.Error.Message
        );
        var expected = new Dictionary<string, string>(before);
        void Expect((string Path, byte[]? Data)[] files)
        {
            foreach (var (path, data) in files)
                if (data is { Length: > 0 })
                    expected[TrackUpdate.InPackFolder(path)] = Convert.ToHexString(SHA256.HashData(data));
                else
                    expected.Remove(TrackUpdate.InPackFolder(path));
        }
        Expect(one);
        Check("every file is what it should be, nothing else changed", Same(Hashes(), expected), $"{Hashes().Count} files");
        Check(
            "the same contents were downloaded once",
            server.Asked.Count(path => path.Contains("/file/")) == 9,
            $"{server.Asked.Count(path => path.Contains("/file/"))} downloads"
        );
        Check("its downloads are gone", !Directory.Exists(Path.Combine(work, "Downloads", "Tracks")));
        Check(
            "the pack says so",
            tracks.GetInstalledNumber(pack) == 1 && tracks.GetInstalledText(pack).Entries is [{ Name: "Track Update 1", Changes.Count: 2 }]
        );
        Check(
            "what an SD card has to lose",
            tracks.GetGoneFiles(pack).Order().SequenceEqual(["Ghosts/Experts/3_150.rkg", "Tracks/573.szs", "Tracks/7.szs"]),
            string.Join(", ", tracks.GetGoneFiles(pack))
        );
        Check("finds nothing more", await tracks.FindAsync(pack) is null);

        // a damaged and a missing file come back
        File.Delete(At("Tracks/572.szs"));
        File.WriteAllText(At("Tracks/arena 2.szs"), "damaged");
        server.Asked.Clear();
        result = await Install((await tracks.FindAsync(pack, evenIfInstalled: true))!);
        Check(
            "repairs two files and downloads only them",
            result.IsSuccess && Same(Hashes(), expected) && server.Asked.Count(path => path.Contains("/file/")) == 2
        );

        // update 2: things that go wrong first
        (string, byte[]?)[] two =
        [
            .. one.Where(file =>
                file.Item1 is not ("/Race/Course/3.szs" or "/Binaries/Tracks.txt" or "/Binaries/Config.pul" or "/Race/Course/572.szs")
            ),
            ("/Binaries/Config.pul", Data(23, 102_000)),
            (
                "/Binaries/Tracks.txt",
                Encoding.ASCII.GetBytes(
                    "2 5E6F7A8B\n#159 2026-12-27\nTrack Update 2\n- Updated\n#159 2026-12-26\nTrack Update 1\n- New: A Track by Somebody\n- Removed: Another\n"
                )
            ),
            ("/Race/Course/572.szs", Data(20, 9_000_000)),
            ("/Race/Course/3.szs", Data(13, 700_003)),
            ("/Race/Course/4.szs", Data(21, 5_000_000)),
            ("/sound/strm/4_n.brstm", Data(22, 1_000_000)),
            ("/Race/Course/5.szs", null),
        ];
        server.Publish(2, two);
        update = (await tracks.FindAsync(pack))!;
        server.Mode = Mode.DamagedFile;
        result = await Install(update);
        Check(
            "a file that comes damaged: refused, the pack is as before",
            result.IsFailure && Same(Hashes(), expected),
            result.IsFailure ? result.Error.Message : "installed?!"
        );
        server.Mode = Mode.CutOff;
        result = await Install(update);
        Check(
            "a connection that breaks off: the same",
            result.IsFailure && Same(Hashes(), expected),
            result.IsFailure ? result.Error.Message : "installed?!"
        );
        server.Mode = Mode.Fine;
        using (var stop = new CancellationTokenSource())
        {
            result = await Install(update, stop: stop);
            Check(
                "Cancel in the middle: the same",
                result.IsFailure && Same(Hashes(), expected),
                result.IsFailure ? result.Error.Message : "installed?!"
            );
        }
        Check("nothing is left of those tries", !Directory.Exists(Path.Combine(work, "Downloads", "Tracks")));
        // one of the last files can't change places: the track list and the tracks before it have already, and go back
        if (OperatingSystem.IsWindows())
            using (File.Open(At("Tracks/5.szs"), FileMode.Open, FileAccess.Read, FileShare.Read))
                result = await Install(update);
        else
        {
            var mode = File.GetUnixFileMode(At("CTBRSTM"));
            File.SetUnixFileMode(At("CTBRSTM"), UnixFileMode.UserRead | UnixFileMode.UserExecute);
            result = await Install(update);
            File.SetUnixFileMode(At("CTBRSTM"), mode);
        }
        Check(
            "a file in use, or a folder that can't be written to: every file is as before",
            result.IsFailure && Same(Hashes(), expected) && tracks.GetInstalledNumber(pack) == 1,
            result.IsFailure ? result.Error.Message.Replace(work, "<temp folder>") : "installed?!"
        );
        Check("nothing is left next to the pack", !Directory.Exists(Path.Combine(root, "track-update")));
        Check("and it still finds it", await tracks.FindAsync(pack) is { Number: 2 });

        // the computer went off in the middle of the last installation, as that would leave it: the list and a track are new, one is gone, a new one is there
        var half = Path.Combine(root, "track-update");
        Directory.CreateDirectory(Path.Combine(half, "old"));
        Directory.CreateDirectory(Path.Combine(half, "new"));
        (string Path, bool WasThere, bool IsGone)[] plan =
        [
            ("Binaries/Config.pul", true, false),
            ("Tracks/5.szs", true, true),
            ("Tracks/99.szs", false, false),
            ("CTBRSTM/99_n.brstm", false, false),
            ("Binaries/Tracks.txt", true, false),
        ];
        string InHalf(string relative)
        {
            var path = Path.Combine([half, .. relative.Split('/')]);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            return path;
        }
        File.Move(At("Binaries/Config.pul"), InHalf("old/Binaries/Config.pul"));
        Put("Binaries/Config.pul", Data(30, 100));
        File.Move(At("Tracks/5.szs"), InHalf("old/Tracks/5.szs"));
        Put("Tracks/99.szs", Data(31, 100));
        File.WriteAllBytes(InHalf("new/CTBRSTM/99_n.brstm"), Data(32, 100));
        File.WriteAllText(
            Path.Combine(half, "plan.json"),
            System.Text.Json.JsonSerializer.Serialize(
                plan.Select(file => new
                {
                    file.Path,
                    file.WasThere,
                    file.IsGone,
                })
            )
        );
        Check(
            "an installation that the power ended: the next look for tracks takes it back",
            await tracks.FindAsync(pack) is { Number: 2 } && Same(Hashes(), expected) && !Directory.Exists(half)
        );
        result = await Install(update);
        Expect(two);
        Check("then update 2 goes in", result.IsSuccess && Same(Hashes(), expected) && tracks.GetInstalledNumber(pack) == 2);

        server.Publish(3, two, stranger: true);
        Check("an update signed by a stranger: not taken", await tracks.FindAsync(pack) is null);
        server.Mode = Mode.Silent;
        clock.Restart();
        Check(
            "a server that never answers: given up after 5 seconds",
            await tracks.FindAsync(pack) is null && clock.Elapsed.TotalSeconds is > 4 and < 8,
            $"{clock.Elapsed.TotalSeconds:0.0} s"
        );
        server.Stop();
        clock.Restart();
        Check(
            "no server: at once",
            await tracks.FindAsync(pack) is null && clock.Elapsed.TotalSeconds < 4,
            $"{clock.Elapsed.TotalSeconds:0.0} s"
        );
        server.Mode = Mode.Fine;
        await HomePage.Try(server, pack, work, Check);
    }
}
catch (Exception exception)
{
    Check("it ran to its end", false, exception.ToString());
}
finally
{
    Directory.Delete(work, recursive: true);
}
Console.WriteLine(bad == 0 ? "ALL FINE" : $"{bad} WRONG");
return bad == 0 ? 0 : 1;

internal enum Mode
{
    Fine,
    Old,
    DamagedFile,
    CutOff,
    Silent,
}

/// <summary>The room server's part for track updates, as far as the launcher asks for it.</summary>
internal sealed class PretendServer : IDisposable
{
    private readonly RSA _owner = RSA.Create(2048),
        _loginServer = RSA.Create(2048),
        _stranger = RSA.Create(2048);
    private readonly Dictionary<string, byte[]> _files = [];
    private readonly int _port;
    private HttpListener? _listener;
    private PackDefinition _pack = null!;

    public Mode Mode { get; set; }
    public List<string> Asked { get; } = [];
    public string Url => $"http://127.0.0.1:{_port}/tracks/";

    public PretendServer()
    {
        using var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        _port = ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    public void Start(PackDefinition pack)
    {
        _pack = pack;
        _files.Clear();
        _listener = new();
        _listener.Prefixes.Add($"http://127.0.0.1:{_port}/");
        _listener.Start();
        var listener = _listener;
        _ = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                HttpListenerContext context;
                try
                {
                    context = await listener.GetContextAsync();
                }
                catch (Exception)
                {
                    return;
                }
                _ = Task.Run(() => Answer(context));
            }
        });
    }

    public void Stop() => _listener?.Abort();

    public void Dispose() => Stop();

    private void Answer(HttpListenerContext context)
    {
        var (path, response) = (context.Request.Url!.AbsolutePath, context.Response);
        lock (Asked)
            Asked.Add(path);
        try
        {
            if (Mode == Mode.Silent)
                return;
            if (Mode == Mode.Old || !_files.TryGetValue(path, out var data))
            {
                response.StatusCode = 404;
                response.Close("""{"error": "not found"}"""u8.ToArray(), false);
                return;
            }
            response.ContentLength64 = data.Length;
            var isFile = path.Contains("/file/");
            if (isFile && Mode == Mode.DamagedFile && data.Length > 1_000_000)
            {
                data = [.. data];
                data[data.Length / 2] ^= 1;
            }
            for (var at = 0; at < data.Length; at += 1 << 16)
            {
                if (isFile && Mode == Mode.CutOff && at > 200_000)
                {
                    response.Abort();
                    return;
                }
                response.OutputStream.Write(data, at, Math.Min(1 << 16, data.Length - at));
            }
            response.Close();
        }
        catch (Exception e) when (e is HttpListenerException or IOException or ObjectDisposedException or InvalidOperationException) { } // whoever asked is gone
    }

    /// <summary>A CodeR.pul: the owner's key somewhere in it, and another one.</summary>
    public byte[] Code()
    {
        var code = new byte[2_800_000];
        new Random(7).NextBytes(code);
        for (var region = 0; region < 4; region++)
        {
            KeyWords(_loginServer).CopyTo(code, 0x10400 + region * 0xA0000);
            KeyWords(_owner).CopyTo(code, 0x51238 + region * 0xA0000);
        }
        return code;
    }

    private static byte[] KeyWords(RSA key)
    {
        var n = new BigInteger(key.ExportParameters(false).Modulus!, isUnsigned: true, isBigEndian: true);
        var (two32, inverse) = (BigInteger.One << 32, BigInteger.One);
        for (var i = 0; i < 6; i++)
            inverse = inverse * (2 + two32 - inverse * n % two32) % two32;
        var words = new byte[4 + 256 + 256];
        BinaryPrimitives.WriteUInt32BigEndian(words, (uint)(two32 - inverse));
        void Write(int at, BigInteger value)
        {
            for (var i = 0; i < 64; i++, value >>= 32)
                BinaryPrimitives.WriteUInt32BigEndian(words.AsSpan(at + 4 * i), (uint)(value & uint.MaxValue));
        }
        Write(4, n);
        Write(260, BigInteger.ModPow(2, 4096, n));
        return words;
    }

    /// <summary>As the Track Tool makes it. No data: the file is gone.</summary>
    public void Publish(int number, (string Path, byte[]? Data)[] files, bool stranger = false)
    {
        using var manager = RSA.Create(2048);
        static byte[] Signed(byte[] body, RSA key) => [.. body, .. key.SignData(body, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)];
        var channel = _pack.Id == PackId.Luminous ? 0x129Au : 0x129C;
        var certificate = new byte[0x250];
        "LUTC"u8.CopyTo(certificate);
        BinaryPrimitives.WriteUInt16BigEndian(certificate.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt32BigEndian(certificate.AsSpan(8), channel);
        KeyWords(manager).CopyTo(certificate, 0x40);
        certificate = Signed(certificate, stranger ? _stranger : _owner);

        var list = new byte[0x20 + certificate.Length + 0x60 * files.Length];
        "LUTL"u8.CopyTo(list);
        BinaryPrimitives.WriteUInt16BigEndian(list.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt16BigEndian(list.AsSpan(6), (ushort)files.Length);
        BinaryPrimitives.WriteUInt32BigEndian(list.AsSpan(8), (uint)number);
        BinaryPrimitives.WriteUInt32BigEndian(list.AsSpan(12), channel);
        BinaryPrimitives.WriteUInt32BigEndian(list.AsSpan(0x10), (uint)certificate.Length);
        certificate.CopyTo(list, 0x20);
        for (var i = 0; i < files.Length; i++)
        {
            var (path, data) = files[i];
            var entry = list.AsSpan(0x20 + certificate.Length + 0x60 * i, 0x60);
            SHA256.HashData(data ?? []).CopyTo(entry);
            BinaryPrimitives.WriteUInt32BigEndian(entry[0x20..], (uint)(data?.Length ?? 0));
            BinaryPrimitives.WriteUInt32BigEndian(entry[0x24..], (uint)number);
            entry[0x28] = (byte)(data is null ? 2 : 1);
            Encoding.ASCII.GetBytes(path).CopyTo(entry[0x2C..]);
            if (data is not null)
                _files[$"/tracks/{_pack.Key}/file/{Convert.ToHexStringLower(SHA256.HashData(data))}"] = data;
        }
        var root = new byte[0x80];
        "LUTR"u8.CopyTo(root);
        BinaryPrimitives.WriteUInt16BigEndian(root.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt32BigEndian(root.AsSpan(8), channel);
        BinaryPrimitives.WriteUInt32BigEndian(root.AsSpan(0xC), (uint)number);
        BinaryPrimitives.WriteUInt32BigEndian(root.AsSpan(0x18), 159);
        BinaryPrimitives.WriteUInt32BigEndian(root.AsSpan(0x1C), (uint)list.Length);
        SHA256.HashData(list).CopyTo(root, 0x20);
        _files[$"/tracks/{_pack.Key}/revision/{number}"] = [.. Signed(root, manager), .. list];
        _files[$"/tracks/{_pack.Key}"] = Encoding.UTF8.GetBytes(
            $$"""{"pack":"{{_pack.Title}}","revision":{{number}},"name":"Track Update {{number}}","newestBeta":159}"""
        );
    }
}

internal sealed class Tell(Action<DistributionProgress> say) : IProgress<DistributionProgress>
{
    public void Report(DistributionProgress value) => say(value);
}

/// <summary>What the launcher would have in its log: only warnings, for a look when something is wrong.</summary>
internal sealed class Said : ILoggerProvider, ILogger
{
    public ILogger CreateLogger(string category) => this;

    public void Dispose() { }

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel level) => level >= LogLevel.Warning;

    public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> format)
    {
        if (IsEnabled(level))
            Console.WriteLine($"      log: {format(state, exception)}");
    }
}

/// <summary>No game is running.</summary>
public class NoGame : DispatchProxy
{
    protected override object? Invoke(MethodInfo? method, object?[]? args) =>
        method!.Name == "get_IsGameRunning" ? false : throw new NotSupportedException(method.Name);
}

/// <summary>The launcher's folders, all below the temporary one.</summary>
public class Paths : DispatchProxy
{
    public string Root = "",
        Folder = "",
        Work = "",
        Xml = "";
    public PackDefinition? Active;

    protected override object? Invoke(MethodInfo? method, object?[]? args) =>
        method!.Name switch
        {
            "GetRootFolderPath" => Root,
            "GetPackFolderPath" => Folder,
            "GetDownloadFolderPath" => Path.Combine(Work, "Downloads"),
            "GetXmlFilePath" => Xml,
            "get_ActivePack" => Active,
            "ReadVersion" => new PackVersion(159, "Beta 159"),
            var other => throw new NotSupportedException(other),
        };
}
