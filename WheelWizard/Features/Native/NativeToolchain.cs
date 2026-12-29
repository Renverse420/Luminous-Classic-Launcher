using System.Diagnostics;
using System.Runtime.InteropServices;
using WheelWizard.CustomDistributions;

namespace WheelWizard.Native;

/// <summary>Runs one step of a native build: program, arguments, and the name of the step's log.</summary>
public delegate Task<OperationResult> NativeStep(string program, IEnumerable<string> arguments, string logName);

/// <summary>
/// What the native build does differently on each system: which WiiCompiled download it takes and how that is unpacked, where the tools are in it,
/// the compiler, and how the compiled program is put into its folder. The steps themselves are in <see cref="NativeBuildService"/>.
/// </summary>
public abstract class NativeToolchain
{
    /// <summary>The program's name in WiiCompiled's own build; it gets the pack's name afterwards.</summary>
    protected const string Product = "RetroRewind";

    /// <summary>Null where WiiCompiled's setups can't build: Linux (not offered here) and Windows on ARM.</summary>
    public static NativeToolchain? ForThisSystem()
    {
        var architecture = RuntimeInformation.OSArchitecture;
        if (OperatingSystem.IsWindows() && architecture == Architecture.X64)
            return new WindowsNativeToolchain();
        if (OperatingSystem.IsMacOS() && architecture is Architecture.Arm64 or Architecture.X64)
            return new MacNativeToolchain(architecture);
        return null;
    }

    public abstract NativeToolkitPackage Package { get; }

    /// <summary>The tools' and the workspace's folders in the unpacked download.</summary>
    public abstract string ToolkitFolder { get; }

    public abstract string WorkspaceFolder { get; }

    public abstract string Nodtool(string toolkit);

    public abstract string Translator(string toolkit);

    public abstract string CMake(string toolkit);

    /// <summary>The program in the pack's folder, e.g. <c>LuminousRedux.exe</c> or <c>LuminousRedux.app</c>.</summary>
    public abstract string ProgramName(PackDefinition pack);

    protected static string ProgramBaseName(PackDefinition pack) => pack.Id == PackId.Classic ? "CTGPClassic" : "LuminousRedux";

    /// <summary>Whether this computer has what the download doesn't bring along. Asked before anything is downloaded.</summary>
    public virtual Task<OperationResult> CheckComputerAsync() => Task.FromResult(Ok());

    /// <summary>Unpacks the download's tools and workspace into <paramref name="folder"/>; the progress is in percent.</summary>
    public abstract void Unpack(string package, string folder, Action<int> progress, CancellationToken token);

    /// <summary>The C++ compiler as CMake is told about it: a build folder made with another one can't be used again.</summary>
    public abstract string Compiler(string toolkit);

    /// <summary>What else a build folder depends on, e.g. the compiler's version; empty when the path above says it all.</summary>
    public virtual string CompilerVersion => string.Empty;

    /// <summary>Whether the native version can have NVIDIA DLSS on this system.</summary>
    public virtual bool TakesDlss => false;

    /// <summary>CMake's arguments for this system: the compiler, its settings and the libraries.</summary>
    public abstract IEnumerable<string> ConfigureArguments(string toolkit, string workspace);

    /// <summary>How many of the big translated files are compiled at once: they need a lot of memory each.</summary>
    public abstract int TranslatedCompileJobs(int processors, double memoryGiB);

    /// <summary>Only the build's own tools are visible to its programs, as in WiiCompiled's own build.</summary>
    public abstract void SetEnvironment(IDictionary<string, string?> environment, string toolkit);

    /// <summary>The same folder under a name that CMake, Ninja and the compiler can pass on.</summary>
    public virtual string SafePath(string path, string kind) => Path.GetFullPath(path);

    /// <summary>CMake's arguments for the pack's icon, where it is compiled into the program. Its file goes into the build folder.</summary>
    public virtual IEnumerable<string> IconArguments(PackDefinition pack, string build) => [];

    /// <summary>Puts the compiled program and what it needs into its (empty) folder.</summary>
    public abstract Task<OperationResult> PutInPlaceAsync(
        PackDefinition pack,
        string toolkit,
        string workspace,
        string build,
        string target,
        NativeStep run
    );

    public abstract ProcessStartInfo StartOf(string program);

    /// <summary>The processes of a running native program have this name.</summary>
    public static string ProcessName(string program) => Path.GetFileNameWithoutExtension(program);

    protected static string Forward(string path) => path.Replace('\\', '/');

    /// <summary>Writes the pack's icon there (<c>Resources/Native</c>). The same one keeps its time, so nothing is compiled again for it.</summary>
    protected static void WriteIcon(PackDefinition pack, string extension, string target)
    {
        var name = $"WheelWizard.Native.{pack.Key}{extension}";
        using var resource =
            typeof(NativeToolchain).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"{name} is missing.");
        using var icon = new MemoryStream();
        resource.CopyTo(icon);
        if (!File.Exists(target) || !File.ReadAllBytes(target).AsSpan().SequenceEqual(icon.ToArray()))
            File.WriteAllBytes(target, icon.ToArray());
    }

    /// <summary>
    /// The time that every unpacked file gets, as WiiCompiled's own setup does it. With the times they were packed with, files can come from the future:
    /// a zip only knows what the clock on the wall of that computer said, and a clock can be slow here. Ninja then takes its plan for older than the files
    /// that it was made from, makes it again and again, and gives up. Nothing is compared with this time: what was compiled goes with the old setup.
    /// </summary>
    public static readonly DateTime UnpackedTime = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>Where an entry of the download goes, never outside <paramref name="folder"/>.</summary>
    protected static string TargetInside(string folder, string entry)
    {
        var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        var target = Path.GetFullPath(Path.Combine(folder, entry));
        if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"The payload names a path outside its folder: {entry}");
        return target;
    }
}
