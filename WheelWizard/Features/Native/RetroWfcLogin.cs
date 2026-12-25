using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using WheelWizard.CustomDistributions;

namespace WheelWizard.Native;

/// <summary>The server's login code for one disc, checked, in a file.</summary>
public sealed record RetroWfcLoginCode(string File, string Sha256);

public interface IRetroWfcLogin
{
    /// <summary>
    /// The login code Retro WFC gives this disc now, or null when the server can't be reached or what it sent isn't its own.
    /// It is kept in <paramref name="folder"/>.
    /// </summary>
    Task<RetroWfcLoginCode?> FetchAsync(string gameId, string folder, TimeSpan timeout, CancellationToken cancellationToken = default);

    /// <summary>The login code kept there earlier, if it is still a good one.</summary>
    RetroWfcLoginCode? Kept(string gameId, string folder);
}

/// <summary>
/// Retro WFC's login code ("payload"). On a console or in Dolphin the pack downloads it at every login, checks its signature and runs it. A program
/// translated beforehand can't run downloaded code, so the native version has it built in: the launcher downloads it from the same server, checks
/// the same signature, and WiiCompiled's translator turns it into a part of the program, as it does for the mod it was made for. The address and
/// the server's public key are the ones in WiiCompiled (<c>WiiCompiled.Setup.Common/RetroWfcPayload.cs</c>, GPL-3.0, by patchzyy).
/// </summary>
public sealed class RetroWfcLogin(IHttpClientFactory clients) : IRetroWfcLogin
{
    public const string ClientName = "retro-wfc-login";

    private const int MaximumSize = 1024 * 1024;
    private const int SignatureOffset = 0x10;
    private const int SignedFrom = 0x110;
    private const int GameOffset = 0x138;
    private const int GameLength = 12;
    private const int MinimumSize = GameOffset + GameLength;

    private static readonly byte[] ServerKey = Convert.FromHexString(
        "e6e6ce416f350422cbe26c36a67eba613dddcd27d79afd077dcc593e5319eaa6"
            + "080293400033876d3dbdfda12c15f46ac8e4f5b40c56e7b5f67e91647d618cb9"
            + "99c041581b86d103bd7723fceac03ad3ad5134bf611cd47dc527002596821e94"
            + "1c9470938fea07238a84767323e4a610bd996465e59d04dae4febd915c96fc07"
            + "39e4e818300829d78f3f2275e1f3fbd2507f1bde74f24a5285e61007b959a583"
            + "b4820d75eca76680866efe5d79590b82c3577b796155899530e305b94b4ceef4"
            + "428644b719df3d8540c9588f5bb02d83d3938255d1a1e073d3408163ff93a615"
            + "a2106a03923a397aad6a29ebb43031ed06de1575c8ee2b54678fa059e025f455"
    );

    /// <summary>What the server calls the disc: <c>RMCPD00</c> for <c>RMCP01</c>.</summary>
    public static string ServerGame(string gameId) => gameId[..4] + "D00";

    public static string Url(string gameId) => $"https://rwfc.net/api/wfc/payload?g={ServerGame(gameId)}";

    public async Task<RetroWfcLoginCode?> FetchAsync(
        string gameId,
        string folder,
        TimeSpan timeout,
        CancellationToken cancellationToken = default
    )
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            using var client = clients.CreateClient(ClientName);
            using var response = await client.GetAsync(Url(gameId), HttpCompletionOption.ResponseHeadersRead, limit.Token);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength is > MaximumSize)
                return null;
            await using var stream = await response.Content.ReadAsStreamAsync(limit.Token);
            var code = new MemoryStream();
            var buffer = new byte[16 * 1024];
            int read;
            while ((read = await stream.ReadAsync(buffer, limit.Token)) > 0)
            {
                if (code.Length + read > MaximumSize)
                    return null;
                code.Write(buffer, 0, read);
            }
            var bytes = code.ToArray();
            if (!IsGenuine(bytes, gameId))
                return null;
            Directory.CreateDirectory(folder);
            var file = FileOf(gameId, folder);
            if (!File.Exists(file) || !File.ReadAllBytes(file).AsSpan().SequenceEqual(bytes))
                File.WriteAllBytes(file, bytes);
            return new(file, Convert.ToHexStringLower(SHA256.HashData(bytes)));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public RetroWfcLoginCode? Kept(string gameId, string folder)
    {
        try
        {
            var file = FileOf(gameId, folder);
            if (!File.Exists(file))
                return null;
            var bytes = File.ReadAllBytes(file);
            return IsGenuine(bytes, gameId) ? new(file, Convert.ToHexStringLower(SHA256.HashData(bytes))) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Whether this is a whole login code for the disc, signed by the server. Consoles make the same check before they run it.</summary>
    public static bool IsGenuine(byte[] code, string gameId, RSAParameters? key = null)
    {
        if (
            code.Length < MinimumSize
            || !code.AsSpan(0, 12).SequenceEqual("WWFC/Payload"u8)
            || BinaryPrimitives.ReadUInt32BigEndian(code.AsSpan(0x0C)) != code.Length
            || Encoding.ASCII.GetString(code, GameOffset, GameLength).TrimEnd('\0') != ServerGame(gameId)
        )
            return false;
        using var rsa = RSA.Create();
        rsa.ImportParameters(key ?? new RSAParameters { Modulus = ServerKey, Exponent = [1, 0, 1] });
        return rsa.VerifyData(
            code.AsSpan(SignedFrom),
            code.AsSpan(SignatureOffset, SignedFrom - SignatureOffset),
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1
        );
    }

    private static string FileOf(string gameId, string folder) => Path.Combine(folder, $"payload.{ServerGame(gameId)}.bin");
}
