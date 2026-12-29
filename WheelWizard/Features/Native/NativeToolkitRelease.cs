namespace WheelWizard.Native;

/// <summary>One system's download of the pinned WiiCompiled release, with its exact size and SHA-256.</summary>
public sealed record NativeToolkitPackage(string AssetName, long Size, string Sha256)
{
    public string Url =>
        $"https://github.com/{NativeToolkitRelease.Owner}/{NativeToolkitRelease.Repository}/releases/download/{NativeToolkitRelease.Tag}/{AssetName}";

    public int Megabytes => (int)Math.Round(Size / 1e6);
}

/// <summary>
/// The WiiCompiled release the native builds use: this launcher's own fork of patchzyy's WiiCompiled, with what the packs need and what is new in
/// the native version (Enhanced Frame Interpolation, NVIDIA DLSS, the Korean disc; its README has the whole list). Its setups have a payload glued
/// to them: the translator, CMake, Ninja, nodtool, the build workspace and, on Windows, the compilers (no game code, no Retro Rewind). Pinned with
/// their SHA-256: another WiiCompiled can change what the build relies on, so a new pin comes with a new launcher version.
/// </summary>
public static class NativeToolkitRelease
{
    public const string Owner = "Renverse420";
    public const string Repository = "Wiicompiled";

    /// <summary>WiiCompiled's version, and the fork's count behind <see cref="OwnMark"/>.</summary>
    public const string Tag = "v0.9.14-lc1";

    /// <summary>In the tags of the fork's releases, and in none of the original's.</summary>
    public const string OwnMark = "-lc";

    public static string ProjectUrl => $"https://github.com/{Owner}/{Repository}";

    public static readonly NativeToolkitPackage Windows = new(
        "WiiCompiled-Setup.exe",
        294991899,
        "0d519a1f9a45b78a6fcb1e05dcefdb84df67e4bbf778b4c0663654a9d07921fe"
    );

    public static readonly NativeToolkitPackage Mac = new(
        "WiiCompiled-Setup-macos.run",
        178342637,
        "8e67bd593408dc107bee2ee18d2c579609971cd3b3d45fda774b7bea9bbd3449"
    );

    /// <summary>Tests: a local copy of the setup instead of the download (still checked against the SHA-256).</summary>
    public const string LocalSetupEnvironmentVariable = "LCL_WIICOMPILED_SETUP";
}
