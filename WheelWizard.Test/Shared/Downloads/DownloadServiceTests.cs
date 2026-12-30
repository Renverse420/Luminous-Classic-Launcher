using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Logging.Abstractions;
using Testably.Abstractions.Testing;
using WheelWizard.Shared.Downloads;
using WheelWizard.Shared.MessageTranslations;

namespace WheelWizard.Test.Shared.Downloads;

public sealed class DownloadServiceTests
{
    private readonly MockFileSystem _files = new();
    private readonly string _destination = Path.GetFullPath("downloads/archive.zip");

    [Fact]
    public async Task DiskFullIsAWarningAndPreservesExistingFiles()
    {
        _files.Directory.CreateDirectory(Path.GetDirectoryName(_destination)!);
        _files.File.WriteAllBytes(_destination, [9]);
        var service = Create((_, _) => throw new IOException("disk", unchecked((int)0x80070070)));
        var result = await service.DownloadAsync("https://example.test/file", _destination, true);

        Assert.True(result.IsFailure);
        Assert.NotNull(result.Error.MessageTranslation);
        Assert.Equal(new byte[] { 9 }, _files.File.ReadAllBytes(_destination));
    }

    [Fact]
    public async Task HeaderTimeoutIsNotReportable()
    {
        var service = Create((_, _) => throw new TaskCanceledException("timeout", new TimeoutException()));
        var result = await service.DownloadAsync("https://example.test/file", _destination, true);
        Assert.True(result.IsFailure);
        Assert.Equal(MessageTranslation.Warning_DownloadInterrupted, result.Error.MessageTranslation);
    }

    [Fact]
    public async Task TruncatedResponsesCannotReplaceTheDestination()
    {
        _files.Directory.CreateDirectory(Path.GetDirectoryName(_destination)!);
        _files.File.WriteAllBytes(_destination, [9]);
        var attempts = 0;
        var service = Create(
            (_, _) =>
            {
                attempts++;
                var response = Response([1]);
                response.Content.Headers.ContentLength = 2;
                return Task.FromResult(response);
            }
        );
        var result = await service.DownloadAsync("https://example.test/file", _destination, true);
        Assert.True(attempts > 1);
        Assert.True(result.IsFailure);
        Assert.Equal(MessageTranslation.Warning_DownloadInterrupted, result.Error.MessageTranslation);
        Assert.Equal(new byte[] { 9 }, _files.File.ReadAllBytes(_destination));
        Assert.Single(_files.Directory.GetFiles(Path.GetDirectoryName(_destination)!));
    }

    [Fact]
    public async Task Download_UsesExactPathAndReportsBytes()
    {
        var progress = new List<DownloadProgress>();
        var service = Create((_, _) => Task.FromResult(Response([1, 2, 3])));
        var result = await service.DownloadAsync("https://example.test/file", _destination, true, new Reporter(progress.Add));

        Assert.True(result.IsSuccess);
        Assert.Equal(_destination, result.Value);
        Assert.Equal(new byte[] { 1, 2, 3 }, _files.File.ReadAllBytes(result.Value));
        Assert.Equal(3, progress[^1].BytesReceived);
        Assert.Equal(100, progress[^1].Percentage);
        Assert.Single(_files.Directory.GetFiles(Path.GetDirectoryName(_destination)!));
    }

    [Fact]
    public async Task Download_RetriesHttpFailure_ThenSucceeds()
    {
        var attempts = 0;
        var service = Create(
            (_, _) => Task.FromResult(++attempts == 1 ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : Response([4]))
        );

        var result = await service.DownloadAsync("https://example.test/file", _destination, true);

        Assert.True(result.IsSuccess);
        Assert.Equal(2, attempts);
        Assert.Equal(new byte[] { 4 }, _files.File.ReadAllBytes(_destination));
    }

    [Fact]
    public async Task Download_FailurePreservesExistingDestination()
    {
        _files.Directory.CreateDirectory(Path.GetDirectoryName(_destination)!);
        _files.File.WriteAllBytes(_destination, [9]);
        var attempts = 0;
        var service = Create(
            (_, _) =>
            {
                attempts++;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            }
        );

        var result = await service.DownloadAsync("https://example.test/file", _destination, true);

        Assert.True(result.IsFailure);
        Assert.Equal(2, attempts);
        Assert.Equal(new byte[] { 9 }, _files.File.ReadAllBytes(_destination));
        Assert.Single(_files.Directory.GetFiles(Path.GetDirectoryName(_destination)!));
    }

