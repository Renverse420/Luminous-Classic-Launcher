using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using WheelWizard.CustomDistributions;

namespace WheelWizard.Native;

/// <summary>
/// macOS, Apple Silicon and Intel. WiiCompiled's setup for frontends (<c>WiiCompiled-Setup-macos.run</c>) is a shell script with a packed folder
/// behind it: the tools for both kinds of Mac and the workspace. The launcher takes the folder out itself and never runs the script. The compiler
/// is Apple's (the Command Line Tools), and CMake fetches the libraries WiiCompiled pins, so the first build needs the internet.
/// </summary>
public sealed class MacNativeToolchain(Architecture architecture) : NativeToolchain
{
    private const string PayloadMarker = "\n__WIICOMPILED_PAYLOAD__\n";
    private const string MinimumSystemVersion = "12.0"; // WiiCompiled's; the launcher's is the same

    private string _compiler = "/usr/bin/clang++";
    private string _cCompiler = "/usr/bin/clang";
    private string _sdk = string.Empty;
    private string _compilerVersion = string.Empty;

    /// <summary>As Apple's tools and WiiCompiled's folders call it.</summary>
    private string Arch => architecture == Architecture.Arm64 ? "arm64" : "x86_64";

    public override NativeToolkitPackage Package => NativeToolkitRelease.Mac;
    public override string ToolkitFolder => "tools";
    public override string WorkspaceFolder => "workspace";

    public override string Nodtool(string toolkit) => Path.Combine(toolkit, Arch, "nodtool");

    public override string Translator(string toolkit) => Path.Combine(toolkit, Arch, "Translator.Cli");

    public override string CMake(string toolkit) => Path.Combine(toolkit, "cmake", "bin", "cmake");

    public override string ProgramName(PackDefinition pack) => ProgramBaseName(pack) + ".app";

    public override string Compiler(string toolkit) => _compiler;

    public override string CompilerVersion => _compilerVersion;

    /// <summary>Finds Apple's compiler and SDK. Without them macOS is asked to offer its Command Line Tools: a window of its own, 1-2 GB.</summary>
    public override async Task<OperationResult> CheckComputerAsync()
    {
        if (await ReadAsync("/usr/bin/xcode-select", "-p") is null)
        {
            _ = await ReadAsync("/usr/bin/xcode-select", "--install");
            return Fail(
                "The native version is compiled on this Mac, with Apple's Command Line Tools, which aren't installed yet. macOS now offers to "
                    + "install them (a window of its own, maybe behind this one). Let it finish, then start the build again."
            );
        }
        var cCompiler = await ReadAsync("/usr/bin/xcrun", "-f", "clang");
        var compiler = await ReadAsync("/usr/bin/xcrun", "-f", "clang++");
        var sdk = await ReadAsync("/usr/bin/xcrun", "--show-sdk-path");
        var version = compiler is null ? null : await ReadAsync(compiler, "--version");
        if (cCompiler is null || compiler is null || version is null || !Directory.Exists(sdk))
            return Fail(
                "Apple's compiler doesn't answer. If Xcode is installed, open it once and agree to its license; otherwise install the Command "
                    + "Line Tools again (in Terminal: xcode-select --install). Then start the build again."
            );
        _cCompiler = cCompiler;
        _compiler = compiler;
        _sdk = sdk;
        _compilerVersion = $"{version.Split('\n')[0]} {sdk}";
        return Ok();
    }

    /// <summary>The first lines of a program's output, or null when it fails.</summary>
    private static async Task<string?> ReadAsync(string program, params string[] arguments)
    {
        try
        {
            var start = new ProcessStartInfo(program)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var argument in arguments)
                start.ArgumentList.Add(argument);
            using var process = Process.Start(start)!;
            var errors = process.StandardError.ReadToEndAsync();
            var output = (await process.StandardOutput.ReadToEndAsync()).Trim();
            await errors;
            await process.WaitForExitAsync();
            return process.ExitCode == 0 && output.Length > 0 ? output : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }

