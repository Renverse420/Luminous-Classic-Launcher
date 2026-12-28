using System.IO.Compression;
using System.Text;
using WheelWizard.CustomDistributions;
using WheelWizard.Native;
using WheelWizard.Test.Shared;

namespace WheelWizard.Test.Features.Native;

public class NativeTests
{
    // The shipped NTSC-J project file (WiiCompiled v0.9.12), its parts the launcher reads and writes.
    internal const string JapaneseProject = """
        schema_version: 1
        workspace_root: ../..

        project:
          id: mkwii-rmcj01
          display_name: Mario Kart Wii NTSC-J
          game_id: RMCJ01
          region: J

        inputs:
          dol:
            path: Assets/main.dol
            sha256: 1b9621ef7c5d97dada103e50e5389730e67f3c2545dda592edd4b5843655af91

          rel:
            path: Assets/StaticR.rel
            load_address: 0x8050FC60
            sha256: 88539012d357a1420724e51dc7e351192ce696da4b0045994895518a3fad6fae

        translation:
          entry_points:
            - 0x800060A4
          function_map:
            path: projects/mkwii-ntsc-j/MAP.txt

        # Code.pul carries a separate chunk for this region.
        profiles:
          retro-rewind:
            enabled: true
            requires_game_id: RMCJ01
            requires_dol_sha256: 1b9621ef7c5d97dada103e50e5389730e67f3c2545dda592edd4b5843655af91
            code_pul: PulsarPacks/completed/RetroRewind/RetroRewind6/Binaries/Code.pul
            mod_root: PulsarPacks/completed/RetroRewind/RetroRewind6
            region: J
            module_guest_base: 0x81800000
            module_link_base: 0x80398C60
            output: build/mods/retro_rewind_full_cpp
            enable_retro_wfc: true
            retro_wfc_payload: https://rwfc.net/api/wfc/payload?g=RMCJD00
            retro_wfc_legacy_bootstrap_hook: 0x800ED608
            riivolution:
              xml: xml/RetroRewind6.xml
              options:
                - section: Retro Rewind
                  option: Pack
                  choice: 1
        """;

    [Fact]
    public void Project_FactsAreRead()
    {
        Assert.Equal("1b9621ef7c5d97dada103e50e5389730e67f3c2545dda592edd4b5843655af91", NativeProject.DolSha256(JapaneseProject));
        Assert.Equal("J", NativeProject.Region(JapaneseProject));
        Assert.Equal("RMCJ01", NativeProject.GameId(JapaneseProject));
        Assert.Equal("0x800060A4", NativeProject.EntryPoint(JapaneseProject));
        Assert.Equal(0x800ED608u, NativeProject.LoginHook(JapaneseProject));
        Assert.Null(NativeProject.LoginHook(JapaneseProject.Replace("_legacy_bootstrap_hook", "_hook")));
        Assert.Equal(0x8050FC60u, NativeProject.StaticRAddress(JapaneseProject));
    }

    [Fact]
    public void Project_IsFoundByTheDiscsMainDol()
    {
        var projects = new[] { ("mkwii", JapaneseProject.Replace("1b9621ef", "80d18895")), ("mkwii-ntsc-j", JapaneseProject) };
        Assert.Equal(
            "mkwii-ntsc-j",
            NativeProject.FindProjectForDol(projects, "1B9621EF7C5D97DADA103E50E5389730E67F3C2545DDA592EDD4B5843655AF91")
        );
        Assert.Null(NativeProject.FindProjectForDol(projects, new string('0', 64)));
    }

