using System.Buffers.Binary;
using System.IO.Abstractions;
using WheelWizard.DiscImages;
using WheelWizard.Settings;
using WheelWizard.WiiManagement.MiiManagement.Domain.Mii;

namespace WheelWizard.WiiManagement.MiiManagement;

public interface IDefaultMiiLibrary
{
    /// <summary>One of the six Miis Mario Kart Wii brings itself, for a license made without a Mii of the player's own.</summary>
    OperationResult<Mii> Get(uint miiId);
}

/// <summary>
/// Reads the game's own Miis out of its main program, once per game file (also when it has none). They are in no Mii
/// file: the save only holds their ids.
/// </summary>
public sealed class DefaultMiiLibrary(ISettingsManager settings, IDiscImageService discImages, IFileSystem fileSystem) : IDefaultMiiLibrary
{
    private const uint FirstId = 0x80000000;
    private const uint Count = 6;
    private const uint DefaultSystemId = 0xECFF82D2;
    private const int IdOffset = 0x18;

    private readonly object _lock = new();
    private (string Path, long Length, DateTime LastWrite, OperationResult<byte[][]> Result)? _cache;

    /// <summary>Whether these ids, from a license, are those of one of the game's own Miis.</summary>
    public static bool IsDefault(uint miiId, uint systemId) => systemId == DefaultSystemId && miiId - FirstId < Count;

    public OperationResult<Mii> Get(uint miiId)
    {
        if (!IsDefault(miiId, DefaultSystemId))
            return Fail("This is not one of the game's own Miis.");

        var miis = Load();
        // A new Mii each time: callers may change the one they get.
        return miis.IsFailure ? miis.Error : MiiSerializer.Deserialize(miis.Value[miiId - FirstId]);
    }

    private OperationResult<byte[][]> Load()
    {
        var path = settings.Get<string>(settings.GAME_LOCATION);
        if (string.IsNullOrWhiteSpace(path))
            return Fail("The game's own Miis are read from Mario Kart Wii, but no game file is set.");

        lock (_lock)
        {
            var file = fileSystem.FileInfo.New(path);
            if (!file.Exists)
                return Fail($"Game file not found: {path}");
            if (_cache is { } cached && cached.Path == path && cached.Length == file.Length && cached.LastWrite == file.LastWriteTimeUtc)
                return cached.Result;

            var program = discImages.ReadMainProgram(path);
            var result = program.IsFailure ? program.Error : Find(program.Value);
            _cache = (path, file.Length, file.LastWriteTimeUtc, result);
            return result;
        }
    }

    // Their place differs per region, so look for their ids; each is a whole Mii as the Mii file has them.
    private static OperationResult<byte[][]> Find(byte[] program)
    {
        var miis = new byte[Count][];
        var ids = new byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(ids.AsSpan(4), DefaultSystemId);
        for (var index = 0; index < Count; index++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(ids, FirstId + (uint)index);
            var start = program.AsSpan().IndexOf(ids) - IdOffset;
            if (start < 0 || start + MiiSerializer.MiiBlockSize > program.Length)
                return Fail("The game file doesn't have the game's own Miis.");
            miis[index] = program.AsSpan(start, MiiSerializer.MiiBlockSize).ToArray();
        }

        return miis;
    }
}
