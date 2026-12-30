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
    [InlineData(Answer.PartsAreForbidden, "all 3- all")] // a filter on the way that wants to see whole files
    [InlineData(Answer.PartsBreak, "all 3- 3- all")] // another one, which only shows when nothing else has helped
    [InlineData(Answer.APageInstead, "all 3- all")] // somebody on the way says that all is well, and sends something else
    [InlineData(Answer.NothingInstead, "all 3- all")]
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

        server = new Server([1, 2, 3, 4, 5, 6, 7]) { ThenSilentAfter = { 1, 1, 0, 0, 0 } };
        var result = await Create(server.Send).DownloadAsync("https://example.test/file", _destination + "2", true);
        Assert.Equal(MessageTranslation.Warning_DownloadInterrupted, result.Error!.MessageTranslation);
        Assert.Equal(["all", "1-", "2-", "2-", "all"], server.Asked); // and once from the beginning
        Assert.Single(_files.Directory.GetFiles(Path.GetDirectoryName(_destination)!));
    }

    /// <summary>Who refuses parts isn't asked for one again, however often the connection breaks. A server that is only busy is.</summary>
    [Theory]
    [InlineData(Answer.PartsAreForbidden, "all 2- all all")]
    [InlineData(Answer.BusyOnce, "all 2- 2- 5-")]
    public async Task ARefusal_IsNotForgotten(Answer answer, string asked)
    {
        var server = new Server([1, 2, 3, 4, 5, 6]) { ThenSilentAfter = { 2, 3 }, Answer = answer };
        Assert.True((await Create(server.Send).DownloadAsync("https://example.test/file", _destination, true)).IsSuccess);
        Assert.Equal(server.File, _files.File.ReadAllBytes(_destination));
        Assert.Equal(asked, string.Join(' ', server.Asked));
    }

    /// <summary>All of it was asked for, and only a part of it or nothing came, with a success.</summary>
    [Theory]
    [InlineData(HttpStatusCode.PartialContent, 1, 3, false)]
    [InlineData(HttpStatusCode.PartialContent, 0, 3, true)] // the whole file, only called a part
    [InlineData(HttpStatusCode.OK, 0, 0, false)]
    [InlineData(HttpStatusCode.NoContent, 0, 0, false)]
    public async Task ASuccessThatIsNotTheFile_IsNone(HttpStatusCode status, int from, int length, bool isFile)
    {
        var service = Create(
            (_, _) =>
            {
                var response = new HttpResponseMessage(status) { Content = new ByteArrayContent(new byte[length - from]) };
                if (status == HttpStatusCode.PartialContent)
                    response.Content.Headers.ContentRange = new(from, length - 1, length);
                return Task.FromResult(response);
            }
        );
        var result = await service.DownloadAsync("https://example.test/file", _destination, true);
        Assert.Equal(isFile, result.IsSuccess);
        Assert.Equal(isFile, _files.File.Exists(_destination));
    }

    /// <summary>
    /// A virus scanner, for example, looks at what is there of the file and takes it away, or a part of it, while the server is asked for the rest. The
    /// rest alone would have the right length and would be the wrong file.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task WhenTheBeginningIsGone_ItStartsAgain(int left)
    {
        var folder = Path.GetDirectoryName(_destination)!;
        var server = new Server([1, 2, 3, 4, 5]) { ThenSilentAfter = { 3 } };
        server.WhenAskedForTheRest = () =>
        {
            var file = Assert.Single(_files.Directory.GetFiles(folder));
            if (left == 0)
                _files.File.Delete(file);
            else
                _files.File.WriteAllBytes(file, _files.File.ReadAllBytes(file)[..left]);
        };
        Assert.True((await Create(server.Send).DownloadAsync("https://example.test/file", _destination, true)).IsSuccess);
        Assert.Equal(server.File, _files.File.ReadAllBytes(_destination));
        Assert.Equal(["all", "3-", "all"], server.Asked);
    }

    /// <summary>A connection that ends within an encrypted block, or damages one: .NET only says that something is wrong, not that it is the connection.</summary>
    [Fact]
    public async Task AnyBrokenConnection_IsTriedAgain()
    {
        var server = new Server([1, 2, 3, 4, 5])
        {
            ThenSilentAfter = { 3 },
            ThenThrows = new IOException("Received an unexpected EOF or 0 bytes from the transport stream."),
        };
        Assert.True((await Create(server.Send).DownloadAsync("https://example.test/file", _destination, true)).IsSuccess);
        Assert.Equal(server.File, _files.File.ReadAllBytes(_destination));
        Assert.Equal(["all", "3-"], server.Asked);
    }

    [Fact]
    public void TheWaitsBetweenAttempts_GetLonger_UpToHalfAMinute()
    {
        var options = new DownloadOptions();
        Assert.Equal([2, 4, 8, 16, 30, 30], Enumerable.Range(1, 6).Select(attempt => options.WaitAfter(attempt).TotalSeconds));
    }

    /// <summary>Whoever pressed Cancel is not told about a connection that broke in the same moment.</summary>
    [Fact]
    public async Task Cancel_IsACancel_AlsoWhenTheConnectionBreaks()
    {
        using var cancellation = new CancellationTokenSource();
        var server = new Server([1, 2, 3]) { ThenSilentAfter = { 1 }, ThenThrows = new HttpIOException(HttpRequestError.ConnectionError) };
        var progress = new Reporter(value =>
        {
            if (value.BytesReceived > 0)
                cancellation.Cancel();
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Create(server.Send).DownloadAsync("https://example.test/file", _destination, true, progress, cancellation.Token)
        );
        Assert.Empty(_files.Directory.GetFiles(Path.GetDirectoryName(_destination)!));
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
        PartsAreForbidden,
        PartsBreak,
        BusyOnce,
        APageInstead,
        NothingInstead,
    }

    /// <summary>A server with one file, whose connections go silent.</summary>
    private sealed class Server(byte[] file)
    {
        public byte[] File { get; private set; } = file;
        public Answer Answer { get; init; }
        public List<int> ThenSilentAfter { get; } = [];
        public Exception? ThenThrows { get; init; }
        public Action? WhenAskedForTheRest { get; set; }
        public List<string> Asked { get; } = [];

        public Task<HttpResponseMessage> Send(HttpRequestMessage request, CancellationToken token)
        {
            var from = (int?)request.Headers.Range?.Ranges.Single().From;
            Assert.Equal(from is null ? null : "\"the file\"", request.Headers.IfRange?.EntityTag?.Tag);
            Asked.Add(from is { } start ? $"{start}-" : "all");
            if (from is not null)
                WhenAskedForTheRest?.Invoke();
            var mark = "\"the file\"";
            if (from is not null && Answer is Answer.RestOfAnotherFile or Answer.RestOfALongerFile or Answer.AlwaysAll)
            {
                File = Answer == Answer.RestOfALongerFile ? [9, 9, 9, 9, 9, 9] : [9, 9, 9, 9, 9];
                mark = Answer == Answer.RestOfALongerFile ? mark : "\"another file\"";
            }
            if (from is not null && Answer == Answer.PartsBreak)
                throw new HttpRequestException(HttpRequestError.ConnectionError);
            HttpStatusCode? refusal = Answer switch
            {
                _ when from is null => null,
                Answer.NoSuchRest => HttpStatusCode.RequestedRangeNotSatisfiable,
                Answer.PartsAreForbidden => HttpStatusCode.Forbidden,
                Answer.BusyOnce when Asked.Count == 2 => HttpStatusCode.ServiceUnavailable,
                Answer.APageInstead => HttpStatusCode.OK,
                Answer.NothingInstead => HttpStatusCode.NoContent,
                _ => null,
            };
            if (refusal is { } status)
                return Task.FromResult(
                    new HttpResponseMessage(status) { Content = new StringContent(status == HttpStatusCode.OK ? "Blocked" : "") }
                );

            var isAll = from is null || Answer == Answer.AlwaysAll;
            var rest = isAll ? File : File[from!.Value..];
            var silentAfter = ThenSilentAfter.Count > 0 ? ThenSilentAfter[0] : (int?)null;
            if (silentAfter is not null)
                ThenSilentAfter.RemoveAt(0);
            var response = new HttpResponseMessage(isAll ? HttpStatusCode.OK : HttpStatusCode.PartialContent)
            {
                Content = new StreamContent(
                    silentAfter is { } count ? new SilentStream(rest[..count], ThenThrows) : new MemoryStream(rest)
                ),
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
            new DownloadOptions(2, TimeSpan.Zero, silence ?? TimeSpan.FromMilliseconds(100), MaxAttemptsToGoOn: 3),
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
