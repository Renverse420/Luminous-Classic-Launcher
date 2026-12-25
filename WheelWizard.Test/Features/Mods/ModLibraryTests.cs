using Microsoft.Extensions.Logging.Abstractions;
using Testably.Abstractions.Testing;
using WheelWizard.ApplicationData;
using WheelWizard.Mods;

namespace WheelWizard.Test.Features.Mods;

public class ModLibraryTests
{
    [Fact]
    public void Mods_KeepTheirOrderAndState_OverARestart()
    {
        var fixture = new ModFixture();
        var changes = 0;
        fixture.Library.Changed += (_, _) => changes++;
        InstalledMod first = ModFixture.Mod("first"),
            second = ModFixture.Mod("second"),
            third = ModFixture.Mod("third");
        foreach (var mod in new[] { first, second, third })
            Assert.True(fixture.Library.Add(mod).IsSuccess);
        // What came last is on top.
        Assert.Equal(["third", "second", "first"], fixture.Library.Mods.Select(mod => mod.Id));

        fixture.Library.Move(first, -1);
        fixture.Library.Move(third, 9);
        fixture.Library.Change(first.Id, mod => mod with { OnFor = ["classic"] });

        var restarted = fixture.Restart();
        Assert.Equal(["first", "second", "third"], restarted.Mods.Select(mod => mod.Id));
        Assert.Equal(["classic"], restarted.Mods[0].OnFor);
        Assert.Equal(first.Parts[0].Files, restarted.Mods[0].Parts[0].Files);
        Assert.Equal(6, changes);
    }

    [Fact]
    public void Remove_DeletesOnlyThatModsFiles()
    {
        var fixture = new ModFixture();
        InstalledMod gone = fixture.AddMod("gone", "la_bike-fk.szs"),
            stays = fixture.AddMod("stays", "la_kart-fk.szs");

        Assert.True(fixture.Library.Remove(gone).IsSuccess);

        Assert.False(fixture.Files.Directory.Exists(fixture.Library.GetFolderPath(gone)));
        Assert.True(fixture.Files.File.Exists($"{fixture.Library.GetFolderPath(stays)}/1/la_kart-fk.szs"));
        Assert.Equal(["stays"], fixture.Restart().Mods.Select(mod => mod.Id));
    }

    [Fact]
    public void UnreadableList_IsNeverOverwritten()
    {
        var fixture = new ModFixture();
        fixture.AddMod("mod", "la_bike-fk.szs");
        var list = $"{fixture.Library.FolderPath}/mods.json";
        fixture.Files.File.WriteAllText(list, "[ { \"Id\": ");

        var restarted = fixture.Restart();

        Assert.True(restarted.IsUnreadable);
        Assert.Empty(restarted.Mods);
        Assert.True(restarted.Add(ModFixture.Mod("another")).IsFailure);
        Assert.Equal("[ { \"Id\": ", fixture.Files.File.ReadAllText(list));
    }
}