    [Fact]
    public void PackProfiles_SwitchRetroRewindOff_AndCopyTheRegionsFacts()
    {
        var yaml = NativeProject.WithPackProfiles(
            JapaneseProject,
            [
                NativeProject.ProfileOf(Packs.Luminous, null, 1),
                NativeProject.ProfileOf(Packs.Classic, new PackXmlInfo("CTGP Classic v5", "CTGP Classic + Save To SD Options", []), 4),
            ],
            loginCode: false
        );

        Assert.Contains("  retro-rewind:\n    enabled: false", yaml.Replace("\r\n", "\n"));
        Assert.DoesNotContain(
            "enabled: true\n    requires_game_id: RMCJ01\n    requires_dol_sha256: 1b9621ef7c5d97dada103e50e5389730e67f3c2545dda592edd4b5843655af91\n    code_pul: PulsarPacks/completed",
            yaml.Replace("\r\n", "\n")
        );
        var luminous = Section(yaml, "  luminous:");
        Assert.Contains("    code_pul: PulsarPacks/luminous/CodeR.pul", luminous);
        Assert.Contains("    mod_root: PulsarPacks/luminous/LumReduxBETA", luminous);
        Assert.Contains("    region: J", luminous);
        Assert.Contains("    module_link_base: 0x80398C60", luminous);
        Assert.Contains("    requires_game_id: RMCJ01", luminous);
        Assert.Contains("    enable_retro_wfc: false", luminous);
        Assert.DoesNotContain("payload", luminous);
        Assert.Contains("      xml: ../Riivolution/LuminousReduxBETA.xml", luminous);
        Assert.Contains("        - section: Luminous Redux v2 BETA", luminous);
        Assert.Contains("          choice: 1", luminous);
        var classic = Section(yaml, "  classic:");
        Assert.Contains("      xml: ../Riivolution/ctgpclassic.xml", classic);
        // "+ " and spaces are fine in a plain scalar; ':' would not be
        Assert.Contains("          option: CTGP Classic + Save To SD Options", classic);
        Assert.Contains("          choice: 4", classic);
        // The file still reads the same way
        Assert.Equal("J", NativeProject.Region(yaml));
        Assert.Equal("0x800060A4", NativeProject.EntryPoint(yaml));
    }

    [Fact]
    public void PackProfiles_WithTheLoginCode_NameItsAddressAndTheHookItReplaces()
    {
        var yaml = NativeProject.WithPackProfiles(JapaneseProject, [NativeProject.ProfileOf(Packs.Luminous, null, 1)], loginCode: true);
        Assert.Contains(
            """
                enable_retro_wfc: true
                retro_wfc_payload: https://rwfc.net/api/wfc/payload?g=RMCJD00
                retro_wfc_legacy_bootstrap_hook: 0x800ED608
                riivolution:
            """.Replace("\r\n", "\n"),
            Section(yaml, "  luminous:")
        );
    }

    [Fact]
    public void PackProfiles_QuoteNamesYamlWouldMisread()
    {
        var yaml = NativeProject.WithPackProfiles(
            JapaneseProject,
            [new("luminous", "LumReduxBETA", "x.xml", "Pack: v2 # beta", "On", 1)],
            false
        );
        Assert.Contains("- section: \"Pack: v2 # beta\"", yaml);
    }

    private static string Section(string yaml, string head)
    {
        var text = yaml.Replace("\r\n", "\n");
        var start = text.IndexOf(head + "\n", StringComparison.Ordinal);
        Assert.True(start >= 0, head);
        var end = text.IndexOf("\n  ", start + head.Length + 1, StringComparison.Ordinal);
        while (end >= 0 && text.Length > end + 3 && text[end + 3] == ' ')
            end = text.IndexOf("\n  ", end + 1, StringComparison.Ordinal);
        return end < 0 ? text[start..] : text[start..end];
    }

    [Fact]
    public void AppendedZip_IsReadBehindTheProgram()
    {
        using var zipBytes = new MemoryStream();
        using (var zip = new ZipArchive(zipBytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var writer = new StreamWriter(zip.CreateEntry("Toolkit/nodtool.exe").Open()))
                writer.Write("tool");
            using (var writer = new StreamWriter(zip.CreateEntry("BuildWorkspace/projects/mkwii/recomp.yml").Open()))
                writer.Write("project");
        }
        var setup = new MemoryStream();
        setup.Write(Encoding.ASCII.GetBytes(new string('M', 12345)));
        setup.Write(zipBytes.ToArray());
        setup.Position = 0;

        Assert.Equal(12345, AppendedZip.FindZipStart(setup));
        using var archive = AppendedZip.Open(setup);
        Assert.Equal(["Toolkit/nodtool.exe", "BuildWorkspace/projects/mkwii/recomp.yml"], archive.Entries.Select(entry => entry.FullName));
        using var reader = new StreamReader(archive.GetEntry("BuildWorkspace/projects/mkwii/recomp.yml")!.Open());
        Assert.Equal("project", reader.ReadToEnd());
    }

