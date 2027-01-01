using System.IO.Abstractions;
using System.IO.Compression;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using Testably.Abstractions;
using Testably.Abstractions.Testing;
using WheelWizard.ApplicationData;
using WheelWizard.CustomDistributions;
using WheelWizard.Models.Enums;
using WheelWizard.Settings;
using WheelWizard.Settings.Types;
using WheelWizard.Shared.Downloads;
using WheelWizard.Shared.Platform;
using WheelWizard.Shared.Processes;
using WheelWizard.Test.Features.TrackUpdates;
using WheelWizard.Test.Shared;
using WheelWizard.TrackUpdates;

namespace WheelWizard.Test.Features.CustomDistributions;

public class PackTests
{
    // Both packs' XMLs as they are shipped (Luminous Beta 142, Classic v5 Beta 35), reduced to what the launcher reads.
    private const string LuminousXml = """
        <wiidisc version="1">
          <id game="RMC"/>
          <options>
            <section name="Luminous Redux v2 BETA">
              <option name="Luminous Redux">
                <choice name="On"><patch id="LumReduxBETA" /><patch id="LumRedux2BETA"/><patch id="savetosdrwfcpulsarBETA" /></choice>
                <choice name="On+OptSave"><patch id="LumReduxBETA" /><patch id="LumRedux2BETA"/><patch id="savetosdoptpulsarBETA" /></choice>
                <choice name="On+CTGPCSave"><patch id="LumReduxBETA" /><patch id="LumRedux2BETA"/><patch id="savetosdclassicoptpulsarBETA" /></choice>
                <choice name="On+LumSave"><patch id="LumReduxBETA" /><patch id="LumRedux2BETA"/><patch id="savetosdlumoptpulsarBETA" /></choice>
              </option>
            </section>
          </options>
          <patch id="savetosdrwfcpulsarBETA"><savegame clone="true" external="/riivolution/save/RetroWFC_NoVR/{$__gameid}{$__region}"/></patch>
          <patch id="savetosdoptpulsarBETA"><savegame clone="true" external="/riivolution/save/optpack/{$__gameid}{$__region}"/></patch>
          <patch id="savetosdclassicoptpulsarBETA"><savegame clone="true" external="/riivolution/save/ctgprc{$__region}"/></patch>
          <patch id="savetosdlumoptpulsarBETA"><savegame clone="true" external="/riivolution/save/luminous{$__region}"/></patch>
          <patch id="LumRedux2BETA"><file external="/LumReduxBETA/Binaries/CodeR.pul" disc="/Binaries/Code.pul" create="true"/></patch>
          <patch id="LumReduxBETA"><memory valuefile="/LumReduxBETA/Binaries/Loader.pul" offset="0x80004000"/></patch>
        </wiidisc>
        """;

    private const string ClassicXml = """
        <wiidisc version="1">
          <id game="RMC"/>
          <options>
            <section name="CTGP Classic v5">
              <option name="CTGP Classic + Save To SD Options">
                <choice name="On"><patch id="CTGPClassicBeta" /><patch id="savetosdrwfcpulsarBeta" /></choice>
                <choice name="On+CTGPCSave"><patch id="CTGPClassicBeta" /><patch id="savetosdclassicoptpulsarBeta" /></choice>
              </option>
            </section>
          </options>
          <patch id="savetosdrwfcpulsarBeta"><savegame clone="true" external="/riivolution/save/RetroWFC_NoVR/{$__gameid}{$__region}"/></patch>
          <patch id="savetosdclassicoptpulsarBeta"><savegame clone="true" external="/riivolution/save/ctgprc{$__region}"/></patch>
          <patch id="CTGPClassicBeta"><folder external="/ctgpclassicB/Tracks" disc="/Race/Course" create="true"/></patch>
        </wiidisc>
        """;

    #region XML and Version.txt

    [Fact]
    public void Xml_ReadsSectionOptionAndEachChoicesSaveFolder()
    {
        var info = PackXml.Parse(LuminousXml)!;

        Assert.Equal("Luminous Redux v2 BETA", info.SectionName);
        Assert.Equal("Luminous Redux", info.OptionName);
        Assert.Equal(["On", "On+OptSave", "On+CTGPCSave", "On+LumSave"], info.Choices.Select(choice => choice.Name));
        Assert.Equal([1, 2, 3, 4], info.Choices.Select(choice => choice.Number));
        Assert.Equal("/riivolution/save/ctgprc{$__region}", info.Choice(3).SaveExternal);
        // An unknown number falls back to the first choice.
        Assert.Equal("On", info.Choice(9).Name);
    }

    [Theory]
    [InlineData(
        "/riivolution/save/RetroWFC_NoVR/{$__gameid}{$__region}",
        MarioKartWiiEnums.Regions.Europe,
        "riivolution/save/RetroWFC_NoVR/RMCP"
    )]
    [InlineData("/riivolution/save/optpack/{$__gameid}{$__region}", MarioKartWiiEnums.Regions.Japan, "riivolution/save/optpack/RMCJ")]
    [InlineData("/riivolution/save/ctgprc{$__region}", MarioKartWiiEnums.Regions.America, "riivolution/save/ctgprcE")]
    [InlineData("/riivolution/save/luminous{$__region}", MarioKartWiiEnums.Regions.Korea, "riivolution/save/luminousK")]
    public void SavePath_ExpandsLikeRiivolution(string external, MarioKartWiiEnums.Regions region, string expected) =>
        Assert.Equal(expected, PackXmlInfo.ExpandSavePath(external, region));

    [Theory]
    [InlineData("not xml")]
    [InlineData("<other/>")]
    [InlineData("<wiidisc><options><section name=\"x\"><option name=\"y\"/></section></options></wiidisc>")]
    public void Xml_ThatIsNotAPack_IsNull(string xml) => Assert.Null(PackXml.Parse(xml));

    [Theory]
    [InlineData("142\r\nBeta 142\r\n", 142, "Beta 142")]
    [InlineData("35\nv5 Beta 35\n", 35, "v5 Beta 35")]
    [InlineData("7", 7, "Beta 7")]
    public void VersionFile_HasTheNumberThenTheName(string text, int number, string name) =>
        Assert.Equal(new PackVersion(number, name), PackVersionFile.Parse(text));

    [Theory]
    [InlineData("")]
    [InlineData("Beta 142")]
    [InlineData("-1")]
    public void VersionFile_WithoutANumber_IsNull(string text) => Assert.Null(PackVersionFile.Parse(text));

    #endregion

    #region Releases

