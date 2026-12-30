using System.Buffers.Binary;
using System.IO.Abstractions;
using System.Net;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Testably.Abstractions.Testing;
using Testably.Abstractions.Testing.FileSystem;
using WheelWizard.ApplicationData.Placement;
using WheelWizard.CustomDistributions;
using WheelWizard.Shared;
using WheelWizard.Shared.Downloads;
using WheelWizard.Test.Shared.Downloads;
using WheelWizard.TrackUpdates;

namespace WheelWizard.Test.Features.TrackUpdates;

/// <summary>For the tests of everything else: a pack without track updates, and no new ones.</summary>
internal static class NoTrackUpdates
{
    public static ITrackUpdateService Make()
    {
        var tracks = Substitute.For<ITrackUpdateService>();
        tracks.TakeBackHalfInstalled(Arg.Any<PackDefinition>()).Returns(true);
        tracks.FindAsync(default!).ReturnsForAnyArgs((TrackUpdate?)null);
        tracks.GetInstalledText(default!).ReturnsForAnyArgs(TracksText.None);
        tracks.GetTextAsync(default!).ReturnsForAnyArgs(TracksText.None);
        tracks.GetGoneFiles(default!).ReturnsForAnyArgs([]);
        return tracks;
    }
}

public class TrackUpdateTests
{
    [Fact]
    public async Task TheFolderGetsWhatIsNewAndLosesWhatIsGone()
    {
        using var setup = new Setup();
        setup.Put("Tracks/1.szs", "old one");
        setup.Put("Tracks/2.szs", "stays");
        setup.Put("Ghosts/Experts/1_150.rkg", "driven on the old one");
        setup.Publish(
            1,
            ("/Binaries/Tracks.txt", "1 00001234\n#159 2026-12-28\nTrack Update 1\n- New: One\n"),
            ("/Race/Course/1.szs", "new one"),
            ("/Race/Course/2.szs", "stays"),
            ("/Race/Course/arena 21.szs", "an arena"),
            ("/sound/strm/arena 21_n.brstm", "its song"),
            ("/Experts/1_150.rkg", null)
        );

        var update = await setup.Service.FindAsync(Packs.Luminous);
        Assert.Equal("Track Update 1", update!.Name);
        var progress = new List<DistributionProgress>();
        Assert.True((await setup.Service.InstallAsync(Packs.Luminous, update, new(new Sync(progress)))).IsSuccess);

        Assert.Equal("new one", setup.Get("Tracks/1.szs"));
        Assert.Equal("an arena", setup.Get("Tracks/arena 21.szs"));
        Assert.Equal("its song", setup.Get("CTBRSTM/arena 21_n.brstm"));
        Assert.Null(setup.Get("Ghosts/Experts/1_150.rkg"));
        Assert.Equal(1, setup.Service.GetInstalledNumber(Packs.Luminous));
        Assert.Equal(["Ghosts/Experts/1_150.rkg"], setup.Service.GetGoneFiles(Packs.Luminous));
        Assert.Equal(4, setup.Asked.Count(path => path.Contains("/file/"))); // not the one that is there already
        Assert.Contains(progress, report => report.Percent == 100);
        Assert.Null(await setup.Service.FindAsync(Packs.Luminous));

        // the same once more, as after a beta's zip: a file it brought back goes away again
        setup.Put("Ghosts/Experts/1_150.rkg", "driven on the old one");
        setup.Asked.Clear();
        update = await setup.Service.FindAsync(Packs.Luminous, evenIfInstalled: true);
        Assert.True((await setup.Service.InstallAsync(Packs.Luminous, update!, new())).IsSuccess);
        Assert.Null(setup.Get("Ghosts/Experts/1_150.rkg"));
        Assert.DoesNotContain(setup.Asked, path => path.Contains("/file/"));
    }

    [Fact]
    public async Task OnlyWhatTheOwnersPeopleSignedIsTaken()
    {
        using var setup = new Setup();
        setup.Publish(1, [("/Race/Course/1.szs", "x")], owner: RSA.Create(2048));
        Assert.Null(await setup.Service.FindAsync(Packs.Luminous));

        using var other = new Setup();
        other.Publish(1, ("/Race/Course/1.szs", "x"));
        other.Damage(1, 0x50);
        Assert.Null(await other.Service.FindAsync(Packs.Luminous));

        using var odd = new Setup();
        odd.Publish(1, ("/Race/Course/../../../evil.szs", "x"));
        Assert.Null(await odd.Service.FindAsync(Packs.Luminous));
        using var code = new Setup();
        code.Publish(1, ("/Binaries/CodeR.pul", "x"));
        Assert.Null(await code.Service.FindAsync(Packs.Luminous));
    }

