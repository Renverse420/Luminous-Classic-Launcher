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
    public const string Tag = "v0.9.14";
    public static string ProjectUrl => $"https://github.com/{Owner}/{Repository}";

    public static readonly NativeToolkitPackage Windows = new(
        "WiiCompiled-Setup.exe",
        294350243,
        "9db3592c34f2b3546aa9ccf61152b860a88e7f620b98a9c8411f01844abbb53d"
    );

    public static readonly NativeToolkitPackage Mac = new(
        "WiiCompiled-Setup-macos.run",
        177922776,
        "e301d5597a4cfc5f106917e5f4f22066bc1cf18e5f026da6fc0b360cf350a888"
    );

    /// <summary>Tests: a local copy of the setup instead of the download (still checked against the SHA-256).</summary>
    public const string LocalSetupEnvironmentVariable = "LCL_WIICOMPILED_SETUP";
}