    [Fact]
    public void Releases_AreReadPerPack_FromTheTagAndTheAssetNames()
    {
        var releases = PackReleaseService.Select(
            Packs.Luminous,
            [
                Release("luminous-beta-142", ("Luminous.Redux.v2.Beta.142.zip", 1000), ("Luminous.Redux.v2.Mini.Beta.142.zip", 10)),
                Release("luminous-beta-140", ("Luminous.Redux.v2.Beta.140.zip", 1000), ("Luminous.Redux.v2.Beta.139.to.Beta.140.zip", 20)),
                Release("classic-v5-beta-35", ("CTGP.Classic.v5.Beta.35.zip", 600)),
                Release("luminous-beta-141", draft: true),
                Release("luminous-beta-latest"),
            ]
        );

        Assert.Equal([142, 140], releases.Select(release => release.Number));
        Assert.Equal("Luminous.Redux.v2.Beta.142.zip", releases[0].Full!.Name);
        Assert.Equal(new PackPatchAsset(141, 142, releases[0].Patches[0].Asset), releases[0].Patches[0]);
        Assert.Equal((139, 140), (releases[1].Patches[0].From, releases[1].Patches[0].To));
        Assert.Equal("abc123", releases[0].Full!.Sha256);
        Assert.Equal(
            [35],
            PackReleaseService
                .Select(Packs.Classic, [Release("classic-v5-beta-35", ("CTGP.Classic.v5.Beta.35.zip", 600))])
                .Select(r => r.Number)
        );
    }

    [Fact]
    public void Releases_OutOfBeta_GoOnCounting()
    {
        var releases = PackReleaseService.Select(
            Packs.Classic,
            [
                Release("classic-v5.0.1.3", ("CTGP.Classic.v5.0.1.3.zip", 600), ("CTGP.Classic.v5.0.1.3.Mini.zip", 5)),
                // the same one once more, for launchers that don't know the new names
                Release("classic-v5-beta-69", ("CTGP.Classic.v5.Beta.69.zip", 600), ("CTGP.Classic.v5.Beta.66.to.Beta.69.zip", 7)),
                Release(
                    "classic-v5.0.0.0",
                    ("CTGP.Classic.v5.0.0.0.zip", 600),
                    ("CTGP.Classic.v5.Beta.66.to.v5.0.0.0.zip", 7),
                    ("CTGP.Classic.v5.Beta.66.to.v5.0.1.3.zip", 9)
                ),
                Release("classic-v5-beta-66", ("CTGP.Classic.v5.Beta.66.zip", 600), ("CTGP.Classic.v5.Mini.Beta.66.zip", 5)),
                Release("classic-v5.1", ("CTGP.Classic.v5.1.zip", 600)),
                Release("luminous-beta-181", ("Luminous.Redux.v2.Beta.181.zip", 1000)),
            ]
        );

        Assert.Equal([70, 69, 66], releases.Select(release => release.Number));
        Assert.Equal(["v5.0.1.3", "v5.0.0.0", "v5 Beta 66"], releases.Select(release => Packs.Classic.NameOf(release)));
        Assert.Equal("CTGP.Classic.v5.0.1.3.zip", releases[0].Full!.Name);
        Assert.Equal("CTGP.Classic.v5.0.0.0.zip", releases[1].Full!.Name);
        // v5 Beta 66 -> v5.0.0.0 -> v5.0.1.3
        var plan = PackReleaseService.Plan(66, releases)!;
        Assert.Equal([(66, 69), (69, 70)], plan.Patches.Select(patch => (patch.From, patch.To)));
        Assert.Equal((65, 66), (releases[2].Patches[0].From, releases[2].Patches[0].To));
    }

    [Theory]
    [InlineData(68, "v5 Beta 68", 4, "v5 Beta 68, Track Update 4", "v5 Beta 68", "Track Update 4")]
    [InlineData(69, "v5.0.0", 4, "v5.0.0.0", "v5.0.0.0", "v5.0.0.0")]
    [InlineData(69, "v5.0.0", 5, "v5.0.0.1", "v5.0.0.1", "v5.0.0.1")]
    [InlineData(70, "v5.0.1", 5, "v5.0.1.1", "v5.0.1.1", "v5.0.1.1")]
    [InlineData(81, "v5.0.12", 0, "v5.0.12.0", "v5.0.12.0", "v5.0.12.0")]
    [InlineData(70, "v5.0.1", 20000, "v5.0.1.9999", "v5.0.1.9999", "v5.0.1.9999")]
    public void ClassicsNames(int number, string inThePack, int trackUpdate, string name, string shortName, string tracks)
    {
        var version = new PackVersion(number, inThePack);

        Assert.Equal(name, Packs.Classic.NameOf(version, trackUpdate));
        Assert.Equal(shortName, Packs.Classic.ShortNameOf(version, trackUpdate));
        Assert.Equal(tracks, Packs.Classic.NameOfTracks(trackUpdate, number));
        Assert.Equal($"Beta {number + 100}", Packs.Luminous.NameOf(new PackVersion(number + 100, $"Beta {number + 100}"), 0));
    }

    [Fact]
    public void Plan_NothingInstalled_TakesTheNewestFullZip()
    {
        var plan = PackReleaseService.Plan(null, Chain())!;

        Assert.True(plan.IsFull);
        Assert.Equal(142, plan.To);
        Assert.Equal("Full 142", plan.Full!.Name);
    }

    [Fact]
    public void Plan_UpToDate_IsNothing() => Assert.Null(PackReleaseService.Plan(142, Chain()));

    [Fact]
    public void Plan_ChainsMiniAndSpanZips_FromTheInstalledBeta()
    {
        // 138 -> 140 by "Beta 139 to Beta 140"? No: that one starts at 139. 138 -> 139 (mini), 139 -> 140 (span), 140 -> 142 (span).
        var plan = PackReleaseService.Plan(138, Chain())!;

        Assert.False(plan.IsFull);
        Assert.Equal([(138, 139), (139, 140), (140, 142)], plan.Patches.Select(patch => (patch.From, patch.To)));
        Assert.Equal(30, plan.TotalBytes);
    }

    [Fact]
    public void Plan_PicksTheCheapestChain()
    {
        // From 140 the mini to 141 + the mini to 142 (5 + 5) beats "Beta 140 to Beta 142" (10)? Equal costs keep the first found;
        // make the span cheaper and it must win.
        var releases = Chain(spanBytes: 4);
        var plan = PackReleaseService.Plan(140, releases)!;

        Assert.Equal([(140, 142)], plan.Patches.Select(patch => (patch.From, patch.To)));
    }

    [Fact]
    public void Plan_WithAGapInTheChain_FallsBackToTheFullZip()
    {
        var plan = PackReleaseService.Plan(130, Chain())!;

        Assert.True(plan.IsFull);
        Assert.Equal(130, plan.From);
    }

