using System.IO.Abstractions;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using WheelWizard.Shared.IO;
using WheelWizard.Shared.MessageTranslations;

namespace WheelWizard.Shared.Downloads;

public sealed class DownloadService(
    IHttpClientFactory clients,
    IFileSystem files,
    TimeProvider time,
    DownloadOptions options,
    ILogger<DownloadService> logger
) : IDownloadService
{
    public const string ClientName = "Downloads";

    internal static bool IsInterrupted(Exception error) =>
        error
            is ConnectionLostException
                or HttpIOException { HttpRequestError: HttpRequestError.ResponseEnded or HttpRequestError.ConnectionError }
                or HttpRequestException
                {
                    HttpRequestError: HttpRequestError.ConnectionError
                        or HttpRequestError.NameResolutionError
                        or HttpRequestError.ResponseEnded
                }
                or IOException { InnerException: SocketException };

    public async Task<OperationResult<string>> DownloadAsync(
        string url,
        string destinationPath,
        bool useExactPath = false,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        if (options.MaxAttempts < 1)
            throw new InvalidOperationException("At least one download attempt is required.");

        string? temporaryPath = null;
        try
        {
            var destination = files.Path.GetFullPath(destinationPath);
            var directory = files.Path.GetDirectoryName(destination)!;
            files.Directory.CreateDirectory(directory);
            temporaryPath = files.Path.Combine(directory, $".download-{Guid.NewGuid():N}.tmp");

            long received = 0;
            long? totalBytes = null;
            EntityTagHeaderValue? version = null; // the server's mark of the file that these bytes are the beginning of; null: it can only start again
            var partsAreRefused = false;
            long most = 0; // that any attempt has brought
            for (var attempt = 1; ; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    using var client = clients.CreateClient(ClientName);
                    using var request = new HttpRequestMessage(HttpMethod.Get, url);
                    request.Headers.ConnectionClose = true; // one that was kept for later would be dead, too, after a sleep
                    if (version is not null)
                    {
                        request.Headers.Range = new(received, null);
                        request.Headers.IfRange = new(version);
                    }
                    using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                    var isTheRest = version is not null && IsTheRest(response, version, received, totalBytes);
                    if (version is not null && !isTheRest && IsNoPart(response))
                    {
                        // Another file by now, or somebody on the way who lets nobody have a part of one: all of it, right away
                        partsAreRefused =
                            response.StatusCode is not (HttpStatusCode.PartialContent or HttpStatusCode.RequestedRangeNotSatisfiable);
                        version = null;
                        attempt--;
                        continue;
                    }
                    if (!isTheRest)
                    {
                        response.EnsureSuccessStatusCode();
                        if (IsOnlyAPart(response))
                            throw new HttpRequestException("The server only sent a part of the file.");
                        received = 0;
                        totalBytes = response.Content.Headers.ContentLength;
                        version =
                            partsAreRefused || totalBytes is null || response.Headers.ETag is not { IsWeak: false } mark ? null : mark;
                    }
                    var resolvedPath = useExactPath ? destination : ResolveDestination(response, url, directory);
                    progress?.Report(new(received, totalBytes, attempt));

                    await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken))
                    await using (var target = files.FileStream.New(temporaryPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
                    {
                        if (target.Length < received)
                        {
                            version = null; // somebody took it away, or a part of it: all of it again
                            attempt--;
                            continue;
                        }
                        target.SetLength(received);
                        target.Seek(0, SeekOrigin.End);
                        if (files.LacksSpace(directory, totalBytes - received))
                            return DriveExtensions.DiskFull();
                        var buffer = new byte[8192];
                        int count;
                        while ((count = await source.ReadOrGiveUpAsync(buffer, options.SilenceLimit, cancellationToken)) > 0)
                        {
                            await target.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
                            received += count;
                            progress?.Report(new(received, totalBytes, attempt));
                        }
                        if (received == 0 || totalBytes.HasValue && received != totalBytes)
                            throw new HttpIOException(HttpRequestError.ResponseEnded, "Incomplete download.");
                        await target.FlushAsync(cancellationToken);
                    }

                    cancellationToken.ThrowIfCancellationRequested();
                    files.File.Move(temporaryPath, resolvedPath, overwrite: true);
                    return resolvedPath;
                }
                catch (Exception exception)
                    when (!cancellationToken.IsCancellationRequested
                        && (exception is HttpRequestException or OperationCanceledException || IsInterrupted(exception))
                    )
                {
                    if (received > most)
                        attempt = 1; // it comes in pieces, but it comes
                    most = Math.Max(most, received);
                    if (received == 0)
                        version = null;
                    if (attempt >= (version is null ? options.MaxAttempts : options.MaxAttemptsToGoOn))
                    {
                        if (version is null)
                            throw;
                        // Somebody on the way may close every connection that asks for a part: from the beginning then, as if the server knew none
                        partsAreRefused = true;
                        version = null;
                        attempt = 1;
                    }
                    logger.LogWarning(exception, "Download attempt {Attempt} failed", attempt);
                    progress?.Report(new(version is null ? 0 : received, totalBytes, attempt + 1, Retrying: true));
                    await Task.Delay(options.WaitAfter(attempt), time, cancellationToken);
                }
            }
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            cancellationToken.ThrowIfCancellationRequested(); // also when the connection broke in the same moment
            throw;
        }
        catch (IOException exception) when (DriveExtensions.IsDiskFull(exception))
        {
            return DriveExtensions.DiskFull();
        }
        catch (Exception exception)
            when (IsInterrupted(exception) || exception is OperationCanceledException { InnerException: TimeoutException })
        {
            logger.LogWarning(exception, "Download interrupted");
            return OperationError.Fail("Download interrupted.", MessageTranslation.Warning_DownloadInterrupted);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Download failed");
            return new OperationError { Message = $"Download failed: {exception.Message}", Exception = exception };
        }
        finally
        {
            if (temporaryPath != null)
            {
                try
                {
                    if (files.File.Exists(temporaryPath))
                        files.File.Delete(temporaryPath);
                }
                catch (Exception exception)
                {
                    logger.LogWarning(exception, "Failed to remove incomplete download {Path}", temporaryPath);
                }
            }
        }
    }

    /// <summary>
    /// What a server says that could give the file, but not this part of it: anything but that it is busy. Also a success without the file's mark or its
    /// length, which the server had told before: a page of somebody on the way, for example.
    /// </summary>
    private static bool IsNoPart(HttpResponseMessage response) =>
        response.StatusCode is HttpStatusCode.PartialContent or HttpStatusCode.NotImplemented
        || (response.IsSuccessStatusCode && (response.Headers.ETag is null || response.Content.Headers.ContentLength is not > 0))
        || (
            (int)response.StatusCode is >= 400 and < 500
            && response.StatusCode is not (HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests)
        );

    /// <summary>A part of the file, although all of it was asked for.</summary>
    private static bool IsOnlyAPart(HttpResponseMessage response) =>
        response.StatusCode == HttpStatusCode.PartialContent
        && !(response.Content.Headers.ContentRange is { From: 0, Length: { } length } range && range.To == length - 1);

    /// <summary>Whether this goes on with the same file. GitHub's storage sends the rest of another one, too, whatever If-Range says.</summary>
    private static bool IsTheRest(HttpResponseMessage response, EntityTagHeaderValue version, long received, long? totalBytes) =>
        response.StatusCode == HttpStatusCode.PartialContent
        && version.Equals(response.Headers.ETag)
        && response.Content.Headers.ContentRange is { Unit: "bytes" } range
        && range.From == received
        && range.Length == totalBytes;

    private string ResolveDestination(HttpResponseMessage response, string url, string directory)
    {
        var disposition = response.Content.Headers.ContentDisposition;
        var name = disposition?.FileNameStar ?? disposition?.FileName ?? files.Path.GetFileName(new Uri(url).AbsolutePath);
        if (!PathSafety.TryGetSafeFileName(name, out name))
            throw new InvalidDataException("The server returned an invalid download filename.");

        var finalExtension = files.Path.GetExtension(response.RequestMessage?.RequestUri?.AbsolutePath ?? new Uri(url).AbsolutePath);
        if (!string.IsNullOrWhiteSpace(finalExtension))
            name = files.Path.ChangeExtension(name, finalExtension);
        if (!files.Path.HasExtension(name))
            name += files.Path.GetExtension(new Uri(url).AbsolutePath);

        if (!PathSafety.TryGetPathWithinDirectory(directory, name, out var result))
            throw new InvalidDataException("The download path escaped the target directory.");
        return result;
    }
}