    [Fact]
    public async Task ADamagedFileChangesNothing()
    {
        using var setup = new Setup();
        setup.Put("Tracks/1.szs", "old one");
        setup.Publish(1, ("/Binaries/Tracks.txt", "1 0\n"), ("/Race/Course/1.szs", "new one"));
        setup.Files["/tracks/luminous/file/" + Setup.Sha("new one")] = "bad one"u8.ToArray();
        var update = await setup.Service.FindAsync(Packs.Luminous);
        var result = await setup.Service.InstallAsync(Packs.Luminous, update!, new());
        Assert.True(result.IsFailure);
        Assert.Contains("Tracks/1.szs", result.Error.Message);
        Assert.Equal("old one", setup.Get("Tracks/1.szs"));
        Assert.Equal(0, setup.Service.GetInstalledNumber(Packs.Luminous));
    }

    /// <summary>The server goes silent in the middle of a track. Nobody waits for it: the pack stays as it was, and the next Play tries again.</summary>
    [Fact]
    public async Task ASilentServerChangesNothing()
    {
        using var setup = Setup.WithOneToTwo();
        var before = setup.All();
        var update = (await setup.Service.FindAsync(Packs.Luminous))!;
        setup.IsSilent = true;
        var result = await setup.Service.InstallAsync(Packs.Luminous, update, new()).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Contains("could not be installed: Nothing has come for", result.Error!.Message);
        Assert.Equal(before, setup.All());

        setup.IsSilent = false;
        Assert.True((await setup.Service.InstallAsync(Packs.Luminous, update, new())).IsSuccess);
    }

    /// <summary>An installation is stopped at every one of its steps, once by a file that is in use and once by the power going off.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhereverItStopsThePackHasAllOfTheUpdateOrNothing(bool isPowerCut)
    {
        var (stops, whole) = (0, 0);
        for (var isDone = false; !isDone; stops++)
        {
            using var setup = Setup.WithOneToTwo();
            var before = setup.All();
            var update = (await setup.Service.FindAsync(Packs.Luminous))!;
            setup.StopAt(stops, isPowerCut);
            try
            {
                var result = await setup.Service.InstallAsync(Packs.Luminous, update, new());
                isDone = !setup.HasStopped;
                if (!isPowerCut && setup.HasStopped && result.IsFailure)
                    Assert.Equal(before, setup.All()); // it has gone back by itself
            }
            catch (PowerCutException)
            {
                // nothing more happens in this run of the launcher
            }

            setup.GoOn();
            Assert.True(setup.Service.TakeBackHalfInstalled(Packs.Luminous));
            var isNew = setup.Service.GetInstalledNumber(Packs.Luminous) == 2;
            Assert.Equal(isNew ? Setup.Two : before, setup.All());
            whole += isNew ? 1 : 0;
            Assert.False(setup.HasWorkFolder);

            // and the next Play brings it in, or it is there already
            if (!isNew)
                Assert.True((await setup.Service.InstallAsync(Packs.Luminous, update, new())).IsSuccess);
            Assert.Equal(Setup.Two, setup.All());
        }

        Assert.InRange(stops, 20, 200);
        Assert.InRange(whole, 1, stops - 15);
    }

    /// <summary>Going back can be stopped as well, at any step: it begins once more the next time.</summary>
    [Fact]
    public async Task GoingBackCanBeStoppedToo()
    {
        var (stops, isDone) = (0, false);
        for (; !isDone; stops++)
        {
            using var setup = Setup.WithOneToTwo();
            var before = setup.All();
            await setup.StopBeforeTheLastFileAsync();
            Assert.NotEqual(before, setup.All());

            setup.StopAt(stops, isPowerCut: true);
            try
            {
                setup.Service.TakeBackHalfInstalled(Packs.Luminous);
                isDone = !setup.HasStopped;
            }
            catch (PowerCutException)
            {
                // the next start of the launcher
            }

            setup.GoOn();
            Assert.True(setup.Service.TakeBackHalfInstalled(Packs.Luminous));
            Assert.Equal(before, setup.All());
            Assert.False(setup.HasWorkFolder);
        }

        Assert.InRange(stops, 8, 100);
    }