    [Fact]
    public void Plan_WhenTheChainCostsMoreThanTheFullZip_TakesTheFullZip()
    {
        var plan = PackReleaseService.Plan(138, Chain(fullBytes: 25))!;

        Assert.True(plan.IsFull);
    }

    private static List<PackRelease> Chain(long fullBytes = 1000, long spanBytes = 10)
    {
        PackReleaseAsset Asset(string name, long size) => new(name, $"https://example.test/{name}", size, null);
        return
        [
            new(
                142,
                "luminous-beta-142",
                Asset("Full 142", fullBytes),
                [new(141, 142, Asset("Mini 142", 5)), new(140, 142, Asset("140 to 142", spanBytes))]
            ),
            new(141, "luminous-beta-141", Asset("Full 141", fullBytes), [new(140, 141, Asset("Mini 141", 5))]),
            new(140, "luminous-beta-140", Asset("Full 140", fullBytes), [new(139, 140, Asset("139 to 140", 10))]),
            new(139, "luminous-beta-139", Asset("Full 139", fullBytes), [new(138, 139, Asset("Mini 139", 10))]),
        ];
    }

    private static GitHubReleaseJson Release(string tag, params (string Name, long Size)[] assets) => Release(tag, false, assets);

    private static GitHubReleaseJson Release(string tag, bool draft, params (string Name, long Size)[] assets) =>
        new()
        {
            TagName = tag,
            Draft = draft,
            Assets = assets
                .Select(asset => new GitHubAssetJson
                {
                    Name = asset.Name,
                    Size = asset.Size,
                    BrowserDownloadUrl = $"https://example.test/{asset.Name}",
                    Digest = asset.Name.Contains("Beta.142.zip") && !asset.Name.Contains("Mini") ? "sha256:ABC123" : null,
                })
                .ToList(),
        };

    #endregion

    #region Paths

    [Theory]
    [InlineData(1, "/data/Packs/Luminous/Riivolution/save/RetroWFC_NoVR/RMCP")]
    [InlineData(2, "/data/Packs/Luminous/Riivolution/save/optpack/RMCP")]
    [InlineData(3, "/data/Packs/Luminous/Riivolution/save/ctgprcP")]
    [InlineData(4, "/data/Packs/Luminous/Riivolution/save/luminousP")]
    public void SaveFolder_FollowsTheChosenXmlChoice_AndTheFoldersThatExist(int choice, string expected)
    {
        var fixture = new Fixture();
        fixture.WriteXml(Packs.Luminous, LuminousXml);
        // The zip spells the folder Riivolution; the XML riivolution. An existing folder's spelling is followed.
        fixture.Fs.Directory.CreateDirectory("/data/Packs/Luminous/Riivolution/save/RetroWFC_NoVR/RMCP");
        fixture.LuminousSave.Set(choice, skipSave: true);

        Assert.Equal(expected, fixture.Paths.GetSaveFolderPath(Packs.Luminous, MarioKartWiiEnums.Regions.Europe));
    }

    /// <summary>
    /// Beta 175's XML has only "On" left. Whoever picked another choice before starts that one, and a native version is built
    /// with its number: one the XML doesn't have would start the game without the pack.
    /// </summary>
    [Fact]
    public void SaveChoice_ThatTheInstalledBetaNoLongerHas_IsItsFirst()
    {
        var fixture = new Fixture();
        fixture.LuminousSave.Set(3, skipSave: true);
        Assert.Equal(3, fixture.Paths.GetSaveChoice(Packs.Luminous)); // nothing installed: as it was picked
        fixture.WriteXml(Packs.Luminous, LuminousXml);
        Assert.Equal(3, fixture.Paths.GetSaveChoice(Packs.Luminous));

        var withOneChoice = Regex.Replace(LuminousXml, """<choice name="On\+.*?</choice>""", "");
        fixture.WriteXml(Packs.Luminous, withOneChoice);

        Assert.Equal("On", Assert.Single(PackXml.Parse(withOneChoice)!.Choices).Name);
        Assert.Equal(1, fixture.Paths.GetSaveChoice(Packs.Luminous));
        Assert.Equal(
            "/data/Packs/Luminous/Riivolution/save/RetroWFC_NoVR/RMCP",
            fixture.Paths.GetSaveFolderPath(Packs.Luminous, MarioKartWiiEnums.Regions.Europe)
        );
        Assert.Equal(3, fixture.LuminousSave.Value); // an older beta put back has it again
    }

    [Fact]
    public void Paths_KeepEachPackApart()
    {
        var fixture = new Fixture();
        fixture.WriteXml(Packs.Classic, ClassicXml);

        Assert.Equal("/data/Packs/Classic/ctgpclassic/Binaries/Version.txt", fixture.Paths.GetVersionFilePath(Packs.Classic));
        Assert.Equal("/data/Packs/Classic/Riivolution/ctgpclassic.xml", fixture.Paths.GetXmlFilePath(Packs.Classic));
        Assert.Equal("/data/Classic.json", fixture.Paths.GetLaunchJsonFilePath(Packs.Classic));
        Assert.Equal("/data/Packs/Luminous/LumReduxBETA/My Stuff", fixture.Paths.GetMyStuffFolderPath(Packs.Luminous));
        Assert.Equal("CTGP Classic v5", fixture.Paths.ReadXml(Packs.Classic)!.SectionName);
        Assert.Null(fixture.Paths.ReadXml(Packs.Luminous));
    }

    [Fact]
    public void ActivePack_FollowsTheSetting()
    {
        var fixture = new Fixture();
        Assert.Equal(PackId.Luminous, fixture.Paths.ActivePack.Id);
        fixture.ActivePack.Set("classic", skipSave: true);
        Assert.Equal(PackId.Classic, fixture.Paths.ActivePack.Id);
        Assert.Equal("/data/Packs/Classic", fixture.Paths.RootFolderPath);
    }

    #endregion

    #region Install and update

