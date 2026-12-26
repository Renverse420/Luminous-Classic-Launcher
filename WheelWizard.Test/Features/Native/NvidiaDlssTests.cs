using System.Security.Cryptography;
using System.Text;
using WheelWizard.CustomDistributions;
using WheelWizard.Native;
using WheelWizard.Shared;
using WheelWizard.Shared.Downloads;
using WheelWizard.Shared.Platform;

namespace WheelWizard.Test.Features.Native;

public sealed class NvidiaDlssTests : IDisposable
{
    // Stand-ins: NVIDIA's own files are far too big, and not ours to have here
    private static readonly string[] Contents = ["the license", "super resolution", "frame generation"];

    private readonly string _root = Directory.CreateTempSubdirectory("lcl-nvidia-").FullName;
    private readonly Downloads _downloads = new();

    private string Folder => Path.Combine(_root, "DLSS");
    private string DownloadFolder => Path.Combine(_root, "Downloads");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private NvidiaDlss Dlss(string version = "1.0") => new(_downloads, Substitute.For<IGraphicsCards>(), Release(version));

    private static NvidiaDlssRelease Release(string version) =>
        new(version, "c0ff33", [Pin("LICENSE.txt", 0), Pin("lib/rel/nvngx_dlss.dll", 1), Pin("lib/rel/nvngx_dlssg.dll", 2)]);

