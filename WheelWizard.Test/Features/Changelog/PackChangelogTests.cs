using System.IO.Abstractions;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Testably.Abstractions.Testing;
using WheelWizard.Changelog;
using WheelWizard.CustomDistributions;
using WheelWizard.Shared;
using WheelWizard.Test.Features.TrackUpdates;
using WheelWizard.TrackUpdates;

namespace WheelWizard.Test.Features.Changelog;

public class PackChangelogTests
{
    private const string Text =
        "# The game's changelog. Lines with # are not shown.\r\n\r\nBeta 154\r\n- More free memory\r\n\r\nBeta 153\r\n- Boxes in their team's color\r\n-\tBombs too \r\n";

    private const string FileInZip = "LumReduxBETA/Binaries/Changelog.txt";

    #region The file

    [Fact]
    public void Parse_ReadsTheListAsTheGameDoes()
    {
        var betas = PackChangelogFile.Parse(Text);

        Assert.Equal(["Beta 154", "Beta 153"], betas.Select(beta => beta.Name));
        Assert.Equal([154, 153], betas.Select(beta => beta.Number));
        Assert.Equal(["More free memory"], Texts(betas[0]));
        Assert.Equal(["Boxes in their team's color", "Bombs too"], Texts(betas[1]));
    }

    [Fact]
    public void Parse_TakesClassicsNames_AndWhatAnEditorLeaves()
    {
        var betas = PackChangelogFile.Parse("\uFEFF- of no beta\nv5 Beta 42\n-\n- One\n  - Two\nThe first one\n- Three\n");

        Assert.Equal([("v5 Beta 42", (int?)42), ("The first one", null)], betas.Select(beta => (beta.Name, beta.Number)));
        Assert.Equal(["One", "Two"], Texts(betas[0]));
        Assert.Equal(["Three"], Texts(betas[1]));
        Assert.Empty(PackChangelogFile.Parse("# nothing\n\n"));
    }

    private static IEnumerable<string> Texts(ChangelogBeta beta) => beta.Changes.Select(change => change.Text);

    [Fact]
    public void Parse_OutOfBeta_HasGroupsInAVersion()
    {
        var versions = PackChangelogFile.Parse(
            "v5.0.1\n- Later\n\nv5.0.0\n- All that is new\n\nOnline\n- Rooms\n- Lists\n\nTime Trials\n- States\n",
            Packs.Classic
        );

        Assert.Equal([("v5.0.1", (int?)70), ("v5.0.0", 69)], versions.Select(version => (version.Name, version.Number)));
        Assert.Equal(
            [
                new("All that is new"),
                new("Online", IsGroup: true),
                new("Rooms"),
                new("Lists"),
                new("Time Trials", IsGroup: true),
                new("States"),
            ],
            versions[1].Changes
        );
    }

    #endregion

    #region One file out of a zip on a server

    [Fact]
    public async Task RemoteZip_DownloadsOnlyWhatItNeeds()
    {
        // The pack's tracks before it, so that the list is far from the zip's end
        var server = new Server(
            MakeZip(("readme.txt", "hello"u8.ToArray()), (FileInZip, Encoding.UTF8.GetBytes(Text)), ("Tracks.bin", Noise(6_000_000)))
        );

        var read = await server.ReadAsync(FileInZip);

        Assert.True(read.IsSuccess);
        Assert.Equal(Text, Encoding.UTF8.GetString(read.Value!));
        Assert.InRange(server.Served, 1, 400_000);
        // The first answer came from another address, as GitHub's do: the next questions go straight there
        Assert.Equal(["https://github.test/pack.zip", "https://files.test/1"], server.Asked.Distinct());
    }

    [Fact]
    public async Task RemoteZip_KnowsWhatTheZipDoesNotHave()
    {
        var read = await new Server(MakeZip(("other.txt", [1, 2, 3]))).ReadAsync(FileInZip);

        Assert.True(read.IsSuccess);
        Assert.Null(read.Value);
    }

    [Fact]
    public async Task RemoteZip_TakesAWholeSmallFile_FromAServerWithoutParts()
    {
        var zip = MakeZip((FileInZip, Encoding.UTF8.GetBytes(Text)));

        var read = await new Server(zip) { GivesParts = false }.ReadAsync(FileInZip);
        Assert.Equal(Text, Encoding.UTF8.GetString(read.Value!));

        // but not a whole pack
        Assert.True((await new Server(zip) { GivesParts = false, Size = 700_000_000 }.ReadAsync(FileInZip)).IsFailure);
    }

