using WheelWizard.CustomDistributions;
using WheelWizard.Mods;

namespace WheelWizard.Test.Features.Mods;

public class ModPlacerTests
{
    [Fact]
    public void Mods_ComeAndGo_AndTheUpperOneWins()
    {
        var fixture = new ModFixture();
        var lower = fixture.AddMod("lower", "la_bike-fk.szs", "la_kart-fk.szs");
        var upper = fixture.AddMod("upper", "la_bike-fk.szs");

        fixture.Place();
        Assert.Equal(["la_bike-fk.szs=upper", "la_kart-fk.szs=lower"], fixture.InMyStuff);
        var plan = fixture.Placer.GetPlan(Packs.Luminous);
        Assert.Equal("upper", Assert.Single(plan.Covered["lower"]).By.Id);
        Assert.False(plan.Covered.ContainsKey("upper"));

        fixture.Library.Move(lower, -1);
        fixture.Place();
        Assert.Equal(["la_bike-fk.szs=lower", "la_kart-fk.szs=lower"], fixture.InMyStuff);

        fixture.Library.Change(lower with { OnFor = ["classic"] });
        fixture.Place();
        Assert.Equal(["la_bike-fk.szs=upper"], fixture.InMyStuff);

        fixture.Library.Remove(upper);
        fixture.Place();
        Assert.Empty(fixture.InMyStuff);
    }

    [Fact]
    public void Languages_AModHasNothingFor_GetItsEnglishOne()
    {
        var fixture = new ModFixture();
        fixture.Write($"{ModFixture.MyStuff}/Race_G.szs", "mine");
        fixture.AddMod("lower", "Race_J.szs", "Race.szs");
        var hud = fixture.AddMod("hud", "Race_U.szs", "Race_Q.szs");

        fixture.Place();
        Assert.Equal(
            ["E=hud", "F=hud", "G=mine", "I=hud", "J=hud", "M=hud", "Q=hud", "S=hud", "U=hud"],
            fixture.InMyStuff.Where(file => file.StartsWith("Race_")).Select(file => file.Replace("Race_", "").Replace(".szs", ""))
        );
        Assert.Contains("Race.szs=lower", fixture.InMyStuff);
        var plan = fixture.Placer.GetPlan(Packs.Luminous);
        Assert.True(plan.FillsInLanguages(hud));
        Assert.Equal("Race_J.szs", Assert.Single(plan.Covered["lower"]).Name);
        Assert.False(plan.Covered.ContainsKey("hud"));

        fixture.Library.Remove(hud);
        fixture.Place();
        Assert.Equal(["Race.szs=lower", "Race_G.szs=mine", "Race_J.szs=lower"], fixture.InMyStuff);
    }

    [Theory]
    // Every language of the game's four discs, except for the Korean one
    [InlineData(
        "Title_U.szs",
        "Title_E.szs Title_M.szs Title_Q.szs Title_F.szs Title_G.szs Title_I.szs Title_S.szs Title_J.szs < Title_U.szs"
    )]
    [InlineData(
        "Common_E.szs Common_U.szs Common_J.szs Common_F.szs Common_G.szs Common_I.szs Common_S.szs Common_M.szs",
        "Common_Q.szs < Common_U.szs"
    )]
    // Japanese and Korean ones stand in for nothing, and neither does what only looks like a language.
    [InlineData("Race_J.szs", "")]
    [InlineData("Race_K.szs Race_R.szs", "")]
    [InlineData("ma_bike-ds_4.szs castle_course_d.szs Race.szs n_Circuit32_n.brstm", "")]
    public void Languages_AreFilledIn(string brought, string expected)
    {
        var filled = MenuLanguages.FillIn(brought.Split(' ')).ToList();

        Assert.Equal(
            expected,
            filled.Count == 0
                ? ""
                : $"{string.Join(' ', filled.Select(one => one.Name))} < {filled.Select(one => one.Source).Distinct().Single()}"
        );
    }

