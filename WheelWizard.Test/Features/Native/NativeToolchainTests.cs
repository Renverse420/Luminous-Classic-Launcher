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
    // What a file's time is when it was packed in a time zone further east, or when this computer's clock is slow
    private static DateTimeOffset Later => DateTimeOffset.UtcNow.AddHours(5);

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
                ModificationTime = Later,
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
            NothingIsFromTheFuture(unpacked);
        });

    // Ninja would plan the build again and again: "manifest 'build.ninja' still dirty after 100 tries, perhaps system time is not set"
    private static void NothingIsFromTheFuture(string folder) =>
        Assert.All(
            Directory.GetFiles(folder, "*", SearchOption.AllDirectories),
            file => Assert.Equal(NativeToolchain.UnpackedTime, File.GetLastWriteTimeUtc(file))
        );

    // WiiCompiled-Setup.exe: a program with a zip behind it
    [Fact]
    public void WindowsSetup_GivesTheToolkitAndTheWorkspace() =>
        InFolder(root =>
        {
            var packed = new MemoryStream();
            using (var zip = new ZipArchive(packed, ZipArchiveMode.Create, leaveOpen: true))
                foreach (
                    var (name, text) in new[]
                    {
                        ("Toolkit/CMake/bin/cmake.exe", "cmake"),
                        ("BuildWorkspace/runtime/CMakeLists.txt", "project"),
                        ("Setup/readme.txt", "not wanted"),
                    }
                )
                {
                    var entry = zip.CreateEntry(name);
                    entry.LastWriteTime = Later;
                    using var writer = new StreamWriter(entry.Open());
                    writer.Write(text);
                }
            var setup = Path.Combine(root, "WiiCompiled-Setup.exe");
            File.WriteAllBytes(setup, [.. Encoding.ASCII.GetBytes("MZ a program"), .. packed.ToArray()]);
            var toolchain = new WindowsNativeToolchain();
            var unpacked = Path.Combine(root, "unpacked");
            toolchain.Unpack(setup, unpacked, _ => { }, CancellationToken.None);

            Assert.Equal(["BuildWorkspace", "Toolkit"], Directory.GetFileSystemEntries(unpacked).Select(Path.GetFileName).Order());
            Assert.Equal("cmake", File.ReadAllText(toolchain.CMake(Path.Combine(unpacked, toolchain.ToolkitFolder))));
            Assert.Equal("project", File.ReadAllText(Path.Combine(unpacked, toolchain.WorkspaceFolder, "runtime", "CMakeLists.txt")));
            NothingIsFromTheFuture(unpacked);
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

    // The original has none of what the launcher counts on (the Korean disc, the build options for a pack's name and icon)
    [Fact]
    public void Setups_AreTheForksOwn()
    {
        Assert.Contains(NativeToolkitRelease.OwnMark, NativeToolkitRelease.Tag);
        Assert.All(
            new[] { NativeToolkitRelease.Windows, NativeToolkitRelease.Mac },
            setup =>
            {
                Assert.StartsWith($"{NativeToolkitRelease.ProjectUrl}/releases/download/{NativeToolkitRelease.Tag}/", setup.Url);
                Assert.Matches("^[0-9a-f]{64}$", setup.Sha256);
                Assert.DoesNotContain(
                    setup.Sha256,
                    new[]
                    {
                        "9db3592c34f2b3546aa9ccf61152b860a88e7f620b98a9c8411f01844abbb53d",
                        "e301d5597a4cfc5f106917e5f4f22066bc1cf18e5f026da6fc0b360cf350a888",
                    }
                );
            }
        );
    }

    [Fact]
    public void Dlss_IsForWindowsOnly()
    {
        Assert.True(new WindowsNativeToolchain().TakesDlss);
        Assert.False(new MacNativeToolchain(Architecture.Arm64).TakesDlss);
        Assert.False(new MacNativeToolchain(Architecture.X64).TakesDlss);
    }

    [Fact]
    public void EveryPack_HasItsOwnProgram()
    {
        var windows = new WindowsNativeToolchain();
        var mac = new MacNativeToolchain(Architecture.Arm64);
        Assert.Equal(["LuminousRedux.exe", "CTGPClassic.exe"], new[] { Packs.Luminous, Packs.Classic }.Select(windows.ProgramName));
        Assert.Equal(["LuminousRedux.app", "CTGPClassic.app"], new[] { Packs.Luminous, Packs.Classic }.Select(mac.ProgramName));
        Assert.Equal("CTGPClassic", NativeToolchain.ProcessName("/Native/Classic/CTGPClassic.app"));
    }

    [Fact]
    public void WindowsProgram_IsCompiledWithThePacksIcon() =>
        InFolder(root =>
        {
            var windows = new WindowsNativeToolchain();
            var icon = Path.Combine(root, "pack.ico");
            var icons = new List<string>();
            foreach (var pack in Packs.All)
            {
                Assert.Equal([$"-DMKW_MOD_ICON={icon.Replace('\\', '/')}"], windows.IconArguments(pack, root));
                icons.Add(Convert.ToHexString(File.ReadAllBytes(icon)));
                File.SetLastWriteTimeUtc(icon, DateTime.UnixEpoch);
                windows.IconArguments(pack, root);
                Assert.Equal(DateTime.UnixEpoch, File.GetLastWriteTimeUtc(icon)); // the same icon: nothing to compile
            }
            Assert.Equal(2, icons.Distinct().Count());
            Assert.All(icons, bytes => Assert.StartsWith("00000100", bytes));
        });

    /// <summary>WiiCompiled's script makes the app of its own mod product, "RetroRewind"; none of that name may be left in the pack's.</summary>
    [Fact]
    public async Task MacApp_GetsThePacksNameAndIcon()
    {
        var root = Directory.CreateTempSubdirectory("native-toolchain-").FullName;
        try
        {
            var mac = new MacNativeToolchain(Architecture.Arm64);
            var icons = new List<string>();
            foreach (var pack in Packs.All)
            {
                Assert.Empty(mac.IconArguments(pack, root));
                var target = Directory.CreateDirectory(Path.Combine(root, pack.Key)).FullName;
                var programs = new List<string>();
                var made = await mac.PutInPlaceAsync(
                    pack,
                    "tools",
                    "workspace",
                    root,
                    target,
                    (program, arguments, _) =>
                    {
                        programs.Add(Path.GetFileName(program));
                        if (programs.Count > 1)
                            return Task.FromResult(Ok());
                        var list = arguments.ToList();
                        var contents = Path.Combine(list[list.IndexOf("--output-dir") + 1], "RetroRewind.app", "Contents");
                        foreach (var folder in new[] { "MacOS", "Resources" })
                            Directory.CreateDirectory(Path.Combine(contents, folder));
                        File.WriteAllText(Path.Combine(contents, "MacOS", "RetroRewind"), "the program");
                        File.WriteAllText(Path.Combine(contents, "Resources", "RetroRewind.icns"), "Retro Rewind's icon");
                        File.WriteAllText(Path.Combine(contents, "Info.plist"), "Retro Rewind's");
                        return Task.FromResult(Ok());
                    }
                );
                Assert.True(made.IsSuccess);
                Assert.Equal(["publish-app.command", "codesign"], programs); // signed after everything is in it
                var app = Path.Combine(target, mac.ProgramName(pack));
                var name = NativeToolchain.ProcessName(app);
                Assert.Equal(
                    ["Info.plist", $"MacOS/{name}", $"Resources/{name}.icns"],
                    Directory
                        .GetFiles(Path.Combine(app, "Contents"), "*", SearchOption.AllDirectories)
                        .Select(file => Path.GetRelativePath(Path.Combine(app, "Contents"), file).Replace('\\', '/'))
                        .Order(StringComparer.Ordinal)
                );
                Assert.Contains($"<string>{pack.Title}</string>", File.ReadAllText(Path.Combine(app, "Contents", "Info.plist")));
                icons.Add(Convert.ToHexString(File.ReadAllBytes(Path.Combine(app, "Contents", "Resources", name + ".icns"))));
            }
            Assert.Equal(2, icons.Distinct().Count());
            Assert.All(icons, bytes => Assert.StartsWith("69636E73", bytes));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
