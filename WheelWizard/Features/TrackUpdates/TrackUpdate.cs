using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace WheelWizard.TrackUpdates;

/// <summary>A file of a track update.</summary>
/// <param name="Path">On the game's disc: <c>/Race/Course/300.szs</c>.</param>
/// <param name="Sha256">Lower-case hex.</param>
/// <param name="Since">The number of the track update that brought it, or took it away.</param>
/// <param name="IsGone">The pack has no such file any more.</param>
public sealed record TrackUpdateFile(string Path, string Sha256, long Size, int Since, bool IsGone);

/// <summary>
/// One update of a pack's tracks, arenas and cups, as its project managers publish them between two betas. The room server hands it out as
/// one signed file: a root, its signature, and the list of everything that differs from the tracks of the beta they all start from. The
/// game reads the very same file (PulsarEngine/Tracks/TrackUpdate.hpp in the packs' source).
/// </summary>
public sealed partial record TrackUpdate
{
    private const int RootSize = 0x80,
        SignatureSize = 256,
        ListHeaderSize = 0x20,
        CertificateSize = 0x250,
        FileSize = 0x60;

    public required int Number { get; init; }

    /// <summary>The oldest track update a pack may have to take this one.</summary>
    public required int Oldest { get; init; }

    /// <summary>The oldest beta whose game can use it.</summary>
    public required int OldestBeta { get; init; }

    public required IReadOnlyList<TrackUpdateFile> Files { get; init; }

    /// <summary>What people read: the pack decides (<see cref="CustomDistributions.PackDefinition.NameOfTracks"/>).</summary>
    public string Name
    {
        get => field ?? NameOf(Number);
        init;
    }

    public static string NameOf(int number) => $"Track Update {number}";

    /// <summary>What a pack on this computer is: "Beta 159", or "Beta 159, Track Update 4".</summary>
    public static string WithBeta(string beta, int number) => number > 0 ? $"{beta}, {NameOf(number)}" : beta;

    /// <summary>
    /// Takes the server's file only if every signature in it is right: the pack's owner signed the project manager's certificate, and
    /// that project manager signed the update.
    /// </summary>
    /// <param name="trustedKeys">The game's (<see cref="FindTrustedKeys"/>); the owner's is one of them.</param>
    public static OperationResult<TrackUpdate> Read(byte[] blob, IReadOnlyList<byte[]> trustedKeys)
    {
        const string damaged = "The new tracks' list is damaged.";
        try
        {
            ReadOnlySpan<byte> root = blob.AsSpan(0, RootSize),
                signature = blob.AsSpan(RootSize, SignatureSize),
                list = blob.AsSpan(RootSize + SignatureSize);
            if (
                !root.StartsWith("LUTR"u8)
                || U16(root, 4) != 1
                || U32(root, 0x1C) != list.Length
                || !SHA256.HashData(list).AsSpan().SequenceEqual(root.Slice(0x20, 32))
            )
                return Fail(damaged);
            var count = U16(list, 6);
            var certificateSize = (int)U32(list, 0x10);
            if (
                !list.StartsWith("LUTL"u8)
                || U16(list, 4) != 1
                || U32(list, 8) != U32(root, 0xC)
                || certificateSize != CertificateSize + SignatureSize
            )
                return Fail(damaged);

            var certificate = list.Slice(ListHeaderSize, certificateSize);
            if (!certificate.StartsWith("LUTC"u8) || U32(certificate, 8) != U32(root, 8))
                return Fail(damaged);
            var isOwners = false;
            foreach (var key in trustedKeys)
                isOwners |= IsSigned(certificate[..CertificateSize], certificate[CertificateSize..], key);
            if (!isOwners || !IsSigned(root, signature, FromWords(certificate.Slice(0x44, 256))))
                return Fail("The new tracks aren't signed by one of the pack's project managers.");

            var files = new List<TrackUpdateFile>(count);
            for (var i = 0; i < count; i++)
            {
                var entry = list.Slice(ListHeaderSize + certificateSize + i * FileSize, FileSize);
                var path = Text(entry[0x2C..]);
                if (!KnownPath().IsMatch(path))
                    return Fail($"The new tracks have a file with an unexpected name: {path}");
                files.Add(
                    new(
                        path,
                        Convert.ToHexStringLower(entry[..32]),
                        U32(entry, 0x20),
                        (int)U32(entry, 0x24),
                        entry[0x28] == 2 || U32(entry, 0x20) == 0
                    )
                );
            }

            return Ok(
                new TrackUpdate
                {
                    Number = (int)U32(root, 0xC),
                    Oldest = (int)U32(root, 0x14),
                    OldestBeta = (int)U32(root, 0x18),
                    Files = files,
                }
            );
        }
        catch (ArgumentException)
        {
            return Fail(damaged); // cut off
        }
    }

