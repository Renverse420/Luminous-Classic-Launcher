using System.Buffers.Binary;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using WheelWizard.Native;

namespace WheelWizard.Test.Features.Native;

public class RetroWfcLoginTests
{
    private static byte[] Code(RSA key, string game = "RMCPD00", int size = 0x400)
    {
        var code = new byte[size];
        "WWFC/Payload"u8.CopyTo(code);
        BinaryPrimitives.WriteUInt32BigEndian(code.AsSpan(0x0C), (uint)size);
        Encoding.ASCII.GetBytes(game).CopyTo(code, 0x138);
        key.SignData(code.AsSpan(0x110), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1).CopyTo(code, 0x10);
        return code;
    }

    [Fact]
    public void OnlyTheServersWholeCode_ForThisDisc_IsTaken()
    {
        using var key = RSA.Create(2048);
        var server = key.ExportParameters(false);
        var code = Code(key);
        Assert.True(RetroWfcLogin.IsGenuine(code, "RMCP01", server));
        Assert.True(RetroWfcLogin.IsGenuine(Code(key, "RMCKD00"), "RMCK01", server));
        Assert.False(RetroWfcLogin.IsGenuine(code, "RMCE01", server)); // another disc's
        Assert.False(RetroWfcLogin.IsGenuine(code, "RMCP01")); // signed by somebody else
        Assert.False(RetroWfcLogin.IsGenuine(code[..^4], "RMCP01", server)); // cut off
        Assert.False(RetroWfcLogin.IsGenuine([], "RMCP01", server));
        Assert.False(RetroWfcLogin.IsGenuine("<html>busy</html>"u8.ToArray(), "RMCP01", server));
        code[0x200] ^= 1; // one bit changed on the way
        Assert.False(RetroWfcLogin.IsGenuine(code, "RMCP01", server));
    }

    [Theory]
    [InlineData("RMCP01", "https://rwfc.net/api/wfc/payload?g=RMCPD00")]
    [InlineData("RMCK01", "https://rwfc.net/api/wfc/payload?g=RMCKD00")]
    public void Address_IsTheDiscs(string game, string url) => Assert.Equal(url, RetroWfcLogin.Url(game));

    private sealed class Server(Func<HttpResponseMessage> answer) : HttpMessageHandler, IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(answer());
    }

    [Fact]
    public async Task NoAnswer_AWrongOne_OrARedirect_GivesNoCode_AndKeepsNothing()
    {
        var folder = Directory.CreateTempSubdirectory("login-code-").FullName;
        try
        {
            using var stranger = RSA.Create(2048);
            Func<HttpResponseMessage>[] answers =
            [
                () => throw new HttpRequestException("no connection"),
                () => throw new TaskCanceledException("too slow"),
                () => new(HttpStatusCode.ServiceUnavailable),
                () => new(HttpStatusCode.Found) { Headers = { Location = new("https://example.org/") } },
                () => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Code(stranger)) },
                () => new(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[2 * 1024 * 1024]) },
            ];
            foreach (var answer in answers)
                Assert.Null(await new RetroWfcLogin(new Server(answer)).FetchAsync("RMCP01", folder, TimeSpan.FromSeconds(5)));
            Assert.Empty(Directory.GetFiles(folder));
            Assert.Null(new RetroWfcLogin(new Server(answers[0])).Kept("RMCP01", folder));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Runtime_AllowsThePacksStores_AndNoOthers()
    {
        const string source =
            "bool Handle() {\n    if (IsKnownBaseRelLoaderWrite(*hit)) {\n        return false;\n    }\n    Report();\n}\n";
        var changed = PackWrites.Allowing(source, [0x8016FBA0, 0x8016FBA2, 0x8016A000]);
        Assert.Contains("if ((address & ~3u) == 0x8016A000u || (address & ~3u) == 0x8016FBA0u) {\n        return false;", changed);
        Assert.EndsWith(source[source.IndexOf("    if", StringComparison.Ordinal)..], changed);
        Assert.Equal(source, PackWrites.Allowing(source, []));
        Assert.Throws<InvalidDataException>(() => PackWrites.Allowing("bool Handle() {}", [0x8016FBA0]));
    }

    private const string Bind =
        "        sockaddr_in addr = Read();\n        const int ret = (cmd == IOCTL_SO_BIND)\n            ? bind() : connect();\n";

    [Theory]
    [InlineData("RMCP01", "0x8038630Cu")]
    [InlineData("RMCE01", "0x80381F8Cu")]
    [InlineData("RMCJ01", "0x80385C8Cu")]
    [InlineData("RMCK01", "0x8037432Cu")]
    public void Runtime_KeepsTheServersPort_ForPlayersWhoAreLoggedIn(string gameId, string matchmaking)
    {
        var changed = LoginCodePort.OnlyAfterLogin(Bind, gameId);
        Assert.Contains($"Memory::Read32({matchmaking})", changed);
        Assert.StartsWith("        sockaddr_in addr = Read();\n        // Luminous", changed);
        Assert.EndsWith("        }\n        const int ret = (cmd == IOCTL_SO_BIND)\n            ? bind() : connect();\n", changed);
        Assert.Throws<InvalidDataException>(() => LoginCodePort.OnlyAfterLogin("int Bind();", gameId));
        Assert.Throws<InvalidDataException>(() => LoginCodePort.OnlyAfterLogin(Bind, "RMCX01"));
    }

    [Fact]
    public void Runtime_HasItsSocketsBack_WithoutTheLoginCode()
    {
        var workspace = Directory.CreateTempSubdirectory("login-port-").FullName;
        try
        {
            var file = Path.Combine(workspace, "runtime", "src", "hle", "net", "network_socket.cpp");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, Bind);
            LoginCodePort.Set(workspace, "RMCP01", withLogin: false);
            Assert.Single(Directory.GetFiles(Path.GetDirectoryName(file)!));
            LoginCodePort.Set(workspace, "RMCP01", withLogin: true);
            Assert.Contains("22000", File.ReadAllText(file));
            LoginCodePort.Set(workspace, "RMCP01", withLogin: false);
            Assert.Equal(Bind, File.ReadAllText(file));
        }
        finally
        {
            Directory.Delete(workspace, recursive: true);
        }
    }

    [Fact]
    public void Runtime_IsPutBack_WhenNothingIsStoredAnymore()
    {
        var workspace = Directory.CreateTempSubdirectory("pack-writes-").FullName;
        try
        {
            var file = Path.Combine(workspace, "runtime", "src", "recomp_mod_loader.cpp");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            const string source = "    if (IsKnownBaseRelLoaderWrite(*hit)) {\n    }\n";
            File.WriteAllText(file, source);
            PackWrites.Allow(workspace, [0x8016FBA0]);
            Assert.Contains("0x8016FBA0u", File.ReadAllText(file));
            PackWrites.Allow(workspace, []);
            Assert.Equal(source, File.ReadAllText(file));
        }
        finally
        {
            Directory.Delete(workspace, recursive: true);
        }
    }
}