    [Fact]
    public async Task RemoteZip_FailsWithoutAnException()
    {
        Assert.True((await new Server(Noise(5_000)).ReadAsync(FileInZip)).IsFailure);
        Assert.True((await new Server([]) { Size = 5_000, Status = HttpStatusCode.NotFound }.ReadAsync(FileInZip)).IsFailure);
    }

    #endregion

    #region Which list is shown

    [Fact]
    public void Installed_IsThePacksOwnList()
    {
        var setup = new Setup();
        Assert.Empty(setup.Service.GetInstalled(Packs.Luminous).Betas);
        Assert.Null(setup.Service.GetInstalled(Packs.Luminous).Installed);

        setup.Install(Packs.Luminous, 154, Text);

        var changelog = setup.Service.GetInstalled(Packs.Luminous);
        Assert.Equal(["Beta 154", "Beta 153"], changelog.Betas.Select(beta => beta.Name));
        Assert.Equal(154, changelog.Installed!.Number);
        Assert.All(changelog.Betas, beta => Assert.True(changelog.IsInstalled(beta)));
        Assert.Empty(setup.Service.GetInstalled(Packs.Classic).Betas);
    }

    [Theory]
    [InlineData(154)]
    [InlineData(155)] // a build that isn't out yet
    public async Task Newer_IsNothing_WhenTheNewestIsInstalled(int installed)
    {
        var setup = new Setup();
        setup.Install(Packs.Luminous, installed, Text);
        setup.Publish(Packs.Luminous, 154, (1_000, Text));

        var newer = await setup.Service.GetNewerAsync(Packs.Luminous);

        Assert.True(newer.IsSuccess);
        Assert.Null(newer.Value);
        Assert.Empty(setup.Read);
    }

    [Fact]
    public async Task Newer_ComesFromTheNewestBetasSmallestZip_Once()
    {
        var setup = new Setup();
        setup.Install(Packs.Luminous, 153, "Beta 153\n- Boxes\n");
        setup.Publish(Packs.Luminous, 154, (1_000, Text), (900_000, "wrong"));

        var newer = (await setup.Service.GetNewerAsync(Packs.Luminous)).Value!;

        Assert.Equal(["Beta 154", "Beta 153"], newer.Betas.Select(beta => beta.Name));
        Assert.Equal([false, true], newer.Betas.Select(newer.IsInstalled));
        Assert.Equal(["154-1000 LumReduxBETA/Binaries/Changelog.txt"], setup.Read);

        // Asked again, it is known; and the update that was made since then counts
        setup.Install(Packs.Luminous, 154, Text);
        Assert.Null((await setup.Service.GetNewerAsync(Packs.Luminous)).Value);
        setup.Install(Packs.Luminous, 152, "Beta 152\n- Fixed\n");
        var again = (await setup.Service.GetNewerAsync(Packs.Luminous)).Value!;
        Assert.Equal([false, false], again.Betas.Select(again.IsInstalled));
        Assert.Single(setup.Read);
    }

    [Fact]
    public async Task Newer_LooksIntoTheNextZip_WhenOneHasNoList()
    {
        var setup = new Setup();
        setup.Publish(Packs.Classic, 42, (1_000, null), (900_000, "v5 Beta 42\n- One\n"));

        var newer = (await setup.Service.GetNewerAsync(Packs.Classic)).Value!;

        Assert.Equal(["v5 Beta 42"], newer.Betas.Select(beta => beta.Name));
        Assert.Null(newer.Installed);
        Assert.Equal(["42-1000 ctgpclassicB/Binaries/Changelog.txt", "42-900000 ctgpclassicB/Binaries/Changelog.txt"], setup.Read);
    }

    [Fact]
    public async Task Newer_SaysWhenItCouldNotBeRead()
    {
        var setup = new Setup();
        setup
            .Releases.GetReleasesAsync(Packs.Luminous)
            .ReturnsForAnyArgs(Task.FromResult<OperationResult<IReadOnlyList<PackRelease>>>(Fail("offline")));
        Assert.True((await setup.Service.GetNewerAsync(Packs.Luminous)).IsFailure);

        setup.Publish(Packs.Luminous, 154, (1_000, null));
        Assert.True((await setup.Service.GetNewerAsync(Packs.Luminous)).IsFailure);
    }

