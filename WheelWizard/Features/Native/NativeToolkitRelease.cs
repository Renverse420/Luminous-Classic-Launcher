namespace WheelWizard.Native;

/// <summary>One system's download of the pinned WiiCompiled release, with its exact size and SHA-256.</summary>
public sealed record NativeToolkitPackage(string AssetName, long Size, string Sha256)
{
    public string Url =>
        $"https://github.com/{NativeToolkitRelease.Owner}/{NativeToolkitRelease.Repository}/releases/download/{NativeToolkitRelease.Tag}/{AssetName}";

    public int Megabytes => (int)Math.Round(Size / 1e6);
}

/// <summary>
/// The WiiCompiled release the native builds use: its official setups, whose glued-on payload holds the translator, CMake, Ninja, nodtool, the
/// build workspace and, on Windows, the compilers (no game code, no Retro Rewind). Pinned with their SHA-256: a newer WiiCompiled can change
/// what the build relies on, so a new pin comes with a new launcher version.
/// </summary>
public static class NativeToolkitRelease
{
    public const string Owner = "patchzyy";
    public const string Repository = "Wiicompiled";
    public const string Tag = "v0.9.12";
    public static string ProjectUrl => $"https://github.com/{Owner}/{Repository}";

    public static readonly NativeToolkitPackage Windows = new(
        "WiiCompiled-Setup.exe",
        294006771,
        "8ddb2916405d3cf61627f254832abe57ea473ed0b3bcf33f9e9e094446e14311"
    );

    public static readonly NativeToolkitPackage Mac = new(
        "WiiCompiled-Setup-macos.run",
        177758936,
        "ee61c98cd26d929af97967d8e815519e250aa46e5f2c0d1dd84c50737a7ebc20"
    );

    /// <summary>Tests: a local copy of the setup instead of the download (still checked against the SHA-256).</summary>
    public const string LocalSetupEnvironmentVariable = "LCL_WIICOMPILED_SETUP";
}