    // ---------------------------------------------------------------- unpacking

    /// <summary>Where the packed folder starts: after the line that ends the setup's script.</summary>
    public static long FindPayload(Stream setup)
    {
        var head = new byte[(int)Math.Min(setup.Length, 1 << 16)];
        setup.Seek(0, SeekOrigin.Begin);
        setup.ReadExactly(head);
        var marker = head.AsSpan().IndexOf(Encoding.ASCII.GetBytes(PayloadMarker));
        if (marker < 0)
            throw new InvalidDataException("The WiiCompiled setup has no payload.");
        return marker + PayloadMarker.Length;
    }

    /// <summary>What is taken: CMake, this Mac's own tools and the workspace.</summary>
    private bool IsWanted(string entry) =>
        entry.StartsWith("workspace/", StringComparison.Ordinal)
        || entry.StartsWith("tools/cmake/", StringComparison.Ordinal)
        || entry.StartsWith($"tools/{Arch}/", StringComparison.Ordinal);

    public override void Unpack(string package, string folder, Action<int> progress, CancellationToken token)
    {
        using var setup = new FileStream(package, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        setup.Seek(FindPayload(setup), SeekOrigin.Begin);
        using var unzipped = new GZipStream(setup, CompressionMode.Decompress);
        using var tar = new TarReader(unzipped);
        var reported = -1;
        while (tar.GetNextEntry() is { } entry)
        {
            token.ThrowIfCancellationRequested();
            var name = entry.Name.StartsWith("./", StringComparison.Ordinal) ? entry.Name[2..] : entry.Name;
            if (!IsWanted(name))
                continue;
            var target = TargetInside(folder, name);
            if (entry.EntryType == TarEntryType.Directory)
                Directory.CreateDirectory(target);
            else if (entry.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target, overwrite: true); // with its "may be run" marks
            }
            else
                throw new InvalidDataException($"The payload holds something other than files and folders: {entry.Name}");
            var percent = (int)(setup.Position * 100 / setup.Length);
            if (percent == reported)
                continue;
            reported = percent;
            progress(percent);
        }
    }

    // ---------------------------------------------------------------- compiling

    public override IEnumerable<string> ConfigureArguments(string toolkit, string workspace) =>
        [
            "-DCMAKE_BUILD_TYPE=Release",
            $"-DCMAKE_MAKE_PROGRAM={Path.Combine(toolkit, Arch, "ninja")}",
            $"-DCMAKE_C_COMPILER={_cCompiler}",
            $"-DCMAKE_CXX_COMPILER={_compiler}",
            $"-DCMAKE_OSX_ARCHITECTURES={Arch}",
            $"-DCMAKE_OSX_DEPLOYMENT_TARGET={MinimumSystemVersion}",
            $"-DCMAKE_OSX_SYSROOT={_sdk}",
            // WiiCompiled's own SDL3, and nothing of Homebrew's or MacPorts': the program must run without them
            "-DAURORA_SDL3_PROVIDER=vendor",
            "-DCMAKE_IGNORE_PREFIX_PATH=/opt/homebrew;/usr/local;/opt/local",
            $"-DMKW_SETUP_VERSION={NativeToolkitRelease.Tag.TrimStart('v')}",
        ];

    // WiiCompiled's rule for Macs: 2 GB for each
    public override int TranslatedCompileJobs(int processors, double memoryGiB) =>
        Math.Max(1, Math.Min(processors, (int)Math.Floor(memoryGiB / 2)));

    public override void SetEnvironment(IDictionary<string, string?> environment, string toolkit)
    {
        environment["PATH"] = "/usr/bin:/bin:/usr/sbin:/sbin";
        // These change what Apple's compiler or CMake do
        foreach (
            var name in new[]
            {
                "SDKROOT",
                "MACOSX_DEPLOYMENT_TARGET",
                "CC",
                "CXX",
                "CFLAGS",
                "CXXFLAGS",
                "CPPFLAGS",
                "LDFLAGS",
                "CPATH",
                "CPLUS_INCLUDE_PATH",
                "C_INCLUDE_PATH",
                "LIBRARY_PATH",
                "CMAKE_PREFIX_PATH",
                "CMAKE_GENERATOR",
                "DOTNET_ROOT",
            }
        )
            environment.Remove(name);
    }