    private static NvidiaDlssFile Pin(string path, int content)
    {
        var bytes = Encoding.UTF8.GetBytes(Contents[content]);
        return new(path, bytes.Length, Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }

    private Task<OperationResult> DownloadAsync(NvidiaDlss dlss, CancellationToken token = default) =>
        dlss.DownloadAsync(Folder, DownloadFolder, new(CancellationToken: token));

    [Fact]
    public async Task Files_AreDownloadedOnce_IntoTheirVersionsFolder()
    {
        var dlss = Dlss();
        Assert.Null(dlss.Find(Folder));

        Assert.True((await DownloadAsync(dlss)).IsSuccess);

        var folder = Path.Combine(Folder, "1.0");
        Assert.Equal(folder, dlss.Find(Folder));
        Assert.Equal(["LICENSE.txt", "nvngx_dlss.dll", "nvngx_dlssg.dll"], Directory.GetFiles(folder).Select(Path.GetFileName).Order());
        Assert.Equal("super resolution", File.ReadAllText(Path.Combine(folder, "nvngx_dlss.dll")));
        Assert.Empty(Directory.GetFiles(DownloadFolder));
        Assert.Equal(
            [
                "https://raw.githubusercontent.com/NVIDIA/DLSS/c0ff33/LICENSE.txt",
                "https://raw.githubusercontent.com/NVIDIA/DLSS/c0ff33/lib/rel/nvngx_dlss.dll",
                "https://raw.githubusercontent.com/NVIDIA/DLSS/c0ff33/lib/rel/nvngx_dlssg.dll",
            ],
            _downloads.Asked
        );

        _downloads.Asked.Clear();
        Assert.True((await DownloadAsync(dlss)).IsSuccess);
        Assert.Empty(_downloads.Asked);
    }

    [Theory]
    [InlineData("super resolutioN")] // as long as the right one
    [InlineData("super resolution, cut")]
    public async Task WrongFile_IsDeleted_AndNamed(string content)
    {
        _downloads.Answers["nvngx_dlss.dll"] = content;
        var dlss = Dlss();
        var result = await DownloadAsync(dlss);
        Assert.True(result.IsFailure);
        Assert.Contains("nvngx_dlss.dll", result.Error.Message);
        Assert.Contains(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content))), result.Error.Message);
        Assert.Empty(Directory.GetFiles(DownloadFolder));
        Assert.Null(dlss.Find(Folder));

        // Only what is missing comes at the next try
        _downloads.Answers.Clear();
        _downloads.Asked.Clear();
        Assert.True((await DownloadAsync(dlss)).IsSuccess);
        Assert.Equal(["nvngx_dlss.dll", "nvngx_dlssg.dll"], _downloads.Asked.Select(Path.GetFileName));
        Assert.NotNull(dlss.Find(Folder));
    }

    [Fact]
    public async Task Cancelled_KeepsWhatIsThere_AndGoesOnFromThere()
    {
        using var cancel = new CancellationTokenSource();
        _downloads.Before = url =>
        {
            if (url.EndsWith("nvngx_dlssg.dll"))
                cancel.Cancel();
        };
        var dlss = Dlss();
        Assert.True((await DownloadAsync(dlss, cancel.Token)).IsFailure);
        Assert.Null(dlss.Find(Folder));
        Assert.True(File.Exists(Path.Combine(Folder, "1.0", "nvngx_dlss.dll")));

        _downloads.Before = null;
        _downloads.Asked.Clear();
        Assert.True((await DownloadAsync(dlss)).IsSuccess);
        Assert.Equal(["nvngx_dlssg.dll"], _downloads.Asked.Select(Path.GetFileName));
    }

    [Fact]
    public async Task AllFiles_AreOneDownloadInTheWindow()
    {
        // It works out the speed and the time left from the first file on: a bar that started again for each one would make them wrong
        var reports = new List<DistributionProgress>();
        var progress = Substitute.For<IProgress<DistributionProgress>>();
        progress.Report(Arg.Do<DistributionProgress>(reports.Add));
        Assert.True((await Dlss().DownloadAsync(Folder, DownloadFolder, new(progress))).IsSuccess);

        // 11, 16 and 16 bytes, each of them at the start, at a third and at the end
        Assert.Equal([0, 6, 25, 37, 62, 74, 100], reports.Select(report => report.Percent).OfType<int>().Distinct());
        Assert.Equal([43], reports.Select(report => report.TotalBytes).OfType<long>().Distinct());
        Assert.Equal(3, reports.Count(report => report.Message?.StartsWith("Downloading ") == true));
    }

    [Fact]
    public async Task NoConnection_IsAFailure_AndAnEarlierDownloadIsUsed()
    {
        _downloads.Before = _ => throw new IOException("no connection");
        var dlss = Dlss();
        var result = await DownloadAsync(dlss);
        Assert.Contains("no connection", result.Error!.Message);

        // Downloaded in full, but the launcher was closed before they were in their place
        File.WriteAllText(Path.Combine(DownloadFolder, "LICENSE.txt"), Contents[0]);
        File.WriteAllText(Path.Combine(DownloadFolder, "nvngx_dlss.dll"), Contents[1]);
        File.WriteAllText(Path.Combine(DownloadFolder, "nvngx_dlssg.dll"), Contents[2]);
        Assert.True((await DownloadAsync(dlss)).IsSuccess);
        Assert.NotNull(dlss.Find(Folder));
    }

    [Fact]
    public async Task CutOffFile_CountsAsMissing()
    {
        var dlss = Dlss();
        await DownloadAsync(dlss);
        File.WriteAllText(Path.Combine(Folder, "1.0", "nvngx_dlssg.dll"), "frame");
        Assert.Null(dlss.Find(Folder));
        _downloads.Asked.Clear();
        await DownloadAsync(dlss);
        Assert.Equal(["nvngx_dlssg.dll"], _downloads.Asked.Select(Path.GetFileName));
        Assert.NotNull(dlss.Find(Folder));
    }

    [Fact]
    public async Task OldVersion_GoesOnceTheNewOneIsComplete()
    {
        await DownloadAsync(Dlss());
        var newer = Dlss("2.0");
        Assert.Null(newer.Find(Folder));

        _downloads.Answers["nvngx_dlssg.dll"] = "something else";
        Assert.True((await DownloadAsync(newer)).IsFailure);
        Assert.NotNull(Dlss().Find(Folder));

        _downloads.Answers.Clear();
        Assert.True((await DownloadAsync(newer)).IsSuccess);
        Assert.Equal(["2.0"], Directory.GetDirectories(Folder).Select(Path.GetFileName));
    }

    [Fact]
    public async Task LocalCopies_AreUsedForTests_ButCheckedAsWell()
    {
        var local = Directory.CreateDirectory(Path.Combine(_root, "local")).FullName;
        File.WriteAllText(Path.Combine(local, "nvngx_dlss.dll"), Contents[1]);
        File.WriteAllText(Path.Combine(local, "nvngx_dlssg.dll"), "not the right one");
        Environment.SetEnvironmentVariable(NvidiaDlssRelease.LocalFolderEnvironmentVariable, local);
        try
        {
            Assert.Contains("nvngx_dlssg.dll", (await DownloadAsync(Dlss())).Error!.Message);
            Assert.Equal(["LICENSE.txt"], _downloads.Asked.Select(Path.GetFileName)); // not there, so it comes from NVIDIA
            File.WriteAllText(Path.Combine(local, "nvngx_dlssg.dll"), Contents[2]);
            Assert.True((await DownloadAsync(Dlss())).IsSuccess);
        }
        finally
        {
            Environment.SetEnvironmentVariable(NvidiaDlssRelease.LocalFolderEnvironmentVariable, null);
        }
        Assert.Equal(2, Directory.GetFiles(local).Length);
    }

    [Fact]
    public void PinnedRelease_NamesNvidiasFiles()
    {
        var pinned = NvidiaDlssRelease.Pinned;
        // The two names the game looks for, and the license that goes with them
        Assert.Equal(["LICENSE.txt", "nvngx_dlss.dll", "nvngx_dlssg.dll"], pinned.Files.Select(file => file.Name));
        Assert.All(pinned.Files, file => Assert.Matches("^[0-9a-f]{64}$", file.Sha256));
        Assert.Matches("^[0-9a-f]{40}$", pinned.Commit);
        Assert.StartsWith("https://github.com/NVIDIA/DLSS/blob/" + pinned.Commit, pinned.LicenseUrl);
        Assert.InRange(pinned.Megabytes, 1, 1000);
    }

    [Theory]
    [InlineData("NVIDIA GeForce RTX 2060", 0x10DE, true)]
    [InlineData("NVIDIA GeForce RTX 3050 Laptop GPU", 0x10DE, true)]
    [InlineData("NVIDIA GeForce RTX 5090", 0x10DE, true)]
    [InlineData("NVIDIA RTX A2000", 0x10DE, true)]
    [InlineData("Quadro RTX 4000", 0x10DE, true)]
    [InlineData("NVIDIA TITAN RTX", 0x10DE, true)]
    [InlineData("NVIDIA GeForce GTX 1660 SUPER", 0x10DE, false)]
    [InlineData("NVIDIA GeForce MX450", 0x10DE, false)]
    [InlineData("NVIDIA T1000", 0x10DE, false)]
    [InlineData("AMD Radeon RX 7900 XTX", 0x1002, false)]
    [InlineData("Intel(R) Arc(TM) A770 Graphics", 0x8086, false)]
    [InlineData("Microsoft Basic Render Driver", 0x1414, false)]
    [InlineData("Somebody's RTX", 0x1002, false)]
    public void Dlss_IsForNvidiasRtxCards(string name, uint vendor, bool runs)
    {
        Assert.Equal(runs, NvidiaDlss.RunsOn(new(name, vendor)));
        var cards = Substitute.For<IGraphicsCards>();
        // A laptop has another one in its processor, and can switch the big one off
        var dlss = new NvidiaDlss(_downloads, cards);
        cards.All.Returns([new("Intel(R) UHD Graphics", 0x8086)]);
        Assert.False(dlss.HasCard);
        cards.All.Returns([new("Intel(R) UHD Graphics", 0x8086), new(name, vendor)]);
        Assert.Equal(runs, dlss.HasCard);
    }

    [Fact]
    public void ThisComputersCards_CanBeRead()
    {
        var cards = new GraphicsCards();
        // Windows always has one more than there are: the one it draws with itself, without any card
        Assert.Equal(OperatingSystem.IsWindows(), cards.All.Count > 0);
        Assert.All(cards.All, card => Assert.NotEmpty(card.Name));
        if (OperatingSystem.IsWindows())
            Assert.NotSame(cards.All, cards.All); // asked again: a laptop can switch one off and on while the launcher is open
    }

    /// <summary>NVIDIA's repository.</summary>
    private sealed class Downloads : IDownloadService
    {
        public List<string> Asked { get; } = [];
        public Dictionary<string, string> Answers { get; } = [];
        public Action<string>? Before { get; set; }

        public Task<OperationResult<string>> DownloadAsync(
            string url,
            string destinationPath,
            bool useExactPath = false,
            IProgress<DownloadProgress>? progress = null,
            CancellationToken cancellationToken = default
        )
        {
            Assert.True(useExactPath);
            Asked.Add(url);
            Before?.Invoke(url);
            cancellationToken.ThrowIfCancellationRequested();
            var name = Path.GetFileName(url);
            var content = Answers.GetValueOrDefault(
                name,
                Contents[Array.IndexOf(["LICENSE.txt", "nvngx_dlss.dll", "nvngx_dlssg.dll"], name)]
            );
            foreach (var received in new[] { 0, content.Length / 3, content.Length })
                progress?.Report(new(received, content.Length));
            File.WriteAllText(destinationPath, content);
            return Task.FromResult(Ok(destinationPath));
        }
    }
}