    #endregion

    private static byte[] Noise(int length)
    {
        var bytes = new byte[length];
        new Random(1).NextBytes(bytes);
        return bytes;
    }

    private static byte[] MakeZip(params (string Name, byte[] Content)[] files)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in files)
            {
                using var entry = zip.CreateEntry(name).Open();
                entry.Write(content);
            }
        }

        return stream.ToArray();
    }

    /// <summary>A server with one zip that counts what it gives out.</summary>
    private sealed class Server(byte[] file) : HttpMessageHandler, IHttpClientFactory
    {
        public bool GivesParts { get; init; } = true;
        public long? Size { get; init; }
        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;
        public long Served { get; private set; }
        public List<string> Asked { get; } = [];

        public Task<OperationResult<byte[]?>> ReadAsync(string name) =>
            new RemoteZip(this, NullLogger<RemoteZip>.Instance).ReadFileAsync(
                new("pack.zip", "https://github.test/pack.zip", Size ?? file.Length, null),
                name
            );

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Add(request.RequestUri!.AbsoluteUri);
            var response = new HttpResponseMessage(Status) { RequestMessage = new(HttpMethod.Get, "https://files.test/1") };
            var range = request.Headers.Range!.Ranges.Single();
            var (start, end) = GivesParts && Status == HttpStatusCode.OK ? ((int)range.From!, (int)range.To! + 1) : (0, file.Length);
            response.Content = new ByteArrayContent(file, start, end - start);
            if (GivesParts && Status == HttpStatusCode.OK)
            {
                response.StatusCode = HttpStatusCode.PartialContent;
                response.Content.Headers.ContentRange = new ContentRangeHeaderValue(start, end - 1, file.Length);
            }

            Served += end - start;
            return Task.FromResult(response);
        }
    }

    [Fact]
    public async Task TrackUpdatesStandAmongTheBetas()
    {
        var setup = new Setup();
        setup.Install(Packs.Luminous, 160, "Beta 160\n- Code\nBeta 159\n- First\nBeta 158\n- Old");
        setup
            .Tracks.GetInstalledText(Packs.Luminous)
            .Returns(
                TracksText.Parse("2 0000ABCD\n#160 2026-12-30\nTrack Update 2\n- New: B\n#159 2026-12-28\nTrack Update 1\n- New: A\n")
            );
        setup.Tracks.GetInstalledNumber(Packs.Luminous).Returns(2);
        setup.Publish(Packs.Luminous, 160, (100, null));

        var installed = setup.Service.GetInstalled(Packs.Luminous);
        Assert.Equal(["Track Update 2", "Beta 160", "Track Update 1", "Beta 159", "Beta 158"], installed.Betas.Select(beta => beta.Name));
        Assert.All(installed.Betas, beta => Assert.True(installed.IsInstalled(beta)));
        Assert.Null((await setup.Service.GetNewerAsync(Packs.Luminous)).Value);

        // a third one is out, but not here yet
        setup
            .Tracks.GetTextAsync(Packs.Luminous, Arg.Any<CancellationToken>())
            .Returns(
                TracksText.Parse(
                    "3 0000ABCE\n#160 2026-12-31\nTrack Update 3\n- Removed: A\n#160 2026-12-30\nTrack Update 2\n- New: B\n#159 2026-12-28\nTrack Update 1\n- New: A\n"
                )
            );
        var newer = (await setup.Service.GetNewerAsync(Packs.Luminous)).Value!;
        Assert.Equal(
            ["Track Update 3", "Track Update 2", "Beta 160", "Track Update 1", "Beta 159", "Beta 158"],
            newer.Betas.Select(beta => beta.Name)
        );
        Assert.Equal(["Track Update 3"], newer.Betas.Where(beta => !newer.IsInstalled(beta)).Select(beta => beta.Name));
        Assert.All(newer.Betas, beta => Assert.Null(beta.Date));
    }

    [Fact]
    public async Task OutOfBeta_TrackUpdatesAreTheVersionsLastNumber_WithTheirDate()
    {
        var setup = new Setup();
        setup.Install(Packs.Classic, 70, "v5.0.1\n- Code\n\nv5.0.0\n- All that is new\nOnline\n- Rooms\n");
        const string first =
            "#69 2027-01-20\nTrack Update 6\n- Updated: B\n#69 2027-01-01\nTrack Update 5\n- New: B\n#66 2026-12-31\nTrack Update 4\n- New: A\n";
        setup.Tracks.GetInstalledText(Packs.Classic).Returns(TracksText.Parse("6 0000ABCD\n" + first));
        setup.Tracks.GetInstalledNumber(Packs.Classic).Returns(6);
        setup.Publish(Packs.Classic, 70, (100, null));

        // the one from the betas is part of v5.0.0
        var installed = setup.Service.GetInstalled(Packs.Classic);
        Assert.Equal(["v5.0.1", "v5.0.0.2", "v5.0.0.1", "v5.0.0"], installed.Betas.Select(beta => beta.Name));
        Assert.Equal([null, new DateOnly(2027, 1, 20), new DateOnly(2027, 1, 1), null], installed.Betas.Select(beta => beta.Date));

        // one more, after v5.0.1: the last number goes on
        setup
            .Tracks.GetTextAsync(Packs.Classic, Arg.Any<CancellationToken>())
            .Returns(TracksText.Parse("7 0000ABCE\n#70 2027-02-14\nTrack Update 7\n- New: C\n" + first));
        var newer = (await setup.Service.GetNewerAsync(Packs.Classic)).Value!;
        Assert.Equal(["v5.0.1.3", "v5.0.1", "v5.0.0.2", "v5.0.0.1", "v5.0.0"], newer.Betas.Select(beta => beta.Name));
        Assert.Equal(["v5.0.1.3"], newer.Betas.Where(beta => !newer.IsInstalled(beta)).Select(beta => beta.Name));
    }

    /// <summary>The launcher's folders, a releases page and the zips on it.</summary>
    private sealed class Setup : IRemoteZip
    {
        private readonly MockFileSystem _files = new();
        private readonly Dictionary<string, string?> _lists = [];
        private readonly ICustomDistributionPaths _paths = Substitute.For<ICustomDistributionPaths>();

        public IPackReleaseService Releases { get; } = Substitute.For<IPackReleaseService>();
        public PackChangelogService Service { get; }
        public ITrackUpdateService Tracks { get; } = NoTrackUpdates.Make();
        public List<string> Read { get; } = [];

        public Setup()
        {
            _paths.ReadVersion(default!).ReturnsForAnyArgs((PackVersion?)null);
            _paths.GetPackFolderPath(default!).ReturnsForAnyArgs(call => _files.Path.GetFullPath(call.Arg<PackDefinition>().PackFolder));
            Service = new(_paths, Releases, this, Tracks, _files, NullLogger<PackChangelogService>.Instance);
        }

        public void Install(PackDefinition pack, int beta, string changelog)
        {
            _paths.ReadVersion(pack).Returns(new PackVersion(beta, $"{pack.BetaWord} {beta}"));
            var folder = _files.Path.Combine(_paths.GetPackFolderPath(pack), "Binaries");
            _files.Directory.CreateDirectory(folder);
            _files.File.WriteAllText(_files.Path.Combine(folder, "Changelog.txt"), changelog);
        }

        /// <summary>The last zip is the whole pack's, those before it are updates.</summary>
        public void Publish(PackDefinition pack, int beta, params (long Size, string? Changelog)[] zips)
        {
            var assets = zips.Select(zip => new PackReleaseAsset(
                    $"{beta}-{zip.Size}",
                    $"https://github.test/{beta}-{zip.Size}",
                    zip.Size,
                    null
                ))
                .ToList();
            foreach (var (asset, zip) in assets.Zip(zips))
                _lists[asset.Name] = zip.Changelog;
            var release = new PackRelease(
                beta,
                "tag",
                assets[^1],
                [.. assets[..^1].Select(asset => new PackPatchAsset(beta - 1, beta, asset))]
            );
            Releases
                .GetReleasesAsync(pack, Arg.Any<bool>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<OperationResult<IReadOnlyList<PackRelease>>>(new([release])));
        }

        public Task<OperationResult<byte[]?>> ReadFileAsync(PackReleaseAsset zip, string name, CancellationToken cancellationToken)
        {
            Read.Add($"{zip.Name} {name}");
            return Task.FromResult(Ok(_lists[zip.Name] is { } list ? Encoding.UTF8.GetBytes(list) : null));
        }
    }
}
