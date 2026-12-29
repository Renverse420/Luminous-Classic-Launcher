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
}
