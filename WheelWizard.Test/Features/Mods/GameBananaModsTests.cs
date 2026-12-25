using System.Linq.Expressions;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Testably.Abstractions.Testing;
using WheelWizard.ApplicationData;
using WheelWizard.Mods;
using WheelWizard.Mods.GameBanana;
using WheelWizard.Shared.Downloads;
using WheelWizard.Shared.Services;

namespace WheelWizard.Test.Features.Mods;

public class GameBananaModsTests
{
    [Fact]
    public async Task List_LeavesOutRatedModsAndThoseWithoutFiles()
    {
        var fixture = new Fixture();
        fixture.Answer<ModListAnswer>(
            """
            { "_aMetadata": { "_nRecordCount": 4, "_bIsComplete": false },
              "_aRecords": [
                { "_idRow": 1, "_sName": "Sonic", "_bHasContentRatings": false, "_bHasFiles": true, "_nLikeCount": 12, "_aSubmitter": { "_sName": "Somebody" },
                  "_aPreviewMedia": { "_aImages": [ { "_sType": "screenshot", "_sBaseUrl": "https://images.gamebanana.com/img/ss/mods", "_sFile": "a.jpg", "_sFile530": "530-90_a.jpg" } ] } },
                { "_idRow": 2, "_sName": "For adults", "_bHasContentRatings": true, "_bHasFiles": true },
                { "_idRow": 3, "_sName": "Without files", "_bHasContentRatings": false, "_bHasFiles": false },
                { "_idRow": 5, "_sName": "Table - Retro Rewind", "_aRootCategory": { "_sName": "Skins" } },
                { "_idRow": 6, "_sName": "Toad - RR - Reupload" },
                { "_idRow": 7, "_sName": "Airship", "_aRootCategory": { "_sName": "Tracks" } },
                { "_idRow": 4, "_sName": "From elsewhere", "_aPreviewMedia": { "_aImages": [ { "_sBaseUrl": "https://example.com/gamebanana.com", "_sFile": "b.jpg" } ] } } ] }
            """
        );

        var list = (await fixture.Mods.FindAsync(null, ModOrder.Newest, 1)).Value;

        Assert.True(list.HasMore);
        Assert.Equal(
            [
                new OnlineMod(1, "Sonic", "Somebody", "https://images.gamebanana.com/img/ss/mods/530-90_a.jpg", 12),
                new OnlineMod(4, "From elsewhere", "", null, 0),
            ],
            list.Mods
        );
    }

    [Fact]
    public async Task FileList_TellsWhatADownloadBrings()
    {
        var fixture = new Fixture();
        fixture.Answer("\nMoto V2/Karts/la_bike-fk.szs\nMoto V2/Driver, Menu/fk.brres\n", isJson: false);

        var content = await fixture.Mods.GetContentAsync(new(5, "moto.zip", null, 1, null, true));

        Assert.Equal((1, 1), (content!.FileCount, content.Unused));
    }

    [Theory]
    [InlineData("5eb63bbbe01eeed093cb22bb8f5acdc3", true, true)]
    [InlineData("00000000000000000000000000000000", true, false)]
    [InlineData("5eb63bbbe01eeed093cb22bb8f5acdc3", false, false)]
    public async Task Download_IsCheckedBeforeItIsUnpacked(string md5, bool isClean, bool isUsed)
    {
        var fixture = new Fixture();

        var result = await fixture.Mods.InstallAsync(
            new(9, "Moto", "Somebody", "2.0", "", [], 0, 0, []),
            new(5, "../../moto.ZIP", null, 11, md5, isClean)
        );

        Assert.Equal(isUsed, result.IsSuccess);
        await fixture.Installer.Received(isUsed ? 1 : 0).UnpackAsync("/data/Downloads/Mods/5.zip", new("Moto", "Somebody", "2.0", 9, 5));
        Assert.False(fixture.Files.File.Exists("/data/Downloads/Mods/5.zip"));
    }

    [Fact]
    public async Task Download_ThatAnAntivirusTakesAway_IsAnError()
    {
        var fixture = new Fixture { KeepsDownloads = false };

        var installed = await fixture.Mods.InstallAsync(
            new(9, "Moto", "Somebody", null, "", [], 0, 0, []),
            new(5, "moto.zip", null, 11, "5eb63bbbe01eeed093cb22bb8f5acdc3", true)
        );

        Assert.True(installed.IsFailure);
        Assert.StartsWith("This could not be opened", installed.Error.Message);
        Assert.Empty(fixture.Installer.ReceivedCalls());
    }

