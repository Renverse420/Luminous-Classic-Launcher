using System.Globalization;

namespace WheelWizard.Native;

/// <summary>
/// The packs' own stores into the game's instructions (<see cref="KamekCode.WritesTo"/>: their Deflicker setting). WiiCompiled's runtime ends the
/// program at any such write, as the instructions were translated beforehand. The runtime is compiled here, so it is told about these few places:
/// there the value goes into the game's memory, as on a console, and the translated game plays on unchanged (the setting has no effect). The packs'
/// code itself is not touched: Retro WFC lets a pack in by its code's hash, and the native version reports the one of the code it was made from.
/// </summary>
public static class PackWrites
{
    private const string Guard = "    if (IsKnownBaseRelLoaderWrite(*hit)) {";

    /// <summary>Makes the workspace's runtime allow writes to these places of the game, and no others.</summary>
    public static void Allow(string workspace, IReadOnlyCollection<uint> addresses)
    {
        var file = Path.Combine(workspace, "runtime", "src", "recomp_mod_loader.cpp");
        var original = file + ".original";
        if (!File.Exists(original))
            File.Copy(file, original);
        var text = Allowing(File.ReadAllText(original), addresses);
        // An unchanged file keeps its time, so nothing is compiled again for it
        if (File.ReadAllText(file) != text)
            File.WriteAllText(file, text);
    }

    public static string Allowing(string source, IReadOnlyCollection<uint> addresses)
    {
        if (addresses.Count == 0)
            return source;
        if (source.Split(Guard).Length != 2)
            throw new InvalidDataException("WiiCompiled's guard against writes into the game's instructions isn't where it was.");
        var places = string.Join(
            " || ",
            addresses
                .Select(address => address & ~3u)
                .Distinct()
                .Order()
                .Select(address => string.Create(CultureInfo.InvariantCulture, $"(address & ~3u) == 0x{address:X8}u"))
        );
        return source.Replace(
            Guard,
            $"    // Luminous & Classic Launcher: the packs' own stores (PackWrites.cs)\n    if ({places}) {{\n        return false;\n    }}\n\n{Guard}"
        );
    }
}