    [Fact]
    public async Task NothingNewComesInWhileTheOldCannotGoBack()
    {
        using var setup = Setup.WithOneToTwo();
        var before = setup.All();
        var update = (await setup.Service.FindAsync(Packs.Luminous))!;
        await setup.StopBeforeTheLastFileAsync();
        setup.KeepInUse("1.szs");
        Assert.False(setup.Service.TakeBackHalfInstalled(Packs.Luminous));
        var result = await setup.Service.InstallAsync(Packs.Luminous, update, new());
        Assert.Contains("still open", result.Error!.Message);
        // Play and the SD card copy stop there, instead of using a mixture
        Assert.True((await setup.Service.BringUpToDateAsync(Packs.Luminous, Setup.Window())).IsFailure);

        setup.GoOn(); // the game is closed
        Assert.NotNull(await setup.Service.FindAsync(Packs.Luminous));
        Assert.Equal(before, setup.All());
        Assert.True((await setup.Service.InstallAsync(Packs.Luminous, update, new())).IsSuccess);
        Assert.Equal(Setup.Two, setup.All());
    }

    /// <summary>A plan that the disk has damaged: every old file still says itself where it belongs.</summary>
    [Fact]
    public async Task ADamagedPlanBringsTheOldTracksBackToo()
    {
        using var setup = Setup.WithOneToTwo();
        var before = setup.All();
        await setup.StopBeforeTheLastFileAsync();
        setup.Put("../track-update/plan.json", "[{");
        Assert.True(setup.Service.TakeBackHalfInstalled(Packs.Luminous));
        var after = setup.All();
        Assert.Equal(before, after.Where(file => before.ContainsKey(file.Key)).ToDictionary());
        Assert.Equal(["CTBRSTM/4_n.brstm", "CTBRSTM/5_n.brstm", "Tracks/4.szs"], after.Keys.Except(before.Keys)); // on no list
    }

    [Fact]
    public async Task NobodyChangesTheTracksOfARunningGame()
    {
        using var setup = Setup.WithOneToTwo();
        var before = setup.All();
        setup.Placement.IsGameRunning.Returns(true);
        var presentation = Setup.Window();
        Assert.True((await setup.Service.BringUpToDateAsync(Packs.Luminous, presentation)).IsSuccess); // it plays on with the ones it has
        presentation.Received(1).Warn(Arg.Is<string>(text => text.Contains("Track Update 2") && text.Contains("still open")));
        Assert.Equal(before, setup.All());

        setup.Placement.IsGameRunning.Returns(false);
        Assert.True((await setup.Service.BringUpToDateAsync(Packs.Luminous, presentation)).IsSuccess);
        Assert.Equal(Setup.Two, setup.All());
    }

    /// <summary>On most disks both names are the same file: it stays.</summary>
    [Fact]
    public async Task AFileThatOnlyGetsOtherCapitalsStays()
    {
        using var setup = new Setup();
        setup.Put("Tracks/arena 2.szs", "an arena");
        setup.Publish(1, ("/Binaries/Tracks.txt", "1 0\n"), ("/Race/Course/Arena 2.szs", "an arena"), ("/Race/Course/arena 2.szs", null));
        var update = (await setup.Service.FindAsync(Packs.Luminous))!;
        Assert.True((await setup.Service.InstallAsync(Packs.Luminous, update, new())).IsSuccess);
        Assert.Equal("an arena", setup.Get("Tracks/arena 2.szs"));
        Assert.Empty(setup.Service.GetGoneFiles(Packs.Luminous));
    }

    [Fact]
    public async Task WithoutAPackABetaThatCanOrAServerThereIsNothing()
    {
        using var old = new Setup(beta: 158);
        old.Publish(1, ("/Race/Course/1.szs", "x"));
        Assert.Null(await old.Service.FindAsync(Packs.Luminous));

        using var silent = new Setup();
        Assert.Null(await silent.Service.FindAsync(Packs.Luminous));
        Assert.Equal(TracksText.None, await silent.Service.GetTextAsync(Packs.Luminous));

        using var none = new Setup(beta: null);
        none.Publish(1, ("/Race/Course/1.szs", "x"));
        Assert.Null(await none.Service.FindAsync(Packs.Luminous));
    }