    [Fact]
    public void PlayersOwnFiles_AreNeverTouched()
    {
        var fixture = new ModFixture();
        fixture.Write($"{ModFixture.MyStuff}/la_bike-fk.szs", "mine");
        fixture.Write($"{ModFixture.MyStuff}/Title.szs", "mine too");
        var mod = fixture.AddMod("mod", "la_bike-fk.szs", "la_kart-fk.szs");

        fixture.Place();
        Assert.Equal(["Title.szs=mine too", "la_bike-fk.szs=mine", "la_kart-fk.szs=mod"], fixture.InMyStuff);
        Assert.Equal(1, fixture.Placer.GetPlan(Packs.Luminous).CountOwn(mod));

        // Now they put their own in the place of the mod's.
        fixture.Write($"{ModFixture.MyStuff}/la_kart-fk.szs", "mine as well");
        fixture.Place();
        fixture.Library.Remove(mod);
        fixture.Place();
        Assert.Equal(["Title.szs=mine too", "la_bike-fk.szs=mine", "la_kart-fk.szs=mine as well"], fixture.InMyStuff);
    }

    [Fact]
    public void FileOfAMod_StaysTheMods_WhenOnlyItsTimeChanges()
    {
        // As after moving the launcher's folder to another drive.
        var fixture = new ModFixture();
        var mod = fixture.AddMod("mod", "la_bike-fk.szs");
        fixture.Place();
        fixture.Files.File.SetLastWriteTimeUtc($"{ModFixture.MyStuff}/la_bike-fk.szs", new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        fixture.Restart();

        fixture.Library.Remove(mod);
        fixture.Place();

        Assert.Empty(fixture.InMyStuff);
    }

    [Fact]
    public void InterruptedPlacing_IsFinishedTheNextTime()
    {
        var fixture = new ModFixture();
        fixture.AddMod("mod", "la_bike-fk.szs", "la_kart-fk.szs");
        fixture.Place();
        // As if it had ended after the notes, with one file missing and one half copied.
        fixture.Files.File.Delete($"{ModFixture.MyStuff}/la_bike-fk.szs");
        fixture.Write($"{ModFixture.MyStuff}/la_bike-fk.szs.mod-new", "mo");
        fixture.Restart();

        fixture.Place();
        Assert.Equal(["la_bike-fk.szs=mod", "la_kart-fk.szs=mod"], fixture.InMyStuff);
    }

    [Fact]
    public void AnotherVersion_TakesThePlace()
    {
        var fixture = new ModFixture();
        var mod = fixture.AddMod("mod", "la_bike-fk.szs");
        fixture.Write($"{fixture.Library.GetFolderPath(mod)}/2/la_bike-fk.szs", "red");
        fixture.Place();

        mod = mod with { Parts = [mod.Parts[0] with { Chosen = false }, new("2", "Red", true, ["la_bike-fk.szs"])] };
        fixture.Library.Change(mod);
        fixture.Place();

        Assert.True(mod.HasVersions);
        Assert.Equal(["la_bike-fk.szs=red"], fixture.InMyStuff);
    }

    [Fact]
    public void WithoutThePackOrTheList_NothingHappens()
    {
        var fixture = new ModFixture();
        fixture.AddMod("mod", "la_bike-fk.szs");
        fixture.Paths.ReadVersion(Packs.Luminous).Returns((PackVersion?)null);
        fixture.Place();
        Assert.Empty(fixture.InMyStuff);

        fixture.Paths.ReadVersion(Packs.Luminous).Returns(new PackVersion(152, "Beta 152"));
        fixture.Place();
        fixture.Write($"{fixture.Library.FolderPath}/mods.json", "broken");
        fixture.Restart();
        fixture.Place();
        Assert.Equal(["la_bike-fk.szs=mod"], fixture.InMyStuff);
    }

    [Fact]
    public void SecondPlacing_CopiesNothing()
    {
        var fixture = new ModFixture();
        fixture.AddMod("mod", "la_bike-fk.szs");
        fixture.Place();
        var notes = $"{fixture.Library.FolderPath}/luminous.placed.json";
        fixture.Files.File.SetLastWriteTimeUtc(notes, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        fixture.Place();

        Assert.Equal(2020, fixture.Files.File.GetLastWriteTimeUtc(notes).Year);
    }
}