    [Fact]
    public async Task Details_HaveTheLargerPictures()
    {
        var fixture = new Fixture();
        fixture.Answer<ModAnswer>(
            """
            { "_idRow": 9, "_sName": "Moto", "_sVersion": " ", "_nLikeCount": 4, "_nDownloadCount": 50, "_sText": "Hello<br>there", "_aSubmitter": { "_sName": "Somebody" },
              "_aPreviewMedia": { "_aImages": [
                { "_sBaseUrl": "https://images.gamebanana.com/img/ss/mods", "_sFile": "a.jpg", "_sFile530": "530-90_a.jpg", "_sFile800": "800-90_a.jpg" },
                { "_sBaseUrl": "https://images.gamebanana.com/img/ss/mods", "_sFile": "b.jpg" } ] },
              "_aFiles": [ { "_idRow": 5, "_sFile": "moto.zip", "_sDescription": "Karts &amp; bikes", "_nFilesize": 11, "_sAvResult": "clean" }, { "_idRow": 0, "_sFile": "x.zip" } ] }
            """
        );

        var mod = (await fixture.Mods.GetAsync(9)).Value;

        Assert.Equal(
            ["https://images.gamebanana.com/img/ss/mods/800-90_a.jpg", "https://images.gamebanana.com/img/ss/mods/b.jpg"],
            mod.PictureUrls
        );
        Assert.Null(mod.Version);
        Assert.Equal("Hello\nthere", mod.Text);
        Assert.Equal([new OnlineModFile(5, "moto.zip", "Karts & bikes", 11, null, true)], mod.Files);
        Assert.Equal("https://gamebanana.com/mods/9", mod.PageUrl);
    }

    [Theory]
    [InlineData("One<br>two<br /><br><br><br>three", "One\ntwo\n\nthree")]
    [InlineData("<p>A &amp; B</p><ul><li>first</li><li>second</li></ul>", "A & B\n\n• first\n• second")]
    [InlineData("<script>alert(1)</script><b>bold</b>   <a href=\"https://example.com\">link</a>", "bold link")]
    public void Description_BecomesPlainText(string html, string text) => Assert.Equal(text, GameBananaMods.ToText(html));

    private sealed class Fixture
    {
        private readonly IApiCaller<IGameBananaApi> _api = Substitute.For<IApiCaller<IGameBananaApi>>();
        public MockFileSystem Files { get; } = new(options => options.SimulatingOperatingSystem(SimulationMode.Linux));
        public IModInstaller Installer { get; } = Substitute.For<IModInstaller>();
        public GameBananaMods Mods { get; }
        public bool KeepsDownloads { get; init; } = true;

        public Fixture()
        {
            var location = Substitute.For<IApplicationDataLocation>();
            location.DirectoryPath.Returns("/data");
            var downloads = Substitute.For<IDownloadService>();
            downloads
                .DownloadAsync(
                    "https://gamebanana.com/dl/5",
                    Arg.Any<string>(),
                    true,
                    Arg.Any<IProgress<DownloadProgress>?>(),
                    Arg.Any<CancellationToken>()
                )
                .Returns(call =>
                {
                    Files.Directory.CreateDirectory("/data/Downloads/Mods");
                    if (KeepsDownloads)
                        Files.File.WriteAllText(call.ArgAt<string>(1), "hello world");
                    return Ok(call.ArgAt<string>(1));
                });
            Installer
                .UnpackAsync(Arg.Any<string>(), Arg.Any<ModOrigin>(), Arg.Any<IProgress<int>?>(), Arg.Any<CancellationToken>())
                .Returns(ModFixture.Mod("moto"));
            Mods = new(new("https://gamebanana.com"), _api, downloads, Installer, location, Files, NullLogger<GameBananaMods>.Instance);
        }

        public void Answer<T>(T answer) => _api.CallApiAsync(Arg.Any<Expression<Func<IGameBananaApi, Task<T>>>>()).Returns(Ok(answer));

        public void Answer<T>(string json) => Answer(JsonSerializer.Deserialize<T>(json)!);

        public void Answer(string text, bool isJson) => Answer<string>(answer: text);
    }
}