    [Fact]
    public void AppendedZip_WiiCompiledsTrailer_GivesThePayload()
    {
        // WiiCompiled-Setup.exe: program, payload zip, then "MKWCPAY1" + offset + length
        using var zipBytes = new MemoryStream();
        using (var zip = new ZipArchive(zipBytes, ZipArchiveMode.Create, leaveOpen: true))
        using (var writer = new StreamWriter(zip.CreateEntry("Toolkit/Translator/Translator.Cli.exe").Open()))
            writer.Write("translator");
        var setup = new MemoryStream();
        setup.Write(Encoding.ASCII.GetBytes(new string('M', 777)));
        setup.Write(zipBytes.ToArray());
        setup.Write("MKWCPAY1"u8);
        setup.Write(BitConverter.GetBytes(777L));
        setup.Write(BitConverter.GetBytes(zipBytes.Length));
        setup.Position = 0;

        Assert.Equal((777L, zipBytes.Length), AppendedZip.FindZip(setup));
        using var archive = AppendedZip.Open(setup);
        using var reader = new StreamReader(archive.GetEntry("Toolkit/Translator/Translator.Cli.exe")!.Open());
        Assert.Equal("translator", reader.ReadToEnd());
    }

    [Fact]
    public void AppendedZip_NoZip_IsAnError()
    {
        using var file = new MemoryStream(Encoding.ASCII.GetBytes(new string('M', 500)));
        Assert.Throws<InvalidDataException>(() => AppendedZip.FindZipStart(file));
    }

    [WindowsFact]
    public void DiscFiles_AreFoundAgain_AfterTheDataFolderMoved()
    {
        Assert.Equal(
            @"F:\Launcher\Data\Native\Disc\data\DATA",
            NativeBuildService.MovedDataPath(@"E:\Launcher\Data\Native\Disc\data\DATA", @"F:\Launcher\Data\Native\Disc")
        );
        Assert.Equal(@"C:\Elsewhere", NativeBuildService.MovedDataPath(@"C:\Elsewhere", @"F:\Launcher\Data\Native\Disc"));
    }

    [Fact]
    public void Config_SetsThePaths_AndKeepsTheProgramsOwnSettings()
    {
        var first = NativeConfig.ForStart(null, @"C:\Native\Disc\data", @"C:\Native\NAND", @"C:\Packs\Luminous\LumReduxBETA");
        Assert.Equal(
            "[paths]\ndvd_root = \"C:/Native/Disc/data\"\nnand_root = \"C:/Native/NAND\"\noverlay_roots = [\"C:/Packs/Luminous/LumReduxBETA\"]\n",
            first
        );

        // The program saved its graphics settings and an old disc path; a rebuild changes only the three paths
        var saved =
            "[graphics]\nbackend = \"d3d12\"\n\n[paths]\ndvd_root = \"D:/old\"\nretro_rewind_root = \"\"\n\n[input]\nport0 = \"keyboard\"\n";
        var updated = NativeConfig.ForStart(saved, @"C:\Native\Disc\data", @"C:\Native\NAND", @"C:\Packs\Classic\ctgpclassicB");
        Assert.Equal(
            "[graphics]\nbackend = \"d3d12\"\n\n[paths]\ndvd_root = \"C:/Native/Disc/data\"\nnand_root = \"C:/Native/NAND\"\noverlay_roots = [\"C:/Packs/Classic/ctgpclassicB\"]\nretro_rewind_root = \"\"\n\n[input]\nport0 = \"keyboard\"\n",
            updated
        );
    }