    [Fact]
    public async Task Install_PutsTheZipsLayoutInTheRoot_AndLeavesTheUsersFilesAlone()
    {
        var fixture = new Fixture();
        // What the user already has: a save, a My Stuff file, the launcher's settings.
        fixture.Write("/data/Packs/Luminous/riivolution/save/RetroWFC_NoVR/RMCP/rksys.dat", "my save");
        fixture.Write("/data/Packs/Luminous/LumReduxBETA/My Stuff/Kart.szs", "my kart");
        fixture.Write("/data/Packs/Luminous/LuminousLauncher/.settings", "my settings");
        fixture.Publish(
            ("luminous-beta-141", "Luminous Redux v2 Beta 141.zip", Zip(Full(141, ("LumReduxBETA/Tracks/old.szs", "old")))),
            ("luminous-beta-142", "Luminous Redux v2 Beta 142.zip", Zip(Full(142)))
        );

        var result = await fixture.Distribution(Packs.Luminous).InstallAsync(new());

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
        Assert.Equal(142, fixture.Distribution(Packs.Luminous).InstalledVersion!.Number);
        Assert.True(fixture.Fs.File.Exists("/data/Packs/Luminous/Riivolution/LuminousReduxBETA.xml"));
        Assert.True(fixture.Fs.File.Exists("/data/Packs/Luminous/apps/LuminousLauncher/boot.dol"));
        Assert.Equal("my save", fixture.Read("/data/Packs/Luminous/riivolution/save/RetroWFC_NoVR/RMCP/rksys.dat"));
        Assert.Equal("my kart", fixture.Read("/data/Packs/Luminous/LumReduxBETA/My Stuff/Kart.szs"));
        Assert.Equal("my settings", fixture.Read("/data/Packs/Luminous/LuminousLauncher/.settings"));
        // The download is gone once it is in place.
        Assert.Empty(fixture.Fs.Directory.EnumerateFiles("/data/Downloads/Luminous"));
    }

    [Fact]
    public async Task Update_AppliesTheMiniZip_ThenAFullReinstallTakesAwayWhatTheNewBetaDropped()
    {
        var fixture = new Fixture();
        fixture.Publish(("luminous-beta-141", "Luminous Redux v2 Beta 141.zip", Zip(Full(141, ("LumReduxBETA/Tracks/old.szs", "old")))));
        Assert.True((await fixture.Distribution(Packs.Luminous).InstallAsync(new())).IsSuccess);
        Assert.True(fixture.Fs.File.Exists("/data/Packs/Luminous/LumReduxBETA/Tracks/old.szs"));

        fixture.Publish(
            ("luminous-beta-141", "Luminous Redux v2 Beta 141.zip", Zip(Full(141, ("LumReduxBETA/Tracks/old.szs", "old")))),
            ("luminous-beta-142", "Luminous Redux v2 Beta 142.zip", Zip(Full(142))),
            ("luminous-beta-142", "Luminous Redux v2 Mini Beta 142.zip", Zip(Version(142), ("LumReduxBETA/Tracks/new.szs", "new")))
        );
        Assert.Equal(WheelWizardStatus.OutOfDate, (await fixture.Distribution(Packs.Luminous).GetCurrentStatusAsync()).Value);

        Assert.True((await fixture.Distribution(Packs.Luminous).UpdateAsync(new())).IsSuccess);

        Assert.Equal(142, fixture.Distribution(Packs.Luminous).InstalledVersion!.Number);
        Assert.Equal(1, fixture.Downloads.Count(url => url.Contains("Mini")));
        Assert.Equal(0, fixture.Downloads.Count(url => url.EndsWith("Beta 142.zip") && !url.Contains("Mini")));
        Assert.True(fixture.Fs.File.Exists("/data/Packs/Luminous/LumReduxBETA/Tracks/new.szs"));
        // A mini zip can't remove files, as on a console.
        Assert.True(fixture.Fs.File.Exists("/data/Packs/Luminous/LumReduxBETA/Tracks/old.szs"));
        Assert.Equal(WheelWizardStatus.Ready, (await fixture.Distribution(Packs.Luminous).GetCurrentStatusAsync()).Value);

        Assert.True((await fixture.Distribution(Packs.Luminous).ReinstallAsync(new())).IsSuccess);
        Assert.False(fixture.Fs.File.Exists("/data/Packs/Luminous/LumReduxBETA/Tracks/old.szs"));
    }