    [Fact]
    public async Task TheTextOfTheNewestOneIsTheServers()
    {
        using var setup = new Setup();
        setup.Put("Binaries/Tracks.txt", "1 0000AAAA\n#159 2026-12-28\nTrack Update 1\n- New: One\n");
        setup.Publish(
            2,
            (
                "/Binaries/Tracks.txt",
                "2 0000BBBB\n#160 2026-12-30\nTrack Update 2\n- New: Two\n- Removed: One\n#159 2026-12-28\nTrack Update 1\n- New: One\n"
            )
        );
        var text = await setup.Service.GetTextAsync(Packs.Luminous);
        Assert.Equal(2, text.Number);
        Assert.Equal([(2, 160, 2), (1, 159, 1)], text.Entries.Select(entry => (entry.Number, entry.Beta, entry.Changes.Count)));
        Assert.Equal(1, setup.Service.GetInstalledNumber(Packs.Luminous));
    }

    [Fact]
    public void TheKeysTheGameTrustsAreFoundInItsCode()
    {
        using var key = RSA.Create(2048);
        var code = Setup.Code(key);
        // Retro WFC's comes first, and all of it is there once for each region's disc
        byte[] all = [.. code, .. code];
        Assert.Equal(
            [Setup.LoginServersKey.ExportParameters(false).Modulus!, key.ExportParameters(false).Modulus!],
            TrackUpdate.FindTrustedKeys(all)
        );
        code[Setup.KeyAt + 300] ^= 1;
        Assert.Single(TrackUpdate.FindTrustedKeys(code));
        Assert.Empty(TrackUpdate.FindTrustedKeys([]));
    }

    private sealed class PowerCutException : Exception;

    private sealed class Sync(List<DistributionProgress> to) : IProgress<DistributionProgress>
    {
        public void Report(DistributionProgress value) => to.Add(value);
    }

    /// <summary>An installed pack, whose game trusts one owner, and a room server.</summary>
    private sealed class Setup : HttpMessageHandler, IHttpClientFactory
    {
        public const int KeyAt = 0x1238;
        public static readonly RSA LoginServersKey = RSA.Create(2048);

        private readonly MockFileSystem _files = new();
        private static readonly RSA Owner = RSA.Create(2048),
            Manager = RSA.Create(2048);
        private readonly string _folder;

        public Dictionary<string, byte[]> Files { get; } = [];
        public List<string> Asked { get; } = [];
        public bool IsSilent { get; set; }
        public TrackUpdateService Service { get; }
        public ILauncherPlacement Placement { get; } = Substitute.For<ILauncherPlacement>();

        public Setup(int? beta = 159)
        {
            var paths = Substitute.For<ICustomDistributionPaths>();
            var root = _files.Path.GetFullPath("Luminous");
            _folder = _files.Path.Combine(root, "LumReduxBETA");
            paths.GetRootFolderPath(Packs.Luminous).Returns(root);
            paths.GetPackFolderPath(Packs.Luminous).Returns(_folder);
            paths.GetDownloadFolderPath(Packs.Luminous).Returns(_files.Path.GetFullPath("Downloads"));
            paths.ReadVersion(Packs.Luminous).Returns(beta is { } number ? new PackVersion(number, $"Beta {number}") : null);
            Service = new(
                this,
                paths,
                _files,
                Placement,
                NullLogger<TrackUpdateService>.Instance,
                new DownloadOptions(Silence: TimeSpan.FromMilliseconds(100))
            );
            Put("Binaries/CodeR.pul", Code(Owner));
            _files.Intercept.Event(OnChange, _ => _isStop is not null);
        }

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            Asked.Add(path);
            if (Files.Count == 0)
                throw new HttpRequestException("no server");
            return Task.FromResult(
                Files.TryGetValue(path, out var file)
                    ? new HttpResponseMessage
                    {
                        Content = IsSilent ? new StreamContent(new SilentStream(file[..1])) : new ByteArrayContent(file),
                    }
                    : new(HttpStatusCode.NotFound)
            );
        }

        private string At(string relative) => _files.Path.Combine([_folder, .. relative.Split('/')]);

        public void Put(string relative, string text) => Put(relative, Encoding.UTF8.GetBytes(text));