    [Fact]
    public void Config_WithDlss_NamesNvidiasFiles_AndSwitchesItOnOnce()
    {
        static string Config(string? existing, string? dlss) =>
            NativeConfig.ForStart(existing, @"C:\Native\Disc\data", @"C:\Native\NAND", @"C:\Packs\Luminous\LumReduxBETA", dlss);

        var first = Config(null, @"C:\Native\DLSS\1.0");
        Assert.Equal(
            "[paths]\ndvd_root = \"C:/Native/Disc/data\"\nnand_root = \"C:/Native/NAND\"\noverlay_roots = [\"C:/Packs/Luminous/LumReduxBETA\"]\n"
                + "dlss_root = \"C:/Native/DLSS/1.0\"\n\n[video]\ndlss = \"quality\"\n",
            first
        );
        Assert.Equal(first, Config(first, @"C:\Native\DLSS\1.0"));

        // What the player picks in the game stays, whatever happens in the launcher
        var played = first.Replace("\"quality\"", "\"off\"\ndlss_generated_frames = 0") + "\n[audio]\nmuted = true\n";
        Assert.Equal(played.Replace("DLSS/1.0", "DLSS/2.0"), Config(played, @"C:\Native\DLSS\2.0"));
        var without = Config(played, null);
        Assert.Equal(played.Replace("dlss_root = \"C:/Native/DLSS/1.0\"\n", ""), without);
        Assert.Equal(played, Config(without, @"C:\Native\DLSS\1.0"));

        // The game's own settings were there before DLSS was
        var saved = Config(
            "[video]\nwindow_width = 1280\n# dlss = \"dlaa\"\n\n[controller]\ndlss = \"no setting of this one\"\n",
            @"C:\Native\DLSS\1.0"
        );
        Assert.Contains("\n[video]\ndlss = \"quality\"\nwindow_width = 1280\n# dlss = \"dlaa\"\n\n[controller]\n", saved);
        Assert.Single(saved.Split('\n'), "dlss = \"quality\"");
    }

    /// <summary>"Quality" would be fewer pixels than before for somebody who had set the game's resolution high.</summary>
    [Theory]
    [InlineData("resolution_multiplier = 1.0", "quality")]
    [InlineData("resolution_multiplier = 0.0", "quality")] // as large as the window
    [InlineData("resolution_multiplier = 3", "quality")]
    [InlineData("resolution_multiplier = 4.0", "dlaa")]
    [InlineData("resolution_multiplier = 8 # mine", "dlaa")]
    [InlineData("resolution_multiplier = \"high\"", "quality")]
    public void Config_WithDlss_StartsWithAllPixels_WhereTheResolutionWasHigh(string setting, string mode)
    {
        var text = NativeConfig.ForStart($"[video]\n{setting}\n", "C:/Disc", "C:/NAND", "C:/Pack", "C:/DLSS");
        Assert.EndsWith($"[video]\ndlss = \"{mode}\"\n{setting}\n", text);
    }

    /// <summary>Written by a person, in ways that the game doesn't use itself. With a section or a key made twice it couldn't read the file anymore.</summary>
    [Theory]
    [InlineData("[video] # mine\nvsync = true", "[video] # mine\ndlss = \"quality\"\nvsync = true")]
    [InlineData("[ \"video\" ]\nvsync = true", "[ \"video\" ]\ndlss = \"quality\"\nvsync = true")]
    [InlineData("[video]\n\"dlss\" = \"off\"", "[video]\n\"dlss\" = \"off\"")]
    public void Config_WithDlss_TakesHandWrittenSections(string written, string expected)
    {
        var paths = "[paths] # mine, too\n\"dvd_root\" = \"D:/old\"\n\n";
        var text = NativeConfig.ForStart(paths + written + "\n", "C:/Disc", "C:/NAND", "C:/Pack", "C:/DLSS");
        Assert.Equal(
            "[paths] # mine, too\ndvd_root = \"C:/Disc\"\nnand_root = \"C:/NAND\"\noverlay_roots = [\"C:/Pack\"]\ndlss_root = \"C:/DLSS\"\n\n"
                + expected
                + "\n",
            text
        );
    }

    [Theory]
    [InlineData("video.vsync = true\n\n[paths]\n")]
    [InlineData("video = { vsync = true }\n\n[paths]\n")]
    public void Config_WithDlss_LeavesTheChoiceToTheGame_WhereItCantAddTo(string written)
    {
        var text = NativeConfig.ForStart(written, "C:/Disc", "C:/NAND", "C:/Pack", "C:/DLSS");
        Assert.StartsWith(written, text);
        Assert.EndsWith("dlss_root = \"C:/DLSS\"\n", text);
    }