    [Fact]
    public async Task Remove_TakesThePacksFiles_AndKeepsTheUsers()
    {
        var fixture = new Fixture();
        fixture.Publish(("classic-v5-beta-35", "CTGP Classic v5 Beta 35.zip", Zip(Full(35, pack: Packs.Classic))));
        Assert.True((await fixture.Distribution(Packs.Classic).InstallAsync(new())).IsSuccess);
        fixture.Write("/data/Packs/Classic/ctgpclassicB/My Stuff/Music.brstm", "mine");
        fixture.Write("/data/Packs/Classic/riivolution/save/ctgprcP/rksys.dat", "save");

        Assert.True((await fixture.Distribution(Packs.Classic).RemoveAsync(new())).IsSuccess);

        Assert.Null(fixture.Distribution(Packs.Classic).InstalledVersion);
        Assert.False(fixture.Fs.File.Exists("/data/Packs/Classic/ctgpclassicB/Binaries/Version.txt"));
        Assert.False(fixture.Fs.File.Exists("/data/Packs/Classic/Riivolution/ctgpclassic.xml"));
        Assert.Equal("mine", fixture.Read("/data/Packs/Classic/ctgpclassicB/My Stuff/Music.brstm"));
        Assert.Equal("save", fixture.Read("/data/Packs/Classic/riivolution/save/ctgprcP/rksys.dat"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // somebody made a folder of the new name, without a pack in it
    public async Task OutOfBeta_TheBetasFolderGetsTheNewName(bool newFolderIsThere)
    {
        var fixture = new Fixture();
        var pack = Packs.Classic;
        fixture.Publish(
            (
                "classic-v5-beta-68",
                "CTGP Classic v5 Beta 68.zip",
                Zip(Full(68, pack, ("ctgpclassicB/Tracks/0.szs", "old"), ("ctgpclassicB/Tracks/7.szs", "only in the beta")))
            )
        );
        Assert.True((await fixture.Distribution(pack).InstallAsync(new())).IsSuccess);
        Assert.Equal("v5 Beta 68", fixture.Distribution(pack).InstalledName);
        Assert.Equal("/data/Packs/Classic/ctgpclassicB", fixture.Paths.GetPackFolderPath(pack));
        fixture.Write("/data/Packs/Classic/ctgpclassicB/My Stuff/Music.brstm", "mine");
        if (newFolderIsThere)
            fixture.Write("/data/Packs/Classic/ctgpclassic/My Stuff/Other.szs", "mine too");

        fixture.Publish(
            ("classic-v5-beta-68", "CTGP Classic v5 Beta 68.zip", Zip(Full(68, pack))),
            ("classic-v5.0.0.0", "CTGP Classic v5.0.0.0.zip", Zip(Full(69, pack, ("ctgpclassic/Tracks/0.szs", "new"))))
        );
        var updated = await fixture.Distribution(pack).UpdateAsync(new());

        Assert.True(updated.IsSuccess, updated.Error?.Message);
        Assert.Equal(69, fixture.Distribution(pack).InstalledVersion!.Number);
        Assert.Equal("/data/Packs/Classic/ctgpclassic", fixture.Paths.GetPackFolderPath(pack));
        Assert.Equal("new", fixture.Read("/data/Packs/Classic/ctgpclassic/Tracks/0.szs"));
        Assert.Equal("mine", fixture.Read("/data/Packs/Classic/ctgpclassic/My Stuff/Music.brstm"));
        Assert.False(fixture.Fs.File.Exists("/data/Packs/Classic/ctgpclassic/Tracks/7.szs")); // the version doesn't have it any more
        Assert.Empty(
            fixture.Fs.Directory.Exists("/data/Packs/Classic/ctgpclassicB")
                ? fixture.Fs.Directory.EnumerateFiles("/data/Packs/Classic/ctgpclassicB", "*", SearchOption.AllDirectories)
                : []
        );
        if (newFolderIsThere)
            Assert.Equal("mine too", fixture.Read("/data/Packs/Classic/ctgpclassic/My Stuff/Other.szs"));

        // and it is gone when it is removed, but for what is the player's
        Assert.True((await fixture.Distribution(pack).RemoveAsync(new())).IsSuccess);
        Assert.Null(fixture.Distribution(pack).InstalledVersion);
        Assert.Equal(
            newFolderIsThere ? 2 : 1,
            fixture.Fs.Directory.EnumerateFiles("/data/Packs/Classic/ctgpclassic", "*", SearchOption.AllDirectories).Count()
        );
    }

    [Fact]
    public void OutOfBeta_TheGamesOwnFilesAreNotThePacks()
    {
        string[] theirs =
        [
            "ctgpclassic/Settings.pul",
            "ctgpclassic/Miis.bak",
            "ctgpclassic/ghosts/00fd79a2/1m23s456.rkg",
            "ctgpclassic/Ghosts/00fd79a2/2/Trophy.pul",
            "ctgpclassic/Update/StateP.pul",
            "ctgpclassic/TrackUpdates/0123456789ab",
            "ctgpclassic/Tables/GP1.png",
        ];
        string[] thePacks =
        [
            "ctgpclassic/Binaries/Config.pul",
            "ctgpclassic/Binaries/Version.txt",
            "ctgpclassic/Tracks/0.szs",
            "ctgpclassic/Ghosts/Experts/0_150.rkg",
            "ctgpclassic/Ghosts/FolderToTrackName.txt",
            "ctgpclassic/Assets/UIAssets.szs",
            "ctgpclassic/Launcher/screen4_3.png",
            "ctgpclassicB/Binaries/Config.pul",
            "CTGPClassicLauncher/Loader.pul",
        ];
        Assert.All(theirs, path => Assert.True(Packs.Classic.IsGameData(path), path));
        Assert.All(thePacks, path => Assert.False(Packs.Classic.IsGameData(path), path));
        Assert.True(Packs.Luminous.IsGameData("LumRedux/Settings.pul"));
        Assert.False(Packs.Luminous.IsGameData("LumReduxBETA/Binaries/Config.pul"));
        Assert.Equal("ctgpclassicB", Packs.Classic.PackFolderOf(68));
        Assert.Equal("ctgpclassic", Packs.Classic.PackFolderOf(69));
        Assert.Equal("LumReduxBETA", Packs.Luminous.PackFolderOf(181));
    }

    /// <summary>CTGP Classic's pack and what the game saves are in one folder on the card.</summary>
    [Theory]
    [InlineData(68, "ctgpclassicB")]
    [InlineData(69, "ctgpclassic")]
    public async Task SdCard_ClassicComesNextToWhatTheGameSaved(int number, string folder)
    {
        var fixture = new Fixture();
        var pack = Packs.Classic;
        fixture.Publish(
            (
                number == 68 ? "classic-v5-beta-68" : "classic-v5.0.0.0",
                number == 68 ? "CTGP Classic v5 Beta 68.zip" : "CTGP Classic v5.0.0.0.zip",
                Zip(Full(number, pack, ($"{folder}/Tracks/0.szs", "track"), ($"{folder}/Ghosts/Experts/0_150.rkg", "expert")))
            )
        );
        Assert.True((await fixture.Distribution(pack).InstallAsync(new())).IsSuccess);
        fixture.Write("/card/ctgpclassic/Settings.pul", "settings");
        fixture.Write("/card/ctgpclassic/Ghosts/00fd79a2/time.rkg", "time");
        fixture.Tracks.GetGoneFiles(pack).Returns(["Tracks/9.szs"]);
        fixture.Write($"/card/{folder}/Tracks/9.szs", "gone");
        var sd = fixture.SdCard();

        var plan = sd.Plan(pack, "/card", includeWads: false).Value;
        Assert.True((await sd.CopyAsync(plan, new())).IsSuccess);

        Assert.Equal("track", fixture.Read($"/card/{folder}/Tracks/0.szs"));
        Assert.Equal("expert", fixture.Read($"/card/{folder}/Ghosts/Experts/0_150.rkg"));
        Assert.Equal($"code {number}", fixture.Read($"/card/{folder}/Binaries/CodeR.pul"));
        Assert.Equal("settings", fixture.Read("/card/ctgpclassic/Settings.pul"));
        Assert.Equal("time", fixture.Read("/card/ctgpclassic/Ghosts/00fd79a2/time.rkg"));
        Assert.False(fixture.Fs.File.Exists($"/card/{folder}/Tracks/9.szs"));
        Assert.Empty(sd.Plan(pack, "/card", includeWads: false).Value.Files);
    }

    [Fact]
    public async Task ADamagedDownload_IsRefused_AndNothingIsInstalled()
    {
        var fixture = new Fixture();
        fixture.Publish(("luminous-beta-142", "Luminous Redux v2 Beta 142.zip", Zip(Full(142))));
        fixture.ShaOverride = "0000";

        var result = await fixture.Distribution(Packs.Luminous).InstallAsync(new());

        Assert.True(result.IsFailure);
        Assert.Contains("damaged", result.Error.Message);
        Assert.Null(fixture.Distribution(Packs.Luminous).InstalledVersion);
    }

    [Fact]
    public async Task NothingPublished_SaysSo()
    {
        var fixture = new Fixture();
        fixture.Publish();

        var result = await fixture.Distribution(Packs.Classic).InstallAsync(new());

        Assert.True(result.IsFailure);
        Assert.Contains("no release", result.Error.Message);
    }

    [Fact]
    public void ZipsNeverBringUserData()
    {
        var distribution = new Fixture().Distribution(Packs.Luminous);
        Assert.True(distribution.IsUserData("Riivolution/save/RetroWFC_NoVR/RMCP/rksys.dat"));
        Assert.True(distribution.IsUserData("riivolution/config/LuminousReduxBETA.xml"));
        Assert.True(distribution.IsUserData("LumReduxBETA/My Stuff/a.szs"));
        Assert.True(distribution.IsUserData("LuminousLauncher/.settings"));
        Assert.False(distribution.IsUserData("LumReduxBETA/Binaries/CodeR.pul"));
        Assert.False(distribution.IsUserData("Riivolution/LuminousReduxBETA.xml"));
    }

    #endregion

    #region SD card

    [Fact]
    public async Task SdCard_GetsThePackAndLauncher_KeepsTheCardsOwnFiles_AndCopiesOnlyChanges()
    {
        var fixture = new Fixture();
        fixture.Publish(("luminous-beta-142", "Luminous Redux v2 Beta 142.zip", Zip(Full(142))));
        Assert.True((await fixture.Distribution(Packs.Luminous).InstallAsync(new())).IsSuccess);
        fixture.Write("/data/Packs/Luminous/LumReduxBETA/My Stuff/pc-only.szs", "pc");
        fixture.Write("/card/LumReduxBETA/My Stuff/card.szs", "card");
        fixture.Write("/card/riivolution/save/RetroWFC_NoVR/RMCP/rksys.dat", "console save");
        fixture.Write("/card/LumRedux/Update/StateP.pul", "console update");
        var sd = fixture.SdCard();

        var plan = sd.Plan(Packs.Luminous, "/card", includeWads: false);
        Assert.True(plan.IsSuccess);
        Assert.DoesNotContain(plan.Value.Files, file => file.Relative.StartsWith("wad/"));
        Assert.DoesNotContain(plan.Value.Files, file => file.Relative.Contains("My Stuff"));
        Assert.True((await sd.CopyAsync(plan.Value, new())).IsSuccess);

        Assert.True(fixture.Fs.File.Exists("/card/LumReduxBETA/Binaries/Version.txt"));
        Assert.True(fixture.Fs.File.Exists("/card/Riivolution/LuminousReduxBETA.xml"));
        Assert.True(fixture.Fs.File.Exists("/card/apps/LuminousLauncher/boot.dol"));
        Assert.False(fixture.Fs.File.Exists("/card/wad/LuminousLauncher/Channel.wad"));
        Assert.False(fixture.Fs.File.Exists("/card/LumReduxBETA/My Stuff/pc-only.szs"));
        Assert.Equal("card", fixture.Read("/card/LumReduxBETA/My Stuff/card.szs"));
        Assert.Equal("console save", fixture.Read("/card/riivolution/save/RetroWFC_NoVR/RMCP/rksys.dat"));
        Assert.Equal("console update", fixture.Read("/card/LumRedux/Update/StateP.pul"));

        var again = sd.Plan(Packs.Luminous, "/card", includeWads: true).Value;
        Assert.All(again.Files, file => Assert.StartsWith("wad/", file.Relative));
        Assert.Equal(plan.Value.Files.Count, again.Unchanged);
    }

    [Fact]
    public void SdCard_NeedsAnInstalledPack()
    {
        var fixture = new Fixture();
        fixture.Fs.Directory.CreateDirectory("/card");

        Assert.True(fixture.SdCard().Plan(Packs.Classic, "/card", includeWads: false).IsFailure);
    }

    [Theory]
    // A Mac calls every drive fixed; its cards are in /Volumes with a file system no Mac disk of its own has.
    [InlineData("macos", "/Volumes/WII", DriveType.Fixed, "msdos", "FAT32", "WII")]
    [InlineData("macos", "/Volumes/WII", DriveType.Fixed, "exfat", "exFAT", "WII")]
    [InlineData("windows", @"E:\", DriveType.Removable, "FAT32", "FAT32", "WII (E:)")]
    [InlineData("windows", @"E:\", DriveType.Removable, "exFAT", "exFAT", "WII (E:)")]
    public void SdCard_IsFoundOnWindowsAndMac(string system, string path, DriveType type, string format, string formatName, string name)
    {
        var drive = Assert.Single(FindDrives(system, path, type, format));

        Assert.Equal(path, drive.RootPath);
        Assert.Equal(name, drive.Name);
        Assert.Equal(formatName, drive.FormatName);
        Assert.Equal(formatName == "FAT32", drive.IsFat32);
        // Only Windows knows a label; the others give the path a second time.
        Assert.Equal(system == "windows" ? "WII" : "", drive.Label);
    }

    [Fact]
    public void SdCard_WithoutALabelHasItsDriveLetterAsName() => Assert.Equal("E:", new SdCardDrive(@"E:\", "", "FAT32", 0, 0).Name);

    [Theory]
    [InlineData("macos", "/", DriveType.Fixed, "apfs")]
    [InlineData("macos", "/Volumes/Backup", DriveType.Fixed, "apfs")]
    [InlineData("macos", "/private/var/folders/image", DriveType.Fixed, "msdos")]
    [InlineData("windows", "C:/", DriveType.Fixed, "NTFS")]
    public void SdCard_ListLeavesOtherDrivesOut(string system, string path, DriveType type, string format) =>
        Assert.Empty(FindDrives(system, path, type, format));

    private static IReadOnlyList<SdCardDrive> FindDrives(string system, string path, DriveType type, string format)
    {
        var root = Substitute.For<IDirectoryInfo>();
        root.FullName.Returns(path);
        var drive = Substitute.For<IDriveInfo>();
        drive.Name.Returns(path);
        drive.RootDirectory.Returns(root);
        drive.DriveType.Returns(type);
        drive.DriveFormat.Returns(format);
        drive.VolumeLabel.Returns(system == "windows" ? "WII" : path);
        drive.IsReady.Returns(true);
        var files = Substitute.For<IFileSystem>();
        files.DriveInfo.GetDrives().Returns([drive]);
        return new Fixture().SdCard(files, system).FindDrives();
    }

    [Fact]
    public void SdCard_OnLinuxComesFromTheSystemsOwnList()
    {
        var disk = Substitute.For<IDriveInfo>();
        disk.AvailableFreeSpace.Returns(5);
        disk.TotalSize.Returns(8);
        var files = Substitute.For<IFileSystem>();
        files.File.Exists("/proc/mounts").Returns(true);
        files
            .File.ReadLines("/proc/mounts")
            .Returns(
                [
                    "/dev/sda1 / ext4 rw,relatime 0 0",
                    "/dev/sda15 /boot/efi vfat rw,relatime,fmask=0077,dmask=0077,codepage=437 0 0", // what the computer starts from
                    "/dev/sdb1 /media/player/WII vfat rw,nosuid,nodev,relatime,uid=1000 0 0",
                    @"/dev/sdc1 /run/media/player/BIG\040SD exfat rw,nosuid,nodev,relatime,uid=1000 0 0",
                    "/dev/sdd1 /run/media/player/Backup ext4 rw,nosuid,nodev,relatime 0 0",
                    "/dev/sde1 /media/player/PULLED vfat rw,nosuid,nodev,relatime 0 0",
                    "/dev/sdf1 /mnt/sd vfat rw,relatime 0 0",
                ]
            );
        files.DriveInfo.New(Arg.Any<string>()).Returns(disk);
        files.DriveInfo.New("/media/player/PULLED").Returns(_ => throw new IOException("Input/output error"));

        var cards = new Fixture().SdCard(files, "linux").FindDrives();

        Assert.Equal(["/media/player/WII", "/run/media/player/BIG SD", "/mnt/sd"], cards.Select(card => card.RootPath));
        Assert.Equal(["WII", "BIG SD", "sd"], cards.Select(card => card.Name));
        Assert.Equal(["FAT32", "exFAT", "FAT32"], cards.Select(card => card.FormatName));
        Assert.Equal([true, false, true], cards.Select(card => card.IsFat32));
        Assert.All(cards, card => Assert.Equal((5, 8), (card.FreeBytes, card.TotalBytes)));
    }

    [Fact]
    public async Task SdCard_WhatATrackUpdateTookAwayGoesFromTheCardToo()
    {
        var fixture = new Fixture();
        fixture.Publish(("luminous-beta-142", "Luminous Redux v2 Beta 142.zip", Zip(Full(142))));
        Assert.True((await fixture.Distribution(Packs.Luminous).InstallAsync(new())).IsSuccess);
        fixture.Tracks.GetGoneFiles(Packs.Luminous).Returns(["Ghosts/Experts/1_150.rkg", "Tracks/9.szs"]);
        const string old = "/card/LumReduxBETA/Ghosts/Experts/1_150.rkg";
        const string own = "/card/LumReduxBETA/Ghosts/Experts/2_150.rkg";
        fixture.Write(old, "driven on the old track");
        fixture.Write(own, "another");
        var sd = fixture.SdCard();

        var plan = sd.Plan(Packs.Luminous, "/card", includeWads: false).Value;
        Assert.Equal(fixture.Fs.Path.GetFullPath(old), fixture.Fs.Path.GetFullPath(Assert.Single(plan.Outdated)));
        Assert.True((await sd.CopyAsync(plan, new())).IsSuccess);

        Assert.False(fixture.Fs.File.Exists(old));
        Assert.True(fixture.Fs.File.Exists(own));
    }

    [Theory]
    [InlineData("macos", false)]
    [InlineData("windows", true)]
    public async Task SdCard_CopyFromAMacLeavesNoSecondFiles(string system, bool companionStays)
    {
        var fixture = new Fixture();
        fixture.Publish(("luminous-beta-142", "Luminous Redux v2 Beta 142.zip", Zip(Full(142))));
        Assert.True((await fixture.Distribution(Packs.Luminous).InstallAsync(new())).IsSuccess);
        const string companion = "/card/Riivolution/._LuminousReduxBETA.xml";
        const string playersOwn = "/card/Riivolution/._other.xml";
        fixture.Write(companion, "attributes");
        fixture.Write(playersOwn, "attributes");
        var sd = fixture.SdCard(system: system);

        Assert.True((await sd.CopyAsync(sd.Plan(Packs.Luminous, "/card", includeWads: false).Value, new())).IsSuccess);

        Assert.Equal(companionStays, fixture.Fs.File.Exists(companion));
        Assert.True(fixture.Fs.File.Exists(playersOwn));
    }

    [MacTheory]
    [InlineData("MS-DOS FAT32", "FAT32")]
    [InlineData("ExFAT", "exFAT")]
    public async Task SdCard_RealCardIsFoundAndStaysClean(string format, string formatName)
    {
        var files = new RealFileSystem();
        var root = files.Directory.CreateTempSubdirectory("lcl-card-").FullName;
        var image = files.Path.Combine(root, "card.dmg");
        var name = $"LCL{Random.Shared.Next(10000, 99999)}";
        var card = $"/Volumes/{name}";
        var tools = new UnixProcessService();
        try
        {
            Assert.Equal(0, tools.Run("hdiutil", ["create", "-size", "64m", "-fs", format, "-volname", name, image], out _, out _).Value);
            Assert.Equal(0, tools.Run("hdiutil", ["attach", "-nobrowse", image], out _, out _).Value);
            var source = files.Path.Combine(root, "pack.xml");
            files.File.WriteAllText(source, "<wiidisc/>");
            var sd = new Fixture().SdCard(files, "macos");

            var drive = Assert.Single(sd.FindDrives(), drive => drive.RootPath == card);
            Assert.Equal(formatName, drive.FormatName);
            Assert.True(drive.FreeBytes > 0);
            var copy = new SdCopyFile("Riivolution/pack.xml", source, $"{card}/Riivolution/pack.xml", 10);
            Assert.True((await sd.CopyAsync(new([copy], 10, 0, []), new())).IsSuccess);

            Assert.Equal("<wiidisc/>", files.File.ReadAllText(copy.Destination));
            Assert.Equal([copy.Destination], files.Directory.GetFiles($"{card}/Riivolution"));
        }
        finally
        {
            tools.Run("hdiutil", ["detach", card, "-force"], out _, out _);
            files.Directory.Delete(root, recursive: true);
        }
    }

    #endregion

    #region Helpers

    private static (string Path, string Content) Version(int number, PackDefinition? pack = null) =>
        (
            $"{(pack ?? Packs.Luminous).PackFolderOf(number)}/Binaries/Version.txt",
            $"{number}\n{(pack?.Numbering?.First <= number ? $"v5.0.{number - pack.Numbering.First}" : $"{(pack ?? Packs.Luminous).BetaWord} {number}")}\n"
        );

    private static (string Path, string Content)[] Full(int number, params (string Path, string Content)[] extra) =>
        Full(number, Packs.Luminous, extra);

    private static (string Path, string Content)[] Full(int number, PackDefinition pack, params (string Path, string Content)[] extra)
    {
        var xml = pack.Id == PackId.Classic ? ClassicXml : LuminousXml;
        var launcher = pack.Id == PackId.Classic ? "CTGPClassicLauncher" : "LuminousLauncher";
        return
        [
            Version(number, pack),
            ($"{pack.PackFolderOf(number)}/Binaries/CodeR.pul", $"code {number}"),
            ($"Riivolution/{pack.XmlFileName}", xml),
            ($"apps/{launcher}/boot.dol", "launcher"),
            ($"{launcher}/Loader.pul", "loader"),
            ($"wad/{launcher}/Channel.wad", "channel"),
            .. extra,
        ];
    }

    private static byte[] Zip(params (string Path, string Content)[] files) => ZipOf(files);

    private static byte[] Zip((string Path, string Content)[] files, params (string Path, string Content)[] more) =>
        ZipOf([.. files, .. more]);

    private static byte[] Zip((string Path, string Content) first, params (string Path, string Content)[] more) => ZipOf([first, .. more]);

    private static byte[] ZipOf((string Path, string Content)[] files)
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var folder in files.Select(file => file.Path.Split('/')[0]).Distinct())
                archive.CreateEntry(folder + "/");
            foreach (var (path, content) in files)
            {
                using var writer = new StreamWriter(archive.CreateEntry(path).Open());
                writer.Write(content);
            }
        }
        return memory.ToArray();
    }

    private sealed class Fixture
    {
        public MockFileSystem Fs { get; } = new(options => options.SimulatingOperatingSystem(SimulationMode.Linux));
        public ISettingsManager Settings { get; } = Substitute.For<ISettingsManager>();
        public WhWzSetting<string> ActivePack { get; } = new("ActivePack", "luminous");
        public WhWzSetting<int> LuminousSave { get; } = new("LuminousSaveChoice", 1);
        public WhWzSetting<int> ClassicSave { get; } = new("ClassicSaveChoice", 1);
        public CustomDistributionPaths Paths { get; }
        public CustomDistributionSingletonService Distributions { get; }
        public IPackReleaseService Releases { get; } = Substitute.For<IPackReleaseService>();
        public IDownloadService DownloadService { get; } = Substitute.For<IDownloadService>();
        public List<string> Downloads { get; } = [];
        public string? ShaOverride { get; set; }
        private readonly Dictionary<string, byte[]> _hosted = [];

        public Fixture()
        {
            var location = Substitute.For<IApplicationDataLocation>();
            location.DirectoryPath.Returns("/data");
            Settings.ACTIVE_PACK.Returns(ActivePack);
            Settings.LUMINOUS_SAVE_CHOICE.Returns(LuminousSave);
            Settings.CLASSIC_SAVE_CHOICE.Returns(ClassicSave);
            Settings.Get(Arg.Any<Setting<string>>()).Returns(call => call.Arg<Setting<string>>().Get());
            Settings.Get(Arg.Any<Setting<int>>()).Returns(call => call.Arg<Setting<int>>().Get());
            Settings.PathsSetupCorrectly().Returns(true);
            Settings.CheckExtensionConfiguration().Returns(ExtensionConfigurationInfo.ExtensionFoundOrNotNeeded);
            Paths = new CustomDistributionPaths(location, Fs, Settings);
            DownloadService
                .DownloadAsync(
                    Arg.Any<string>(),
                    Arg.Any<string>(),
                    Arg.Any<bool>(),
                    Arg.Any<IProgress<DownloadProgress>?>(),
                    Arg.Any<CancellationToken>()
                )
                .Returns(call =>
                {
                    var url = call.ArgAt<string>(0);
                    var destination = call.ArgAt<string>(1);
                    Downloads.Add(url);
                    Fs.Directory.CreateDirectory(Fs.Path.GetDirectoryName(destination)!);
                    Fs.File.WriteAllBytes(destination, _hosted[url]);
                    return Task.FromResult(Ok(destination));
                });
            Distributions = new CustomDistributionSingletonService(
                Fs,
                NullLoggerFactory.Instance,
                Settings,
                DownloadService,
                Paths,
                Releases,
                Tracks
            );
        }

        /// <summary>A room server that never has any (the ones that do are in TrackUpdateTests).</summary>
        public ITrackUpdateService Tracks { get; } = NoTrackUpdates.Make();

        public PackDistribution Distribution(PackDefinition pack) => Distributions.Get(pack);

        public SdCardInstaller SdCard(IFileSystem? files = null, string system = "windows")
        {
            var environment = Substitute.For<IRuntimeEnvironment>();
            environment.IsWindows.Returns(system == "windows");
            environment.IsMacOS.Returns(system == "macos");
            environment.IsLinux.Returns(system == "linux");
            return new(files ?? Fs, Paths, Distributions, Tracks, environment, NullLogger<SdCardInstaller>.Instance);
        }

        /// <summary>What the releases repository holds from now on: (tag, asset name, zip bytes).</summary>
        public void Publish(params (string Tag, string Name, byte[] Zip)[] assets)
        {
            var json = assets
                .GroupBy(asset => asset.Tag)
                .Select(group => new GitHubReleaseJson
                {
                    TagName = group.Key,
                    Assets = group
                        .Select(asset =>
                        {
                            var url = $"https://example.test/{group.Key}/{asset.Name}";
                            _hosted[url] = asset.Zip;
                            var sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(asset.Zip));
                            return new GitHubAssetJson
                            {
                                Name = asset.Name.Replace(' ', '.'),
                                Size = asset.Zip.Length,
                                BrowserDownloadUrl = url,
                                Digest = "sha256:" + (ShaOverride ?? sha),
                            };
                        })
                        .ToList(),
                })
                .ToList();
            Releases
                .GetReleasesAsync(Arg.Any<PackDefinition>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
                .Returns(call => Task.FromResult(Ok(PackReleaseService.Select(call.Arg<PackDefinition>(), RecomputeDigests(json)))));
        }

        // A test that sets ShaOverride after publishing still gets its damaged checksum.
        private List<GitHubReleaseJson> RecomputeDigests(List<GitHubReleaseJson> json)
        {
            if (ShaOverride is null)
                return json;
            foreach (var asset in json.SelectMany(release => release.Assets!))
                asset.Digest = "sha256:" + ShaOverride;
            return json;
        }

        public void WriteXml(PackDefinition pack, string xml) =>
            Write($"/data/Packs/{(pack.Id == PackId.Classic ? "Classic" : "Luminous")}/Riivolution/{pack.XmlFileName}", xml);

        public void Write(string path, string content)
        {
            Fs.Directory.CreateDirectory(Fs.Path.GetDirectoryName(path)!);
            Fs.File.WriteAllText(path, content);
        }

        public string Read(string path) => Fs.File.ReadAllText(path);
    }

    #endregion
}