        /// <summary>A pack with track update 1, and 2 on the server: files that are new, others, the same, gone, and in a new folder.</summary>
        public static Setup WithOneToTwo()
        {
            var setup = new Setup();
            setup.Put("Binaries/Config.pul", "list 1");
            setup.Put("Binaries/Tracks.txt", "1 00000001\n");
            setup.Put("Tracks/1.szs", "one");
            setup.Put("Tracks/2.szs", "two");
            setup.Put("Tracks/3.szs", "three");
            setup.Put("Ghosts/Experts/1_150.rkg", "driven on one");
            setup.Publish(
                2,
                ("/Binaries/Config.pul", "list 2"),
                ("/Binaries/Tracks.txt", "2 00000002\n"),
                ("/Race/Course/1.szs", "another one"),
                ("/Race/Course/2.szs", "two"),
                ("/Race/Course/3.szs", null),
                ("/Race/Course/4.szs", "four"),
                ("/Experts/1_150.rkg", null),
                ("/sound/strm/4_n.brstm", "its song"),
                ("/sound/strm/5_n.brstm", "its song")
            );
            return setup;
        }

        public static readonly SortedDictionary<string, string> Two = new(StringComparer.Ordinal)
        {
            ["Binaries/Config.pul"] = "list 2",
            ["Binaries/Tracks.txt"] = "2 00000002\n",
            ["CTBRSTM/4_n.brstm"] = "its song",
            ["CTBRSTM/5_n.brstm"] = "its song",
            ["Tracks/1.szs"] = "another one",
            ["Tracks/2.szs"] = "two",
            ["Tracks/4.szs"] = "four",
        };