    [Theory]
    [InlineData(null, "[video]\nrate = 1\n")]
    [InlineData("[audio]\nmuted = true\n", "[audio]\nmuted = true\n\n[video]\nrate = 1\n")]
    [InlineData("[video]\nvsync = true\n[audio]\nrate = 48000\n", "[video]\nrate = 1\nvsync = true\n[audio]\nrate = 48000\n")]
    [InlineData("[ video ] # mine\r\n\"rate\" = 0  # off\r\nvsync = true\r\n", "[ video ] # mine\nrate = 1  # off\nvsync = true\n")]
    [InlineData("[video]\nrate = 0# off # or on\n", "[video]\nrate = 1# off # or on\n")]
    [InlineData("video.vsync = true\n", null)]
    public void Config_TakesASetting_AndNothingElseChanges(string? before, string? after)
    {
        Assert.Equal(after, NativeConfig.Write(before, "video", "rate", "1"));
        Assert.Equal(after is null ? null : "1", NativeConfig.Read(after, "video", "rate"));
    }

    [Fact]
    public void BuildFolder_IsOnlyUsedAgain_WithTheSameCompiler()
    {
        const string compiler = "C:/Launcher/Native/WiiCompiled/v0.9.12/Toolkit/llvm-mingw/bin/x86_64-w64-mingw32-clang++.exe";
        var cache = Path.GetTempFileName();
        try
        {
            File.WriteAllText(
                cache,
                $"CMAKE_BUILD_TYPE:STRING=Release\nCMAKE_CXX_COMPILER:UNINITIALIZED={compiler}\nCMAKE_AR:FILEPATH=ar\n"
            );
            Assert.True(NativeBuildService.IsBuiltWith(cache, compiler));
            Assert.False(NativeBuildService.IsBuiltWith(cache, compiler.Replace("C:/Launcher", "D:/Games/Launcher"))); // moved
            Assert.False(NativeBuildService.IsBuiltWith(cache, compiler.Replace("v0.9.12", "v0.9.13")));
            File.WriteAllText(cache, "");
            Assert.False(NativeBuildService.IsBuiltWith(cache, compiler)); // cut off while it was written
        }
        finally
        {
            File.Delete(cache);
        }
        Assert.True(NativeBuildService.IsBuiltWith(cache, compiler)); // nothing built yet
    }

    [Fact]
    public void BuildFolder_KnowsWhereItWasMade()
    {
        // A Mac's compiler stays where it is when the launcher's folder moves (the portable mode), so the compiler's place says nothing there
        var build = Directory.CreateTempSubdirectory("native-build-").FullName;
        try
        {
            Assert.Null(NativeBuildService.MadeAt(build)); // nothing built yet
            File.WriteAllText(
                Path.Combine(build, "CMakeCache.txt"),
                "CMAKE_BUILD_TYPE:STRING=Release\n//This is the directory\nCMAKE_CACHEFILE_DIR:INTERNAL=/Users/me/Library/L/Native/Build/classic\n"
            );
            Assert.Equal("/Users/me/Library/L/Native/Build/classic", NativeBuildService.MadeAt(build)); // built by launcher 1.4.0 or older
            File.WriteAllText(Path.Combine(build, NativeBuildService.BuildPlaceFile), "/Users/me/Games/L/Native/Build/classic");
            Assert.Equal("/Users/me/Games/L/Native/Build/classic", NativeBuildService.MadeAt(build));
        }
        finally
        {
            Directory.Delete(build, recursive: true);
        }
    }

    [Fact]
    public void Miis_ComeFromDolphinsNand_WithoutTouchingIt()
    {
        var root = Directory.CreateTempSubdirectory("native-miis-").FullName;
        try
        {
            var dolphin = Path.Combine(root, "Wii");
            var nand = Path.Combine(root, "NAND");
            NativeBuildService.CopyMiis(dolphin, nand); // Dolphin without Miis
            Assert.False(Directory.Exists(nand));

            var source = Path.Combine(dolphin, "shared2", "menu", "FaceLib", "RFL_DB.dat");
            var target = Path.Combine(nand, "shared2", "menu", "FaceLib", "RFL_DB.dat");
            Directory.CreateDirectory(Path.GetDirectoryName(source)!);
            File.WriteAllText(source, "my Miis");
            NativeBuildService.CopyMiis(dolphin, nand);
            Assert.Equal("my Miis", File.ReadAllText(target));

            File.WriteAllText(source, "one more Mii");
            NativeBuildService.CopyMiis(dolphin, nand);
            Assert.Equal("one more Mii", File.ReadAllText(target));
            Assert.Equal("one more Mii", File.ReadAllText(source));
            NativeBuildService.CopyMiis("", nand); // no Dolphin set up
            Assert.Equal("one more Mii", File.ReadAllText(target));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
