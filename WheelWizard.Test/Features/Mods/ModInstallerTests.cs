using System.IO.Compression;
using Microsoft.Extensions.Logging.Abstractions;
using WheelWizard.Mods;

namespace WheelWizard.Test.Features.Mods;

public class ModInstallerTests
{
    [Fact]
    public async Task Archive_BringsOnlyFilesForTheGame()
    {
        var fixture = new ModFixture();
        var archive = Zip(
            fixture,
            ("Funky/Karts/la_bike-fk.szs", "bike"),
            ("Funky/Alt/LA_BIKE-FK.szs", "other bike"),
            ("Funky/Driver/fk.brres", "model"),
            ("Funky/setup.exe", "no"),
            // Leads out of the folder in a careless program.
            ("../../../escaped/la_kart-fk.szs", "kart")
        );

        var mod = (await Installer(fixture).UnpackAsync(archive, new("Funky", "Somebody", "1.2", 77))).Value;

        Assert.Equal(("Funky", "Somebody", "1.2", 77, 1), (mod.Name, mod.Author, mod.Version, mod.GameBananaId, mod.Unused));
        Assert.True(mod.HasVersions);
        Assert.Equal([true, false, true], mod.Parts.Select(part => part.Chosen));
        var folder = fixture.Library.GetFolderPath(mod);
        Assert.Equal(
            ["1/la_bike-fk.szs", "2/la_bike-fk.szs", "3/la_kart-fk.szs"],
            fixture.Files.Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Select(file => file[(folder.Length + 1)..]).Order()
        );
        Assert.Equal("other bike", fixture.Files.File.ReadAllText($"{folder}/2/la_bike-fk.szs"));
        Assert.False(fixture.Files.Directory.Exists("/escaped"));
        // The player may still have to choose a version.
        Assert.Empty(fixture.Library.Mods);
    }

    [Theory]
    [InlineData("Mod/fk.brres", "the game has none with these names")]
    [InlineData("Course/100.szs", "only has tracks")]
    [InlineData("Course/castle_course.szs", "only has tracks")]
    [InlineData("Mod/more.zip", "other archives")]
    [InlineData("readme.txt", "nothing")]
    public async Task ArchiveWithoutUse_SaysWhy(string name, string reason)
    {
        var fixture = new ModFixture();

        var result = await Installer(fixture).UnpackAsync(Zip(fixture, (name, "x")), new("Mod"));

        Assert.True(result.IsFailure);
        Assert.Contains(reason, result.Error.Message);
        Assert.Empty(fixture.Files.Directory.GetDirectories(fixture.Library.FolderPath));
    }

    [Fact]
    public async Task ArchiveWithTooManyFolders_IsNotUnpacked()
    {
        var fixture = new ModFixture();
        var archive = Zip(
            fixture,
            [.. from folder in Enumerable.Range(0, ModContent.MaxParts + 1) select ($"{folder}/la_bike-fk.szs", "x")]
        );

        var result = await Installer(fixture).UnpackAsync(archive, new("Mod"));

        Assert.Contains("far more files or folders", result.Error!.Message);
        Assert.Empty(fixture.Files.Directory.GetDirectories(fixture.Library.FolderPath));
    }

    [Fact]
    public async Task BrokenArchive_LeavesNothingBehind()
    {
        var fixture = new ModFixture();
        fixture.Write("/downloads/mod.zip", "this is no archive");

        Assert.True((await Installer(fixture).UnpackAsync("/downloads/mod.zip", new("Mod"))).IsFailure);
        Assert.Empty(fixture.Files.Directory.GetDirectories(fixture.Library.FolderPath));
    }

    [Fact]
    public async Task FoldersAndSingleFiles_WorkToo()
    {
        var fixture = new ModFixture();
        fixture.Write("/downloads/My mod/strm/n_Circuit32_n.brstm", "music");
        fixture.Write("/downloads/Title.szs", "title");
        fixture.Write($"{fixture.Library.FolderPath}/.interrupted/1/la_bike-fk.szs", "left over");

        var installer = Installer(fixture);
        var folder = (await installer.UnpackAsync("/downloads/My mod", new("My mod"))).Value;
        var file = (await installer.UnpackAsync("/downloads/Title.szs", new("Title"))).Value;

        Assert.Equal(["n_Circuit32_n.brstm"], folder.ChosenFiles);
        Assert.Equal("title", fixture.Files.File.ReadAllText($"{fixture.Library.GetFolderPath(file)}/1/Title.szs"));
        Assert.True(fixture.Files.File.Exists("/downloads/Title.szs"));
        Assert.False(fixture.Files.Directory.Exists($"{fixture.Library.FolderPath}/.interrupted"));
    }

    [Fact]
    public async Task Cancelled_LeavesNothingBehind()
    {
        var fixture = new ModFixture();
        using var cancel = new CancellationTokenSource();
        var archive = Zip(fixture, ("la_bike-fk.szs", "bike"), ("la_kart-fk.szs", "kart"));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Installer(fixture).UnpackAsync(archive, new("Mod"), new Now(_ => cancel.Cancel()), cancel.Token)
        );
        Assert.Empty(fixture.Files.Directory.GetDirectories(fixture.Library.FolderPath));
    }

    private static ModInstaller Installer(ModFixture fixture) =>
        new(fixture.Library, fixture.Files, TimeProvider.System, NullLogger<ModInstaller>.Instance);

    private static string Zip(ModFixture fixture, params (string Name, string Content)[] entries)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, content) in entries)
                using (var writer = new StreamWriter(zip.CreateEntry(name).Open()))
                    writer.Write(content);
        fixture.Files.Directory.CreateDirectory("/downloads");
        fixture.Files.File.WriteAllBytes("/downloads/mod.zip", memory.ToArray());
        return "/downloads/mod.zip";
    }

    private sealed class Now(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }
}
