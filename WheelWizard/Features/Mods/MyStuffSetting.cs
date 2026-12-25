using System.Buffers.Binary;
using System.IO.Abstractions;
using WheelWizard.CustomDistributions;
using WheelWizard.Dolphin.Paths;
using WheelWizard.Native;
using WheelWizard.Settings;

namespace WheelWizard.Mods;

/// <summary>The game's own setting, on its Other page: which of the two My Stuff folders it looks into.</summary>
public enum MyStuffMode
{
    Off,
    FromPack,
    Ctgp,
    CtgpMusicOnly,
}

public interface IMyStuffSetting
{
    /// <summary>
    /// What the setting is in the game that Play starts (Dolphin or the native version). <see langword="null"/>: unknown, mostly
    /// because the pack was never started there; it makes its settings file then.
    /// </summary>
    MyStuffMode? Read(PackDefinition pack);

    /// <summary>Sets it to "From Pack". Only while the game is closed: it writes all of its settings back.</summary>
    OperationResult TurnOn(PackDefinition pack);
}

/// <summary>
/// Reads and writes one byte of the pack's Settings.pul: the packs' code keeps it in the third scroller of the second menu page
/// (SETTINGMENU2_SCROLL_MYSTUFF). The file has no checksum.
/// </summary>
public sealed class MyStuffSetting(IDolphinPaths dolphin, INativeBuildService native, ISettingsManager settings, IFileSystem files)
    : IMyStuffSetting
{
    private const uint FileMagic = 0x50554C50; // "PULP"
    private const uint PagesMagic = 0x50414745; // "PAGE"
    private const uint FileVersion = 4;
    private const int PagesHeaderSize = 0x14;
    private const int PageSize = 12;
    private const int Menu2Page = 5;
    private const int MyStuffInPage = 6 + 2;

    // The last byte of the "MISC" section's extra settings. Its top bit says that the My Stuff byte is not a leftover of an old beta.
    private const int MovedInMisc = 0xC + 0x50 - 1;
    private const byte MovedMyStuff = 1 << 7;

    public MyStuffMode? Read(PackDefinition pack)
    {
        try
        {
            var path = GetPath(pack);
            if (!files.File.Exists(path))
                return null;
            var content = files.File.ReadAllBytes(path);
            return FindByte(content) is { } at && content[at] <= (byte)MyStuffMode.CtgpMusicOnly ? (MyStuffMode)content[at] : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public OperationResult TurnOn(PackDefinition pack) =>
        TryCatch(() =>
        {
            using var file = files.File.Open(GetPath(pack), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var content = new byte[file.Length];
            file.ReadExactly(content);
            file.Position = FindByte(content) ?? throw new IOException(t("mods.game_settings_unknown"));
            file.WriteByte((byte)MyStuffMode.FromPack);
        });

    private string GetPath(PackDefinition pack)
    {
        var nand = NativePlay.IsChosen(settings, native, pack) ? native.NandFolderPath : dolphin.WiiFolderPath;
        return files.Path.Combine(nand, "shared2", "Pulsar", pack.NandFolder, "Settings.pul");
    }

    private static int? FindByte(ReadOnlySpan<byte> file)
    {
        if (Number(file, 0) != FileMagic || Number(file, 4) != FileVersion)
            return null;
        var pages = Number(file, 0x10);
        var misc = Number(file, 0x14);
        if (
            pages > file.Length
            || misc > file.Length
            || Number(file, (int)pages) != PagesMagic
            || Number(file, (int)pages + 0xC) <= Menu2Page
        )
            return null;
        var moved = (int)misc + MovedInMisc;
        var at = (int)pages + PagesHeaderSize + Menu2Page * PageSize + MyStuffInPage;
        return moved < file.Length && at < file.Length && (file[moved] & MovedMyStuff) != 0 ? at : null;
    }

    private static uint Number(ReadOnlySpan<byte> file, int at) =>
        at >= 0 && at + 4 <= file.Length ? BinaryPrimitives.ReadUInt32BigEndian(file[at..]) : 0;
}
