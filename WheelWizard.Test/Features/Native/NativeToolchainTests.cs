using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;
using WheelWizard.CustomDistributions;
using WheelWizard.Native;
using WheelWizard.Test.Shared;

namespace WheelWizard.Test.Features.Native;

public class NativeToolchainTests
{
    private const string Script =
        "#!/bin/bash\n# the marker's name in a line: __WIICOMPILED_PAYLOAD__ $/\nexec setup\n__WIICOMPILED_PAYLOAD__\n";

    // WiiCompiled-Setup-macos.run: a script, its marker line, then a gzipped tar
    private static string MacSetup(string folder, params (string Name, string? Text)[] entries)
    {
        var setup = Path.Combine(folder, "setup.run");
        using var file = File.Create(setup);
        file.Write(Encoding.ASCII.GetBytes(Script));
        using var zipped = new GZipStream(file, CompressionLevel.Fastest);
        using var tar = new TarWriter(zipped);
        foreach (var (name, text) in entries)
        {
            var entry = new PaxTarEntry(text is null ? TarEntryType.Directory : TarEntryType.RegularFile, name)
            {
                Mode = (UnixFileMode)Convert.ToInt32("755", 8),
            };
            if (text != null)
                entry.DataStream = new MemoryStream(Encoding.UTF8.GetBytes(text));
            tar.WriteEntry(entry);
        }
        return setup;
    }

