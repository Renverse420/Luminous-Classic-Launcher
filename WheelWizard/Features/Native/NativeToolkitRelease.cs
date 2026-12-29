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
        295076531,
        "9485d74de0aeadd148a39d29e599d90b099b8d56ae2b74b082687874b14e0dc0"
    );

    public static readonly NativeToolkitPackage Mac = new(
        "WiiCompiled-Setup-macos.run",
        177922776,
        "e301d5597a4cfc5f106917e5f4f22066bc1cf18e5f026da6fc0b360cf350a888"
    );

    /// <summary>Tests: a local copy of the setup instead of the download (still checked against the SHA-256).</summary>
    public const string LocalSetupEnvironmentVariable = "LCL_WIICOMPILED_SETUP";
}