    [Fact]
    public async Task Download_CancellationPreservesExistingDestinationAndDoesNotRetry()
    {
        _files.Directory.CreateDirectory(Path.GetDirectoryName(_destination)!);
        _files.File.WriteAllBytes(_destination, [9]);
        using var cancellation = new CancellationTokenSource();
        var attempts = 0;
        var service = Create(
            (_, token) =>
            {
                attempts++;
                cancellation.Cancel();
                return Task.FromCanceled<HttpResponseMessage>(token);
            }
        );

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.DownloadAsync("https://example.test/file", _destination, true, cancellationToken: cancellation.Token)
        );

        Assert.Equal(1, attempts);
        Assert.Equal(new byte[] { 9 }, _files.File.ReadAllBytes(_destination));
        Assert.Single(_files.Directory.GetFiles(Path.GetDirectoryName(_destination)!));
    }

    [Fact]
    public async Task Download_ResolvesServerFilenameAndRedirectExtension()
    {
        var service = Create(
            (_, _) =>
            {
                var response = Response([1]);
                response.Content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment") { FileName = "release" };
                response.RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://cdn.example.test/release.7z");
                return Task.FromResult(response);
            }
        );

        var result = await service.DownloadAsync("https://example.test/file", _destination);

        Assert.True(result.IsSuccess);
        Assert.Equal(Path.Combine(Path.GetDirectoryName(_destination)!, "release.7z"), result.Value);
    }

    [Fact]
    public async Task Download_DiscardsServerDirectoriesAndStaysInsideDestinationFolder()
    {
        var service = Create(
            (_, _) =>
            {
                var response = Response([1]);
                response.Content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment")
                {
                    FileName = "../outside.zip",
                };
                return Task.FromResult(response);
            }
        );

        var result = await service.DownloadAsync("https://example.test/file", _destination);

        Assert.True(result.IsSuccess);
        Assert.Equal(Path.Combine(Path.GetDirectoryName(_destination)!, "outside.zip"), result.Value);
        Assert.False(_files.File.Exists(Path.GetFullPath("outside.zip")));
    }

    [Fact]
    public async Task Download_CancellationDuringWriteRemovesPartialFile()
    {
        _files.Directory.CreateDirectory(Path.GetDirectoryName(_destination)!);
        _files.File.WriteAllBytes(_destination, [9]);
        using var cancellation = new CancellationTokenSource();
        var service = Create((_, _) => Task.FromResult(Response(new byte[20000])));
        var progress = new Reporter(value =>
        {
            if (value.BytesReceived > 0)
                cancellation.Cancel();
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.DownloadAsync("https://example.test/file", _destination, true, progress, cancellation.Token)
        );

        Assert.Equal(new byte[] { 9 }, _files.File.ReadAllBytes(_destination));
        Assert.Single(_files.Directory.GetFiles(Path.GetDirectoryName(_destination)!));
    }

    /// <summary>The other side is gone without a word, as after this computer has slept: the download is tried again, and goes on where it was.</summary>
    [Fact]
    public async Task SilentConnection_IsLeft_AndTheDownloadGoesOn()
    {
        var server = new Server([1, 2, 3, 4, 5, 6, 7]) { ThenSilentAfter = { 3 } };
        var progress = new List<DownloadProgress>();
        var result = await Create(server.Send).DownloadAsync("https://example.test/file", _destination, true, new Reporter(progress.Add));

        Assert.True(result.IsSuccess);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 7 }, _files.File.ReadAllBytes(_destination));
        Assert.Equal(["all", "3-"], server.Asked);
        Assert.Equal([0, 3, 3, 3, 7], progress.Select(value => value.BytesReceived)); // the bar never goes back
        Assert.All(progress, value => Assert.Equal(7, value.TotalBytes));
        Assert.Equal("Retrying... Attempt 2", Assert.Single(progress, value => value.Retrying).RetryNote);
    }

    /// <summary>What a server says that can't go on, or has another file by now. It must never become a mixture of two files.</summary>
    [Theory]
    [InlineData(Answer.WithoutMark, "all all")] // nothing says that it would be the same file
    [InlineData(Answer.WithWeakMark, "all all")]
    [InlineData(Answer.AlwaysAll, "all 3-")]
    [InlineData(Answer.RestOfAnotherFile, "all 3- all")] // GitHub's storage does that
    [InlineData(Answer.RestOfALongerFile, "all 3- all")]
    [InlineData(Answer.NoSuchRest, "all 3- all")]
    public async Task WhenItCantGoOn_ItStartsAgain(Answer answer, string asked)
    {
        var server = new Server([1, 2, 3, 4, 5]) { ThenSilentAfter = { 3 }, Answer = answer };
        var result = await Create(server.Send).DownloadAsync("https://example.test/file", _destination, true);
        Assert.True(result.IsSuccess);
        Assert.Equal(server.File, _files.File.ReadAllBytes(_destination));
        Assert.Equal(asked, string.Join(' ', server.Asked));
    }

    /// <summary>A connection that breaks again and again, but always brings something, comes to the end. One that brings nothing new doesn't.</summary>
    [Fact]
    public async Task OnlyAttemptsThatBringNothing_Count()
    {
        var server = new Server([1, 2, 3, 4, 5, 6, 7]) { ThenSilentAfter = { 1, 1, 1, 1, 1 } };
        Assert.True((await Create(server.Send).DownloadAsync("https://example.test/file", _destination, true)).IsSuccess);
        Assert.Equal(["all", "1-", "2-", "3-", "4-", "5-"], server.Asked);
        Assert.Equal(server.File, _files.File.ReadAllBytes(_destination));

        server = new Server([1, 2, 3, 4, 5, 6, 7]) { ThenSilentAfter = { 1, 1, 0, 0 } };
        var result = await Create(server.Send).DownloadAsync("https://example.test/file", _destination + "2", true);
        Assert.Equal(MessageTranslation.Warning_DownloadInterrupted, result.Error!.MessageTranslation);
        Assert.Equal(["all", "1-", "2-"], server.Asked);
        Assert.Single(_files.Directory.GetFiles(Path.GetDirectoryName(_destination)!));
    }

    [Fact]
    public async Task Cancel_DoesntWaitForASilentConnection()
    {
        using var cancellation = new CancellationTokenSource();
        var server = new Server([1, 2, 3]) { ThenSilentAfter = { 1 } };
        var service = Create(server.Send, silence: TimeSpan.FromMinutes(5));
        var progress = new Reporter(value =>
        {
            if (value.BytesReceived > 0)
                cancellation.CancelAfter(20);
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () =>
                service
                    .DownloadAsync("https://example.test/file", _destination, true, progress, cancellation.Token)
                    .WaitAsync(TimeSpan.FromSeconds(30))
        );
        Assert.Single(server.Asked);
        Assert.Empty(_files.Directory.GetFiles(Path.GetDirectoryName(_destination)!));
    }

    public enum Answer
    {
        TheRest,
        WithoutMark,
        WithWeakMark,
        AlwaysAll,
        RestOfAnotherFile,
        RestOfALongerFile,
        NoSuchRest,
    }

    /// <summary>A server with one file, whose connections go silent.</summary>
    private sealed class Server(byte[] file)
    {
        public byte[] File { get; private set; } = file;
        public Answer Answer { get; init; }
        public List<int> ThenSilentAfter { get; } = [];
        public List<string> Asked { get; } = [];

        public Task<HttpResponseMessage> Send(HttpRequestMessage request, CancellationToken token)
        {
            var from = (int?)request.Headers.Range?.Ranges.Single().From;
            Assert.Equal(from is null ? null : "\"the file\"", request.Headers.IfRange?.EntityTag?.Tag);
            Asked.Add(from is { } start ? $"{start}-" : "all");
            var mark = "\"the file\"";
            if (from is not null && Answer is Answer.RestOfAnotherFile or Answer.RestOfALongerFile or Answer.AlwaysAll)
            {
                File = Answer == Answer.RestOfALongerFile ? [9, 9, 9, 9, 9, 9] : [9, 9, 9, 9, 9];
                mark = Answer == Answer.RestOfALongerFile ? mark : "\"another file\"";
            }
            if (from is not null && Answer == Answer.NoSuchRest)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.RequestedRangeNotSatisfiable));

            var isAll = from is null || Answer == Answer.AlwaysAll;
            var rest = isAll ? File : File[from!.Value..];
            var silentAfter = ThenSilentAfter.Count > 0 ? ThenSilentAfter[0] : (int?)null;
            if (silentAfter is not null)
                ThenSilentAfter.RemoveAt(0);
            var response = new HttpResponseMessage(isAll ? HttpStatusCode.OK : HttpStatusCode.PartialContent)
            {
                Content = new StreamContent(silentAfter is { } count ? new SilentStream(rest[..count]) : new MemoryStream(rest)),
            };
            response.Content.Headers.ContentLength = rest.Length;
            if (!isAll)
                response.Content.Headers.ContentRange = new(from!.Value, File.Length - 1, File.Length);
            if (Answer != Answer.WithoutMark)
                response.Headers.ETag = new(mark, isWeak: Answer == Answer.WithWeakMark);
            return Task.FromResult(response);
        }
    }

    private DownloadService Create(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send, TimeSpan? silence = null)
    {
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(DownloadService.ClientName).Returns(_ => new HttpClient(new Handler(send)));
        return new(
            factory,
            _files,
            System.TimeProvider.System,
            new DownloadOptions(2, TimeSpan.Zero, silence ?? TimeSpan.FromMilliseconds(100)),
            NullLogger<DownloadService>.Instance
        );
    }

    private static HttpResponseMessage Response(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }

    private sealed class Reporter(Action<DownloadProgress> report) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value) => report(value);
    }
}