    /// <summary>The only files a track update can touch. A name can't leave its folder.</summary>
    [GeneratedRegex(
        @"^(/Binaries/(Config|Arenas|CupIcons)\.pul|/Binaries/Tracks\.txt|/Race/Course/[^/\\:*?""<>|\x00-\x1F]{1,34}\.szs|/Experts/[0-9]{1,4}(_v[0-9]{1,2})?_(150|200)F?\.rkg|/sound/strm/[^/\\:*?""<>|\x00-\x1F]{1,30}_[nf]\.brstm)$"
    )]
    private static partial Regex KnownPath();

    private static readonly (string Disc, string Folder)[] Folders =
    [
        ("/Binaries/", "Binaries/"),
        ("/Race/Course/", "Tracks/"),
        ("/Experts/", "Ghosts/Experts/"),
        ("/sound/strm/", "CTBRSTM/"),
    ];

    /// <summary>Where the pack's folder has a file of the disc: <c>/Race/Course/1.szs</c> is <c>Tracks/1.szs</c>.</summary>
    public static string InPackFolder(string path)
    {
        var (disc, folder) = Folders.First(pair => path.StartsWith(pair.Disc, StringComparison.Ordinal));
        return folder + path[disc.Length..];
    }

    private static bool IsSigned(ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature, byte[] modulus)
    {
        using var rsa = RSA.Create(new RSAParameters { Modulus = modulus, Exponent = [1, 0, 1] });
        return rsa.VerifyData(data, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    }

    private static int U16(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt16BigEndian(data[at..]);

    private static uint U32(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt32BigEndian(data[at..]);

    private static string Text(ReadOnlySpan<byte> data) =>
        Encoding.Latin1.GetString(data.IndexOf((byte)0) is >= 0 and var end ? data[..end] : data);

    /// <summary>A number the game keeps in 64 words, the lowest first, as .NET wants it: the highest byte first.</summary>
    private static byte[] FromWords(ReadOnlySpan<byte> words)
    {
        var number = new byte[words.Length];
        for (var i = 0; i < words.Length; i += 4)
            words.Slice(i, 4).CopyTo(number.AsSpan(words.Length - 4 - i));
        return number;
    }

    /// <summary>
    /// The keys that the installed pack's own game trusts, out of its CodeR.pul: so the launcher never believes anybody the game wouldn't.
    /// The code has them as the RSA functions of the game's SDK want them: -1/n modulo 2^32, n, and 2^4096 modulo n. Nothing else in there
    /// can fit that. One is the pack owner's; Retro WFC's, for the code its login server sends, is another.
    /// </summary>
    public static IReadOnlyList<byte[]> FindTrustedKeys(ReadOnlySpan<byte> code)
    {
        const int words = 64,
            size = 4 + 2 * 4 * words;
        var keys = new List<byte[]>();
        for (var at = 0; at + size <= code.Length; at += 4)
        {
            var inverse = U32(code, at);
            if ((inverse & 1) == 0 || unchecked(inverse * U32(code, at + 4)) != uint.MaxValue)
                continue;
            var modulus = FromWords(code.Slice(at + 4, 4 * words));
            if (modulus[0] < 0x80)
                continue;
            var n = new BigInteger(modulus, isUnsigned: true, isBigEndian: true);
            var square = new BigInteger(FromWords(code.Slice(at + 4 + 4 * words, 4 * words)), isUnsigned: true, isBigEndian: true);
            // each is there once for each region's disc
            if (BigInteger.ModPow(2, 2 * 32 * words, n) == square && !keys.Any(key => key.AsSpan().SequenceEqual(modulus)))
                keys.Add(modulus);
        }

        return keys;
    }
}
