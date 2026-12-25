using System.Net;
using Microsoft.Extensions.DependencyInjection;
using WheelWizard.ApplicationData;
using WheelWizard.Mods.GameBanana;

namespace WheelWizard.Test.Features.Mods;

public class ModPicturesTests
{
    [Theory]
    [InlineData(1000, true)]
    [InlineData(ModPictures.MaxBytes + 1, false)]
    public async Task Picture_IsReadUpToALimit_AndOnlyOnce(int size, bool isUsed)
    {
        // Without a length up front: the server doesn't have to tell.
        var server = new Server(() => new StreamContent(new Endless(size)));
        var location = Substitute.For<IApplicationDataLocation>();
        location.DirectoryPath.Returns(Path.GetTempPath());
        var services = new ServiceCollection();
        services.AddWheelWizardServices(location);
        services.AddHttpClient(ModPictures.ClientName).ConfigurePrimaryHttpMessageHandler(() => server);
        await using var provider = services.BuildServiceProvider();
        var pictures = provider.GetRequiredService<IModPictures>();

        var first = await pictures.GetAsync("https://images.gamebanana.com/a.jpg");
        var second = await pictures.GetAsync("https://images.gamebanana.com/a.jpg");

        Assert.Equal(isUsed ? size : null, first?.Length);
        Assert.Same(first, second);
        Assert.Equal(isUsed ? 1 : 2, server.Asked);
    }

    [Fact]
    public async Task Picture_ThatIsMissing_IsNoError()
    {
        var clients = Substitute.For<IHttpClientFactory>();
        clients.CreateClient(ModPictures.ClientName).Returns(_ => new HttpClient(new Server(null)));
        var pictures = new ModPictures(clients, Microsoft.Extensions.Logging.Abstractions.NullLogger<ModPictures>.Instance);

        Assert.Null(await pictures.GetAsync("https://images.gamebanana.com/a.jpg"));
    }

    private sealed class Server(Func<HttpContent>? content) : HttpMessageHandler
    {
        public int Asked { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked++;
            return Task.FromResult(
                content is null
                    ? new HttpResponseMessage(HttpStatusCode.NotFound)
                    : new HttpResponseMessage(HttpStatusCode.OK) { Content = content() }
            );
        }
    }

    /// <summary>A number of zeros whose length nobody can ask for.</summary>
    private sealed class Endless(int size) : Stream
    {
        private int _left = size;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            count = Math.Min(count, _left);
            Array.Clear(buffer, offset, count);
            _left -= count;
            return count;
        }

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
