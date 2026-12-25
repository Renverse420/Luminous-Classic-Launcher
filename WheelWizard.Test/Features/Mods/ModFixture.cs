using Microsoft.Extensions.Logging.Abstractions;
using Testably.Abstractions.Testing;
using WheelWizard.ApplicationData;
using WheelWizard.CustomDistributions;
using WheelWizard.Mods;

namespace WheelWizard.Test.Features.Mods;

internal sealed class ModFixture
{
    public const string MyStuff = "/data/Packs/Luminous/My Stuff";
    private readonly IApplicationDataLocation _location = Substitute.For<IApplicationDataLocation>();

    public MockFileSystem Files { get; } = new(options => options.SimulatingOperatingSystem(SimulationMode.Linux));
    public ICustomDistributionPaths Paths { get; } = Substitute.For<ICustomDistributionPaths>();
    public ModLibrary Library { get; private set; }
    public ModPlacer Placer { get; private set; }

    public ModFixture()
    {
        _location.DirectoryPath.Returns("/data");
        Paths.ReadVersion(Arg.Any<PackDefinition>()).Returns(new PackVersion(152, "Beta 152"));
        Paths.GetMyStuffFolderPath(Packs.Luminous).Returns(MyStuff);
        Paths.GetMyStuffFolderPath(Packs.Classic).Returns("/data/Packs/Classic/My Stuff");
        Files.Directory.CreateDirectory(MyStuff);
        Library = Restart();
        Placer = new(Library, Paths, Files, NullLogger<ModPlacer>.Instance);
    }

    public ModLibrary Restart()
    {
        Library = new(_location, Files, NullLogger<ModLibrary>.Instance);
        Placer = new(Library, Paths, Files, NullLogger<ModPlacer>.Instance);
        return Library;
    }

    public static InstalledMod Mod(string id, params string[] files) =>
        new()
        {
            Id = id,
            Name = id,
            Parts = [new("1", "Karts", true, files.Length > 0 ? files : ["la_bike-fk.szs"])],
        };

    /// <summary>On the list, on for Luminous, and with files that say whose they are.</summary>
    public InstalledMod AddMod(string id, params string[] files)
    {
        var mod = Mod(id, files) with { OnFor = ["luminous"] };
        foreach (var file in files)
            Write($"{Library.GetFolderPath(mod)}/1/{file}", id);
        Assert.True(Library.Add(mod).IsSuccess);
        return mod;
    }

    public void Write(string path, string content)
    {
        Files.Directory.CreateDirectory(Files.Path.GetDirectoryName(path)!);
        Files.File.WriteAllText(path, content);
    }

    public void Place() => Assert.True(Placer.Place(Packs.Luminous).IsSuccess);

    /// <summary>What is in My Stuff: "name=content", in order.</summary>
    public string[] InMyStuff =>
        [
            .. Files
                .Directory.GetFiles(MyStuff)
                .Select(file => $"{Files.Path.GetFileName(file)}={Files.File.ReadAllText(file)}")
                .Order(StringComparer.Ordinal),
        ];
}
