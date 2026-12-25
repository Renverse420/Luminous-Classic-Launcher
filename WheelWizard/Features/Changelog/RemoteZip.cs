using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Logging;
using WheelWizard.CustomDistributions;

namespace WheelWizard.Changelog;

public interface IRemoteZip
{
    /// <summary>
    /// One file out of a zip on a server, <see langword="null"/> when the zip doesn't have it. Only the zip's table of contents and that
    /// file are downloaded, however large the zip is.
    /// </summary>
    Task<OperationResult<byte[]?>> ReadFileAsync(PackReleaseAsset zip, string name, CancellationToken cancellationToken = default);
}

public sealed class RemoteZip(IHttpClientFactory clients, ILogger<RemoteZip> logger) : IRemoteZip
{
    private const int MaxFileBytes = 1024 * 1024;

    public async Task<OperationResult<byte[]?>> ReadFileAsync(
        PackReleaseAsset zip,
        string name,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            using var client = clients.CreateClient(PackReleaseService.ClientName);
            await using var stream = new HttpFileStream(client, zip.Url, zip.Size);
            await using var archive = await ZipArchive.CreateAsync(
                stream,
                ZipArchiveMode.Read,
                leaveOpen: true,
                entryNameEncoding: null,
                cancellationToken
            );
            var entry = archive.Entries.FirstOrDefault(entry =>
                string.Equals(entry.FullName.Replace('\\', '/'), name, StringComparison.OrdinalIgnoreCase)
            );
            if (entry is null)
                return Ok<byte[]?>(null);
            if (entry.Length > MaxFileBytes)
                return Fail($"{name} in {zip.Name} is too large.");
            await using var content = await entry.OpenAsync(cancellationToken);
            using var bytes = new MemoryStream();
            await content.CopyToAsync(bytes, cancellationToken);
            return Ok<byte[]?>(bytes.ToArray());
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Could not read {Name} from {Zip}", name, zip.Name);
            return Fail($"Could not read {name} from {zip.Name}: {exception.Message}");
        }
    }
}

/// <summary>A file on a server that can be read at any place: it fetches a piece whenever one is needed.</summary>
internal sealed class HttpFileStream(HttpClient client, string url, long length) : Stream
{
    private const int PieceBytes = 128 * 1024;

    // A server that only gives whole files is fine for an update's zip, not for a full pack
    private const long MaxWholeFileBytes = 32 * 1024 * 1024;

    private string _url = url;
    private byte[] _piece = [];
    private long _pieceStart;

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => length;
    public override long Position { get; set; }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (buffer.IsEmpty || Position >= length)
            return 0;
        if (Position < _pieceStart || Position >= _pieceStart + _piece.Length)
            await FetchAsync(cancellationToken);
        var start = (int)(Position - _pieceStart);
        var count = Math.Min(buffer.Length, _piece.Length - start);
        _piece.AsMemory(start, count).CopyTo(buffer);
        Position += count;
        return count;
    }

    private async Task FetchAsync(CancellationToken cancellationToken)
    {
        // A zip is read from its end, where its table of contents is: the last piece is a whole one too
        var start = Math.Max(0, Math.Min(Position, length - PieceBytes));
        using var request = new HttpRequestMessage(HttpMethod.Get, _url);
        request.Headers.Range = new RangeHeaderValue(start, Math.Min(start + PieceBytes, length) - 1);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        var isPiece = response.StatusCode == HttpStatusCode.PartialContent;
        if (!isPiece && length > MaxWholeFileBytes)
            throw new IOException("The server doesn't give parts of a file.");
        if (isPiece && response.Content.Headers.ContentRange?.From != start)
            throw new IOException("The server gave another part of the file.");
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        if (bytes.Length == 0 || (!isPiece && bytes.Length != length))
            throw new IOException("The file on the server isn't complete.");
        (_piece, _pieceStart) = (bytes, isPiece ? start : 0);
        // Behind GitHub's address is the one of the file itself: straight there from now on
        _url = response.RequestMessage?.RequestUri?.AbsoluteUri ?? _url;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override int Read(byte[] buffer, int offset, int count) =>
        Task.Run(() => ReadAsync(buffer.AsMemory(offset, count)).AsTask()).GetAwaiter().GetResult();

    public override long Seek(long offset, SeekOrigin origin) =>
        Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => Position + offset,
            _ => length + offset,
        };

    public override void Flush() { }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