    private static void InFolder(Action<string> test)
    {
        var root = Directory.CreateTempSubdirectory("native-toolchain-").FullName;
        try
        {
            test(root);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void MacSetup_ThePayloadStartsAfterTheMarkerLine()
    {
        using var setup = new MemoryStream(Encoding.ASCII.GetBytes(Script + "payload"));
        Assert.Equal(Script.Length, MacNativeToolchain.FindPayload(setup));
        using var other = new MemoryStream(Encoding.ASCII.GetBytes("#!/bin/bash\nexit 0\n"));
        Assert.Throws<InvalidDataException>(() => MacNativeToolchain.FindPayload(other));
    }

    [Theory]
    [InlineData(Architecture.Arm64, "arm64")]
    [InlineData(Architecture.X64, "x86_64")]
    public void MacSetup_GivesThisMacsToolsAndTheWorkspace(Architecture architecture, string folder) =>
        InFolder(root =>
        {
            var setup = MacSetup(
                root,
                ("./", null),
                ("./setup.command", "not wanted"),
                ("./tools/cmake/bin/cmake", "cmake"),
                ("./tools/arm64/ninja", "arm64"),
                ("./tools/x86_64/ninja", "x86_64"),
                ("./workspace/projects/", null),
                ("./workspace/projects/mkwii/recomp.yml", "project")
            );
            var toolchain = new MacNativeToolchain(architecture);
            var unpacked = Path.Combine(root, "unpacked");
            var progress = new List<int>();
            toolchain.Unpack(setup, unpacked, progress.Add, CancellationToken.None);

            Assert.Equal(["tools", "workspace"], Directory.GetFileSystemEntries(unpacked).Select(Path.GetFileName).Order());
            var tools = Path.Combine(unpacked, toolchain.ToolkitFolder);
            Assert.Equal(["cmake", folder], new[] { "cmake", folder }.Where(name => Directory.Exists(Path.Combine(tools, name))));
            Assert.Equal(2, Directory.GetDirectories(tools).Length);
            Assert.Equal(folder, File.ReadAllText(Path.Combine(tools, folder, "ninja")));
            Assert.Equal("cmake", File.ReadAllText(toolchain.CMake(tools)));
            Assert.StartsWith(Path.Combine(tools, folder), toolchain.Translator(tools));
            Assert.Equal("project", File.ReadAllText(Path.Combine(unpacked, toolchain.WorkspaceFolder, "projects", "mkwii", "recomp.yml")));
            if (!OperatingSystem.IsWindows())
                Assert.True(File.GetUnixFileMode(toolchain.CMake(tools)).HasFlag(UnixFileMode.UserExecute));
            Assert.NotEmpty(progress);
        });

    [Theory]
    [InlineData("workspace/../../outside.txt")]
    [InlineData("tools/arm64/../../../outside.txt")]
    public void MacSetup_NothingIsWrittenOutsideItsFolder(string name) =>
        InFolder(root =>
        {
            var setup = MacSetup(root, (name, "outside"));
            var toolchain = new MacNativeToolchain(Architecture.Arm64);
            var unpacked = Path.Combine(root, "in", "unpacked");
            Assert.Throws<InvalidDataException>(() => toolchain.Unpack(setup, unpacked, _ => { }, CancellationToken.None));
            Assert.Empty(Directory.GetFiles(root, "outside.txt", SearchOption.AllDirectories));
        });

    [Theory]
    [InlineData("Luminous Redux", "LuminousRedux")]
    [InlineData("A & B <C>", "Some")]
    public void MacApp_TellsMacOSThePacksName(string title, string program)
    {
        var values = XDocument.Parse(MacNativeToolchain.InfoPlist(title, program)).Descendants("dict").Single().Elements().ToList();
        string Of(string key) => ((XElement)values.Single(value => value.Name == "key" && value.Value == key).NextNode!).Value;
        Assert.Equal(title, Of("CFBundleName"));
        Assert.Equal(program, Of("CFBundleExecutable"));
        Assert.EndsWith("." + program, Of("CFBundleIdentifier"));
    }

    [Fact]
    public void Compiling_StaysWithinTheMemory()
    {
        var mac = new MacNativeToolchain(Architecture.Arm64);
        Assert.Equal(4, mac.TranslatedCompileJobs(8, 8));
        Assert.Equal(18, mac.TranslatedCompileJobs(18, 48));
        Assert.Equal(1, mac.TranslatedCompileJobs(8, 1));
        var windows = new WindowsNativeToolchain();
        Assert.Equal(12, windows.TranslatedCompileJobs(32, 8));
        Assert.Equal(1, windows.TranslatedCompileJobs(4, 2));
    }

    [Fact]
    public void OnlyWindowsSetup_HasTheRendererReadyMade()
    {
        Assert.True(new WindowsNativeToolchain().HasReadyMadeRenderer);
        Assert.False(new MacNativeToolchain(Architecture.Arm64).HasReadyMadeRenderer);
        Assert.False(new MacNativeToolchain(Architecture.X64).HasReadyMadeRenderer);
    }

    [Fact]
    public void Dlss_IsForWindowsOnly()
    {
        Assert.True(new WindowsNativeToolchain().TakesDlss);
        Assert.False(new MacNativeToolchain(Architecture.Arm64).TakesDlss);
        Assert.False(new MacNativeToolchain(Architecture.X64).TakesDlss);
    }

    [Fact]
    public void EveryPack_HasItsOwnProgramAndIcons()
    {
        var windows = new WindowsNativeToolchain();
        var mac = new MacNativeToolchain(Architecture.Arm64);
        Assert.Equal(["LuminousRedux.exe", "CTGPClassic.exe"], new[] { Packs.Luminous, Packs.Classic }.Select(windows.ProgramName));
        Assert.Equal(["LuminousRedux.app", "CTGPClassic.app"], new[] { Packs.Luminous, Packs.Classic }.Select(mac.ProgramName));
        Assert.Equal("CTGPClassic", NativeToolchain.ProcessName("/Native/Classic/CTGPClassic.app"));
        InFolder(root =>
        {
            var resources = Path.Combine(root, "runtime", "resources");
            Directory.CreateDirectory(resources);
            var rc = Path.Combine(resources, "RetroRewind.rc");
            File.WriteAllText(rc, "icon");
            var icons = new List<string>();
            foreach (var pack in Packs.All)
            {
                File.SetLastWriteTimeUtc(rc, DateTime.UnixEpoch);
                windows.SetIcon(pack, root);
                mac.SetIcon(pack, root);
                Assert.NotEqual(DateTime.UnixEpoch, File.GetLastWriteTimeUtc(rc)); // so that the build takes the new icon
                icons.Add(Convert.ToHexString(File.ReadAllBytes(Path.Combine(resources, "RetroRewind.ico"))));
                icons.Add(Convert.ToHexString(File.ReadAllBytes(Path.Combine(resources, "RetroRewind.icns"))));
                File.SetLastWriteTimeUtc(rc, DateTime.UnixEpoch);
                windows.SetIcon(pack, root);
                Assert.Equal(DateTime.UnixEpoch, File.GetLastWriteTimeUtc(rc)); // the same icon: nothing to compile
            }
            Assert.Equal(4, icons.Distinct().Count());
            Assert.All(icons.Where((_, i) => i % 2 == 0), icon => Assert.StartsWith("00000100", icon));
            Assert.All(icons.Where((_, i) => i % 2 == 1), icon => Assert.StartsWith("69636E73", icon));
        });
    }
}
