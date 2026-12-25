using WheelWizard.Mods;

namespace WheelWizard.Test.Features.Mods;

public class ModContentTests
{
    [Theory]
    [InlineData("la_bike-fk.szs", GameFileKind.Karts)]
    [InlineData("LA_BIKE-FK.SZS", GameFileKind.Karts)]
    [InlineData("Driver.szs", GameFileKind.Karts)]
    [InlineData("castle_course.szs", GameFileKind.Tracks)]
    [InlineData("MenuSingle_E.szs", GameFileKind.Menus)]
    [InlineData("n_Circuit32_n.brstm", GameFileKind.Music)]
    [InlineData("revo_kart.brsar", GameFileKind.Sounds)]
    [InlineData("Common.szs", GameFileKind.Items)]
    public void GameFiles_KnowWhatTheGameHas(string name, GameFileKind kind) => Assert.Equal(kind, GameFiles.Find(name)?.Kind);

    [Theory]
    // There are two of them: one file in the place of both crashes the award ceremony.
    [InlineData("Award.szs")]
    // The game's own code
    [InlineData("StaticR.rel")]
    [InlineData("main.dol")]
    [InlineData("100.szs")]
    [InlineData("fk.brres")]
    public void GameFiles_LeaveOutWhatMyStuffMustNotReplace(string name) => Assert.Null(GameFiles.Find(name));

    [Fact]
    public void Content_TellsUsefulFilesFromTheRest()
    {
        var content = ModContent.Read(
            [
                "Mod/Kart/la_bike-fk.szs",
                @"Mod\Kart\la_kart-fk.szs",
                "Mod/Driver/fk.brres", // a single model: only Retro Rewind's Patches use it
                "Mod/For Retro Rewind/st_donkey_32x32.tpl.Race", // the same, with the archive's name behind it
                "Mod/Course/100.szs",
                "Mod/Course/99_1.szs",
                "Mod/Course/castle_course.szs", // the packs have no tracks of the game's own
                "Mod/Course/block_battle_d.szs",
                "Mod/readme.txt",
                "Mod/preview.png",
                "Mod/tool.exe",
                "__MACOSX/Mod/Kart/._la_bike-fk.szs",
                "__MACOSX/Mod/Kart/la_bike-fk.szs",
            ]
        );

        var part = Assert.Single(content.Parts);
        Assert.Equal("Mod/Kart", part.Path);
        Assert.Equal(["la_bike-fk.szs", "la_kart-fk.szs"], part.Files.Select(file => file.Game.Name));
        Assert.Equal(2, content.Unused);
        Assert.Equal(4, content.Tracks);
        Assert.False(content.HasVersions);
    }

    [Fact]
    public void ManyFolders_TakeNoLongerThanTheirNumber()
    {
        // The window shows this while a player looks at a mod: with the square of the number it stood still for minutes.
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var content = ModContent.Read(from folder in Enumerable.Range(0, 50_000) select $"Mod/Karts/{folder}/la_bike-fk.szs");

        Assert.Single(content.Suggest());
        Assert.Equal("49999", content.NameOf(content.Parts[^1]));
        Assert.True(content.IsTooLarge);
        Assert.InRange(clock.Elapsed.TotalSeconds, 0, 5);
    }

    [Fact]
    public void Versions_AreFound_AndTheMainOneIsSuggested()
    {
        var content = ModContent.Read(
            [
                "NetPal/Construct/Karts/sa_bike-blg.szs",
                "NetPal/Construct/Karts/sa_kart-blg.szs",
                "NetPal/Assembled/sa_bike-blg.szs",
                "NetPal/Assembled/sa_kart-blg.szs",
                "NetPal/Assembled/Driver.szs",
                "NetPal/Music/n_Circuit32_n.brstm",
            ]
        );

        Assert.True(content.HasVersions);
        Assert.Equal(["Construct / Karts", "Assembled", "Music"], content.Parts.Select(content.NameOf));
        Assert.Equal(["NetPal/Assembled", "NetPal/Music"], content.Suggest().Select(part => part.Path));
    }

    [Fact]
    public void Versions_OfEqualRank_SuggestOneOfEach()
    {
        var content = ModContent.Read(
            from who in new[] { "Baby Daisy", "Baby Luigi" }
            from place in new[] { "Seat", "Sides", "Speedometer" }
            select $"SZS Only/{who}/{place}/{(who == "Baby Daisy" ? "sa_bike-bds" : "sa_bike-blg")}.szs"
        );

        Assert.Equal(6, content.Parts.Count);
        Assert.Equal(["SZS Only/Baby Daisy/Seat", "SZS Only/Baby Luigi/Seat"], content.Suggest().Select(part => part.Path));
    }

    [Fact]
    public void Extras_StayOff_UnlessThereIsNothingElse()
    {
        var content = ModContent.Read(
            [
                "Taiki/For Retro Rewind/la_bike-rs.szs",
                "Taiki/For Retro Rewind/la_kart-rs.szs",
                "Taiki/Karts/la_bike-rs.szs",
                "Taiki/Optional/Title.szs",
            ]
        );
        Assert.Equal(["Taiki/Karts"], content.Suggest().Select(part => part.Path));

        var extra = ModContent.Read(["Mod/Alt/la_bike-rs.szs", "Mod/Optional/Title.szs"]);
        Assert.Equal(2, extra.Suggest().Count);
        // "Extra" is the whole mod's name here, not one of its folders.
        Assert.Single(ModContent.Read(["Extra Karts/Red/la_bike-rs.szs", "Extra Karts/Blue/la_bike-rs.szs"]).Suggest());
    }

    [Fact]
    public void FileWithoutAFolder_HasAName()
    {
        var content = ModContent.Read(["Title.szs"]);

        Assert.Equal("Main folder", content.NameOf(content.Parts[0]));
    }
}