    public override void SetIcon(PackDefinition pack, string workspace) =>
        WriteIcon(pack, ".icns", Path.Combine(workspace, "runtime", "resources", Product + ".icns"));

    // ---------------------------------------------------------------- the app

    /// <summary>WiiCompiled's own script makes the app with the libraries it needs; then the app gets the pack's name.</summary>
    public override async Task<OperationResult> PutInPlaceAsync(
        PackDefinition pack,
        string toolkit,
        string workspace,
        string build,
        string target,
        NativeStep run
    )
    {
        var published = Path.Combine(build, "app");
        var made = await run(
            Path.Combine(workspace, "Launcher", "macos", "publish-app.command"),
            [
                "--build-dir",
                build,
                "--product",
                Product,
                "--output-dir",
                published,
                "--architecture",
                Arch,
                "--minimum-system-version",
                MinimumSystemVersion,
            ],
            $"app-{pack.Key}"
        );
        if (made.IsFailure)
            return made;

        var app = Path.Combine(target, ProgramName(pack));
        Directory.Move(Path.Combine(published, Product + ".app"), app);
        var contents = Path.Combine(app, "Contents");
        var program = ProgramBaseName(pack);
        File.Move(Path.Combine(contents, "MacOS", Product), Path.Combine(contents, "MacOS", program));
        File.Move(Path.Combine(contents, "Resources", Product + ".icns"), Path.Combine(contents, "Resources", program + ".icns"));
        File.WriteAllText(Path.Combine(contents, "Info.plist"), InfoPlist(pack.Title, program));
        // Changed after it was signed, so signed again: for this Mac only, as every program compiled here
        return await run("/usr/bin/codesign", ["--force", "--deep", "--sign", "-", app], $"sign-{pack.Key}");
    }

    /// <summary>What the Dock, the menu bar and macOS' questions say about the program.</summary>
    public static string InfoPlist(string title, string program) =>
        $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0">
            <dict>
            	<key>CFBundleName</key>
            	<string>{SecurityElement.Escape(title)}</string>
            	<key>CFBundleDisplayName</key>
            	<string>{SecurityElement.Escape(title)}</string>
            	<key>CFBundleIdentifier</key>
            	<string>io.github.renverse420.LuminousClassicLauncher.{program}</string>
            	<key>CFBundleExecutable</key>
            	<string>{program}</string>
            	<key>CFBundleIconFile</key>
            	<string>{program}</string>
            	<key>CFBundlePackageType</key>
            	<string>APPL</string>
            	<key>CFBundleInfoDictionaryVersion</key>
            	<string>6.0</string>
            	<key>CFBundleShortVersionString</key>
            	<string>1.0</string>
            	<key>CFBundleVersion</key>
            	<string>1</string>
            	<key>LSApplicationCategoryType</key>
            	<string>public.app-category.games</string>
            	<key>LSMinimumSystemVersion</key>
            	<string>{MinimumSystemVersion}</string>
            	<key>NSHighResolutionCapable</key>
            	<true/>
            	<key>NSLocalNetworkUsageDescription</key>
            	<string>Direct Connection rooms can have players in your network.</string>
            	<key>NSBluetoothAlwaysUsageDescription</key>
            	<string>Controllers can be connected over Bluetooth.</string>
            </dict>
            </plist>
            """ + "\n";

    // Through macOS, so that it is a program of its own, with its icon in the Dock and its own permissions
    public override ProcessStartInfo StartOf(string program) =>
        new("/usr/bin/open") { ArgumentList = { program }, UseShellExecute = false };
}
