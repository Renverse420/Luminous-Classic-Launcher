using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using WheelWizard.CustomDistributions;

namespace WheelWizard.Native;

/// <summary>Windows (x64): WiiCompiled's setup brings the LLVM compiler, Ninja and precompiled libraries along; nothing else is needed.</summary>
public sealed partial class WindowsNativeToolchain : NativeToolchain
{
    // What the program needs beside it, from the build folder
    private static readonly string[] ProgramFiles =
    [
        "dxcompiler.dll",
        "dxil.dll",
        "libc++.dll",
        "libpng16.dll",
        "libunwind.dll",
        "libz.dll",
        "libzlib1.dll",
        "SDL3.dll",
        "sqlite3.dll",
        "webgpu_dawn.dll",
        "z.dll",
        "noshaders.zip",
        "dsp_coef.bin",
        "initial_pipeline_cache.db",
    ];

    public override NativeToolkitPackage Package => NativeToolkitRelease.Windows;
    public override string ToolkitFolder => "Toolkit";
    public override string WorkspaceFolder => "BuildWorkspace";

    public override string Nodtool(string toolkit) => Path.Combine(toolkit, "nodtool.exe");

    public override string Translator(string toolkit) => Path.Combine(toolkit, "Translator", "Translator.Cli.exe");

    public override string CMake(string toolkit) => Path.Combine(toolkit, "CMake", "bin", "cmake.exe");

    public override string ProgramName(PackDefinition pack) => ProgramBaseName(pack) + ".exe";

    private static string Llvm(string toolkit, string program) =>
        Forward(Path.Combine(toolkit, "llvm-mingw", "bin", $"x86_64-w64-mingw32-{program}.exe"));

    public override string Compiler(string toolkit) => Llvm(toolkit, "clang++");

    public override bool HasReadyMadeRenderer => true;

    public override bool TakesDlss => true;