        /// <summary>What is in the pack's folder, without its code.</summary>
        public SortedDictionary<string, string> All() =>
            new(
                _files
                    .Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories)
                    .Where(path => !path.EndsWith("CodeR.pul", StringComparison.Ordinal))
                    .ToDictionary(
                        path => _files.Path.GetRelativePath(_folder, path).Replace('\\', '/'),
                        path => _files.File.ReadAllText(path)
                    ),
                StringComparer.Ordinal
            );

        /// <summary>A progress window that only lets the work run.</summary>
        public static IDistributionOperationPresentation Window()
        {
            var presentation = Substitute.For<IDistributionOperationPresentation>();
            presentation
                .RunAsync(Arg.Any<string>(), Arg.Any<Func<DistributionOperation, Task<OperationResult>>>())
                .Returns(call => call.Arg<Func<DistributionOperation, Task<OperationResult>>>()(new()));
            return presentation;
        }

        public bool HasWorkFolder => _files.Directory.Exists(_files.Path.Combine(_folder, "..", "track-update"));

        private Func<string, bool>? _isStop;
        private bool _isPowerCut;

        public bool HasStopped { get; private set; }

        /// <summary>From the n-th change of a file on (creating, writing, moving, deleting): once, or for good when the power is gone.</summary>
        public void StopAt(int step, bool isPowerCut)
        {
            var n = 0;
            (_isStop, _isPowerCut, HasStopped) = (_ => n++ == step, isPowerCut, false);
        }

        /// <summary>An installation whose files have all changed places but Tracks.txt, when the power goes off.</summary>
        public async Task StopBeforeTheLastFileAsync()
        {
            var update = (await Service.FindAsync(Packs.Luminous))!;
            var setAside = _files.Path.Combine("track-update", "old", "Binaries", "Tracks.txt");
            (_isStop, _isPowerCut, HasStopped) = (path => path.EndsWith(setAside, StringComparison.Ordinal), true, false);
            await Assert.ThrowsAsync<PowerCutException>(() => Service.InstallAsync(Packs.Luminous, update, new()));
            GoOn();
        }

        public void KeepInUse(string name) =>
            (_isStop, _isPowerCut, HasStopped) = (path => path.EndsWith(name, StringComparison.Ordinal), false, false);

        public void GoOn() => (_isStop, _isPowerCut, HasStopped) = (null, false, false);

        private void OnChange(ChangeDescription change)
        {
            if (HasStopped && _isPowerCut)
                throw new PowerCutException();
            if (_isStop?.Invoke(change.Path) != true)
                return;
            HasStopped = true;
            throw _isPowerCut ? new PowerCutException() : new IOException("The file is in use.");
        }

        private void Put(string relative, byte[] data)
        {
            _files.Directory.CreateDirectory(_files.Path.GetDirectoryName(At(relative))!);
            _files.File.WriteAllBytes(At(relative), data);
        }

        public string? Get(string relative) => _files.File.Exists(At(relative)) ? _files.File.ReadAllText(At(relative)) : null;

        public static string Sha(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

        /// <summary>A CodeR.pul: the key somewhere among other things.</summary>
        public static byte[] Code(RSA key)
        {
            var code = new byte[0x4000];
            new Random(1).NextBytes(code);
            KeyWords(LoginServersKey).CopyTo(code, 0x400);
            KeyWords(key).CopyTo(code, KeyAt);
            return code;
        }

        private static byte[] KeyWords(RSA key)
        {
            var n = new BigInteger(key.ExportParameters(false).Modulus!, isUnsigned: true, isBigEndian: true);
            var two32 = BigInteger.One << 32;
            var inverse = BigInteger.One;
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

        public void Damage(int number, int at) => Files[$"/tracks/luminous/revision/{number}"][at] ^= 1;

        public void Publish(int number, params (string Path, string? Text)[] files) => Publish(number, files, Owner);

        /// <summary>As the Track Tool makes it. No text: the file is gone.</summary>
        public void Publish(int number, (string Path, string? Text)[] files, RSA owner)
        {
            static byte[] Signed(byte[] body, RSA key) =>
                [.. body, .. key.SignData(body, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)];

            var certificate = new byte[0x250];
            "LUTC"u8.CopyTo(certificate);
            BinaryPrimitives.WriteUInt16BigEndian(certificate.AsSpan(4), 1);
            BinaryPrimitives.WriteUInt32BigEndian(certificate.AsSpan(8), 0x129A);
            KeyWords(Manager).CopyTo(certificate, 0x40);
            certificate = Signed(certificate, owner);

            var list = new byte[0x20 + certificate.Length + 0x60 * files.Length];
            "LUTL"u8.CopyTo(list);
            BinaryPrimitives.WriteUInt16BigEndian(list.AsSpan(4), 1);
            BinaryPrimitives.WriteUInt16BigEndian(list.AsSpan(6), (ushort)files.Length);
            BinaryPrimitives.WriteUInt32BigEndian(list.AsSpan(8), (uint)number);
            BinaryPrimitives.WriteUInt32BigEndian(list.AsSpan(0x10), (uint)certificate.Length);
            certificate.CopyTo(list, 0x20);
            for (var i = 0; i < files.Length; i++)
            {
                var entry = list.AsSpan(0x20 + certificate.Length + 0x60 * i, 0x60);
                var data = Encoding.UTF8.GetBytes(files[i].Text ?? "");
                SHA256.HashData(data).CopyTo(entry);
                BinaryPrimitives.WriteUInt32BigEndian(entry[0x20..], (uint)data.Length);
                BinaryPrimitives.WriteUInt32BigEndian(entry[0x24..], (uint)number);
                entry[0x28] = (byte)(files[i].Text is null ? 2 : 1);
                Encoding.ASCII.GetBytes(files[i].Path).CopyTo(entry[0x2C..]);
                if (files[i].Text is { } text)
                    Files[$"/tracks/luminous/file/{Sha(text)}"] = data;
            }

            var root = new byte[0x80];
            "LUTR"u8.CopyTo(root);
            BinaryPrimitives.WriteUInt16BigEndian(root.AsSpan(4), 1);
            BinaryPrimitives.WriteUInt32BigEndian(root.AsSpan(8), 0x129A);
            BinaryPrimitives.WriteUInt32BigEndian(root.AsSpan(0xC), (uint)number);
            BinaryPrimitives.WriteUInt32BigEndian(root.AsSpan(0x18), 159);
            BinaryPrimitives.WriteUInt32BigEndian(root.AsSpan(0x1C), (uint)list.Length);
            SHA256.HashData(list).CopyTo(root, 0x20);
            Files[$"/tracks/luminous/revision/{number}"] = [.. Signed(root, Manager), .. list];
            Files["/tracks/luminous"] = Encoding.UTF8.GetBytes(
                $$"""{"pack":"Luminous Redux","revision":{{number}},"name":"Track Update {{number}}","newestBeta":159}"""
            );
        }
    }
}