    public override void Unpack(string package, string folder, Action<int> progress, CancellationToken token)
    {
        using var zip = AppendedZip.Open(new FileStream(package, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16));
        var wanted = zip
            .Entries.Where(entry => entry.FullName.StartsWith("Toolkit/") || entry.FullName.StartsWith("BuildWorkspace/"))
            .ToList();
        for (var i = 0; i < wanted.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var entry = wanted[i];
            var target = TargetInside(folder, entry.FullName);
            if (entry.FullName.EndsWith('/'))
            {
                Directory.CreateDirectory(target);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            System.IO.Compression.ZipFileExtensions.ExtractToFile(entry, target, overwrite: true);
            if (i % 200 == 0)
                progress(i * 100 / wanted.Count);
        }
    }

    public override IEnumerable<string> ConfigureArguments(string toolkit, string workspace)
    {
        var deps = Path.Combine(workspace, "Dependencies");
        yield return $"-DCMAKE_MAKE_PROGRAM={Forward(Path.Combine(toolkit, "Ninja", "ninja.exe"))}";
        yield return $"-DCMAKE_C_COMPILER={Llvm(toolkit, "clang")}";
        yield return $"-DCMAKE_CXX_COMPILER={Compiler(toolkit)}";
        yield return $"-DCMAKE_RC_COMPILER={Llvm(toolkit, "windres")}";
        foreach (var line in File.ReadAllLines(Path.Combine(workspace, "native-configure-flags.txt")).Where(line => line.Trim().Length > 0))
            yield return line;
        if (File.Exists(Path.Combine(deps, "cppwinrt", "winrt", "base.h")))
            yield return $"-DMKW_CPPWINRT_INCLUDE_DIR={Forward(Path.Combine(deps, "cppwinrt"))}";
        foreach (var dependency in Directory.GetDirectories(deps).Where(dir => Path.GetFileName(dir) != "native_prebuilt"))
            yield return $"-DFETCHCONTENT_SOURCE_DIR_{Path.GetFileName(dependency).ToUpperInvariant()}={Forward(dependency)}";
        var prebuilt = Path.Combine(deps, "native_prebuilt");
        yield return File.Exists(Path.Combine(prebuilt, "provenance.json"))
            ? $"-DMKW_NATIVE_PREBUILT_DIR={Forward(prebuilt)}"
            : "-DMKW_NATIVE_PREBUILT_DIR=";
    }

    // WiiCompiled's rule: a translated TU peaks around 0.26 GB in clang; 0.5 GiB each after a 2 GiB reserve.
    public override int TranslatedCompileJobs(int processors, double memoryGiB) =>
        Math.Max(1, Math.Min(processors, (int)Math.Floor((memoryGiB - 2) / 0.5)));

    // No other compiler's headers or linker
    public override void SetEnvironment(IDictionary<string, string?> environment, string toolkit)
    {
        var system = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        environment["PATH"] = string.Join(
            ';',
            Path.Combine(toolkit, "llvm-mingw", "bin"),
            Path.Combine(toolkit, "CMake", "bin"),
            Path.Combine(toolkit, "Ninja"),
            Path.Combine(system, "System32"),
            system
        );
        environment.Remove("DOTNET_ROOT");
    }

    public override void SetIcon(PackDefinition pack, string workspace)
    {
        var resources = Path.Combine(workspace, "runtime", "resources");
        // The build only looks at the .rc file's time
        if (WriteIcon(pack, ".ico", Path.Combine(resources, Product + ".ico")))
            File.SetLastWriteTimeUtc(Path.Combine(resources, Product + ".rc"), DateTime.UtcNow);
    }

    public override Task<OperationResult> PutInPlaceAsync(
        PackDefinition pack,
        string toolkit,
        string workspace,
        string build,
        string target,
        NativeStep run
    )
    {
        File.Copy(Path.Combine(build, Product + ".exe"), Path.Combine(target, ProgramName(pack)));
        foreach (var name in ProgramFiles.Where(name => File.Exists(Path.Combine(build, name))))
            File.Copy(Path.Combine(build, name), Path.Combine(target, name), overwrite: true);
        if (Directory.Exists(Path.Combine(toolkit, "Redist")))
            foreach (var dll in Directory.GetFiles(Path.Combine(toolkit, "Redist"), "*.dll"))
                File.Copy(dll, Path.Combine(target, Path.GetFileName(dll)), overwrite: true);
        foreach (var name in new[] { "config", "wii_bootstrap" })
            if (Directory.Exists(Path.Combine(build, name)))
                CopyDirectory(Path.Combine(build, name), Path.Combine(target, name));
        return Task.FromResult(Ok());
    }

    public override ProcessStartInfo StartOf(string program) =>
        new(program) { WorkingDirectory = Path.GetDirectoryName(program), UseShellExecute = false };

    /// <summary>
    /// A path the native build can pass through CMake, Ninja response files and clang: plain letters, digits, spaces and
    /// <c>. _ - \ :</c>. Anything else gets a junction under ProgramData (WiiCompiled's own rule).
    /// </summary>
    public override string SafePath(string path, string kind)
    {
        var full = Path.GetFullPath(path).TrimEnd('\\');
        if (SafePathRegex().IsMatch(full))
            return full;
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(full.ToLowerInvariant())))[..16];
        foreach (var basePath in new[] { Environment.GetEnvironmentVariable("ProgramData"), Environment.GetEnvironmentVariable("PUBLIC") })
        {
            if (string.IsNullOrWhiteSpace(basePath) || !SafePathRegex().IsMatch(basePath))
                continue;
            var link = Path.Combine(basePath, "LuminousClassicLauncher", $"{kind}-{hash}");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(link)!);
                if (!Directory.Exists(link))
                {
                    using var mklink = Process.Start(
                        new ProcessStartInfo("cmd.exe")
                        {
                            ArgumentList = { "/c", "mklink", "/J", link, full },
                            CreateNoWindow = true,
                            UseShellExecute = false,
                        }
                    )!;
                    mklink.WaitForExit();
                }
                var info = new DirectoryInfo(link);
                if (
                    info.LinkTarget is { } linkTarget
                    && string.Equals(Path.GetFullPath(linkTarget).TrimEnd('\\'), full, StringComparison.OrdinalIgnoreCase)
                )
                    return link;
            }
            catch (Exception) { }
        }
        throw new IOException($"The folder {full} has characters the native build can't pass on, and no plain link to it could be made.");
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
        foreach (var dir in Directory.GetDirectories(source))
            CopyDirectory(dir, Path.Combine(target, Path.GetFileName(dir)));
    }

    [GeneratedRegex(@"^[A-Za-z0-9 ._\\:-]+$")]
    private static partial Regex SafePathRegex();
}
