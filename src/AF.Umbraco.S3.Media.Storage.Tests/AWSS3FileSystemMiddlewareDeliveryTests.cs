using AF.Umbraco.S3.Media.Storage.Middlewares;
using AF.Umbraco.S3.Media.Storage.Options;
using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;
using SixLabors.ImageSharp.Web;
using SixLabors.ImageSharp.Web.Commands;
using SixLabors.ImageSharp.Web.DependencyInjection;
using System.Net;
using System.Text;
using Xunit;

namespace AF.Umbraco.S3.Media.Storage.Tests;

/// <summary>
/// Verifies direct media delivery from S3: byte ranges, conditional requests, HTTP methods, and S3 response disposal.
/// </summary>
public sealed class AWSS3FileSystemMiddlewareDeliveryTests : IDisposable
{
    private static readonly byte[] Content = Encoding.ASCII.GetBytes("0123456789");
    private const string ContentType = "video/mp4";
    private const string ETag = "\"test-etag\"";
    private static readonly DateTime LastModified = new(2026, 9, 7, 10, 30, 15, 250, DateTimeKind.Utc);

    private readonly ServiceProvider _imageSharpServices;

    /// <summary>
    /// Initializes the ImageSharp services shared by the middleware instances under test.
    /// </summary>
    public AWSS3FileSystemMiddlewareDeliveryTests()
    {
        var services = new ServiceCollection();
        services.AddImageSharp();
        _imageSharpServices = services.BuildServiceProvider();
    }

    /// <inheritdoc />
    public void Dispose() => _imageSharpServices.Dispose();

    /// <summary>
    /// Verifies that a range ending at offset zero returns exactly one byte instead of the whole object.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_RangeZeroToZero_ReturnsSingleByte()
    {
        var result = await SendAsync("bytes=0-0");

        Assert.Equal(StatusCodes.Status206PartialContent, result.Context.Response.StatusCode);
        Assert.Equal("0", result.Body);
        Assert.Equal("bytes 0-0/10", result.Context.Response.Headers.ContentRange.ToString());
        Assert.Equal(1, result.Context.Response.ContentLength);
        Assert.Equal((0L, 0L), result.Client.LastByteRange);
    }

    /// <summary>
    /// Verifies that single-range responses carry the real object content type and length, which Safari and iOS require for media playback.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_SingleRange_UsesObjectContentTypeAndLength()
    {
        var result = await SendAsync("bytes=2-5");

        Assert.Equal(StatusCodes.Status206PartialContent, result.Context.Response.StatusCode);
        Assert.Equal(ContentType, result.Context.Response.ContentType);
        Assert.Equal(4, result.Context.Response.ContentLength);
        Assert.Equal("2345", result.Body);
        Assert.Equal("bytes 2-5/10", result.Context.Response.Headers.ContentRange.ToString());
    }

    /// <summary>
    /// Verifies open-ended, suffix, and out-of-bounds ranges are normalized as RFC 9110 requires.
    /// </summary>
    /// <param name="range">The requested range.</param>
    /// <param name="expectedBody">The expected response body.</param>
    /// <param name="expectedContentRange">The expected Content-Range header.</param>
    [Theory]
    [InlineData("bytes=5-", "56789", "bytes 5-9/10")]
    [InlineData("bytes=-3", "789", "bytes 7-9/10")]
    [InlineData("bytes=-100", "0123456789", "bytes 0-9/10")]
    [InlineData("bytes=8-999", "89", "bytes 8-9/10")]
    public async Task InvokeAsync_RangeVariants_AreNormalized(string range, string expectedBody, string expectedContentRange)
    {
        var result = await SendAsync(range);

        Assert.Equal(StatusCodes.Status206PartialContent, result.Context.Response.StatusCode);
        Assert.Equal(expectedBody, result.Body);
        Assert.Equal(expectedContentRange, result.Context.Response.Headers.ContentRange.ToString());
    }

    /// <summary>
    /// Verifies that a range starting beyond the object returns 416 with the complete length instead of an empty partial response.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_RangeStartingBeyondObject_Returns416()
    {
        var result = await SendAsync("bytes=50-");

        Assert.Equal(StatusCodes.Status416RangeNotSatisfiable, result.Context.Response.StatusCode);
        Assert.Equal("bytes */10", result.Context.Response.Headers.ContentRange.ToString());
        Assert.Equal(0, result.Client.ObjectRequestCount);
    }

    /// <summary>
    /// Verifies that multiple ranges produce a multipart response delimited with CRLF.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_MultipleRanges_WritesMultipartWithCrlf()
    {
        var result = await SendAsync("bytes=0-1,4-5");

        Assert.Equal(StatusCodes.Status206PartialContent, result.Context.Response.StatusCode);
        string contentType = result.Context.Response.ContentType!;
        Assert.StartsWith("multipart/byteranges; boundary=", contentType, StringComparison.Ordinal);
        string boundary = contentType["multipart/byteranges; boundary=".Length..];
        string expected =
            $"--{boundary}\r\nContent-Type: {ContentType}\r\nContent-Range: bytes 0-1/10\r\n\r\n01\r\n" +
            $"--{boundary}\r\nContent-Type: {ContentType}\r\nContent-Range: bytes 4-5/10\r\n\r\n45\r\n" +
            $"--{boundary}--\r\n";
        Assert.Equal(expected, result.Body);
        Assert.Equal(2, result.Client.DisposedStreamCount);
    }

    /// <summary>
    /// Verifies that a malformed Range header is ignored and the whole object is served.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_MalformedRange_ServesWholeObject()
    {
        var result = await SendAsync("bytes=abc");

        Assert.Equal(StatusCodes.Status200OK, result.Context.Response.StatusCode);
        Assert.Equal("0123456789", result.Body);
    }

    /// <summary>
    /// Verifies that the S3 object response is disposed after a complete download, releasing the pooled connection.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_FullObject_DisposesS3Response()
    {
        var result = await SendAsync();

        Assert.Equal(StatusCodes.Status200OK, result.Context.Response.StatusCode);
        Assert.Equal("0123456789", result.Body);
        Assert.Equal(ContentType, result.Context.Response.ContentType);
        Assert.Equal(10, result.Context.Response.ContentLength);
        Assert.Equal(1, result.Client.DisposedStreamCount);
    }

    /// <summary>
    /// Verifies that the S3 object response is disposed after a partial download.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_SingleRange_DisposesS3Response()
    {
        var result = await SendAsync("bytes=0-4");

        Assert.Equal(1, result.Client.DisposedStreamCount);
    }

    /// <summary>
    /// Verifies that a matching If-None-Match returns 304 without downloading the object.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_IfNoneMatchMatches_Returns304()
    {
        var result = await SendAsync(headers: new() { [HeaderNames.IfNoneMatch] = ETag });

        Assert.Equal(StatusCodes.Status304NotModified, result.Context.Response.StatusCode);
        Assert.Equal(ETag, result.Context.Response.Headers.ETag.ToString());
        Assert.Equal(0, result.Client.ObjectRequestCount);
    }

    /// <summary>
    /// Verifies that a different If-None-Match value serves the object.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_IfNoneMatchDiffers_ServesObject()
    {
        var result = await SendAsync(headers: new() { [HeaderNames.IfNoneMatch] = "\"other\"" });

        Assert.Equal(StatusCodes.Status200OK, result.Context.Response.StatusCode);
        Assert.Equal("0123456789", result.Body);
    }

    /// <summary>
    /// Verifies that If-Modified-Since at or after the modification date returns 304, ignoring sub-second precision.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_IfModifiedSinceNotModified_Returns304()
    {
        var result = await SendAsync(headers: new() { [HeaderNames.IfModifiedSince] = "Mon, 07 Sep 2026 10:30:15 GMT" });

        Assert.Equal(StatusCodes.Status304NotModified, result.Context.Response.StatusCode);
    }

    /// <summary>
    /// Verifies that a malformed If-Modified-Since value is ignored instead of failing with HTTP 500.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_MalformedIfModifiedSince_ServesObject()
    {
        var result = await SendAsync(headers: new() { [HeaderNames.IfModifiedSince] = "not a date" });

        Assert.Equal(StatusCodes.Status200OK, result.Context.Response.StatusCode);
        Assert.Equal("0123456789", result.Body);
    }

    /// <summary>
    /// Verifies that a failed If-Unmodified-Since returns 412 with a single metadata request.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_IfUnmodifiedSinceFails_Returns412()
    {
        var result = await SendAsync(headers: new() { [HeaderNames.IfUnmodifiedSince] = "Sun, 06 Sep 2026 00:00:00 GMT" });

        Assert.Equal(StatusCodes.Status412PreconditionFailed, result.Context.Response.StatusCode);
        Assert.Equal(1, result.Client.MetadataRequestCount);
        Assert.Equal(0, result.Client.ObjectRequestCount);
    }

    /// <summary>
    /// Verifies that a non-matching If-Match returns 412.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_IfMatchFails_Returns412()
    {
        var result = await SendAsync(headers: new() { [HeaderNames.IfMatch] = "\"other\"" });

        Assert.Equal(StatusCodes.Status412PreconditionFailed, result.Context.Response.StatusCode);
    }

    /// <summary>
    /// Verifies that If-Range with the current entity tag or modification date applies the range.
    /// </summary>
    /// <param name="ifRange">The If-Range value.</param>
    [Theory]
    [InlineData(ETag)]
    [InlineData("Mon, 07 Sep 2026 10:30:15 GMT")]
    public async Task InvokeAsync_IfRangeMatches_ReturnsPartialContent(string ifRange)
    {
        var result = await SendAsync("bytes=0-1", new() { [HeaderNames.IfRange] = ifRange });

        Assert.Equal(StatusCodes.Status206PartialContent, result.Context.Response.StatusCode);
        Assert.Equal("01", result.Body);
    }

    /// <summary>
    /// Verifies that a stale If-Range ignores the range and serves the whole object with HTTP 200.
    /// </summary>
    /// <param name="ifRange">The If-Range value.</param>
    [Theory]
    [InlineData("\"other\"")]
    [InlineData("Sun, 06 Sep 2026 00:00:00 GMT")]
    public async Task InvokeAsync_IfRangeStale_ServesWholeObject(string ifRange)
    {
        var result = await SendAsync("bytes=0-1", new() { [HeaderNames.IfRange] = ifRange });

        Assert.Equal(StatusCodes.Status200OK, result.Context.Response.StatusCode);
        Assert.Equal("0123456789", result.Body);
        Assert.False(result.Context.Response.Headers.ContainsKey(HeaderNames.ContentRange));
    }

    /// <summary>
    /// Verifies that HEAD returns the object headers without downloading the object from S3.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_Head_ReturnsHeadersWithoutDownload()
    {
        var result = await SendAsync(method: HttpMethods.Head);

        Assert.Equal(StatusCodes.Status200OK, result.Context.Response.StatusCode);
        Assert.Equal(10, result.Context.Response.ContentLength);
        Assert.Equal(ContentType, result.Context.Response.ContentType);
        Assert.Equal(string.Empty, result.Body);
        Assert.Equal(0, result.Client.ObjectRequestCount);
    }

    /// <summary>
    /// Verifies that methods other than GET and HEAD continue through the pipeline without accessing S3.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_Post_ContinuesToNextMiddleware()
    {
        var result = await SendAsync(method: HttpMethods.Post);

        Assert.True(result.NextInvoked);
        Assert.Equal(0, result.Client.MetadataRequestCount);
    }

    /// <summary>
    /// Verifies that an empty object is served without requesting an impossible byte range.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_EmptyObject_ReturnsEmptyResponseWithoutDownload()
    {
        var result = await SendAsync(content: []);

        Assert.Equal(StatusCodes.Status200OK, result.Context.Response.StatusCode);
        Assert.Equal(0, result.Context.Response.ContentLength);
        Assert.Equal(0, result.Client.ObjectRequestCount);
    }

    /// <summary>
    /// Verifies that a client disconnect during the download completes quietly and still releases the S3 response.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_ClientAborted_CompletesAndDisposesS3Response()
    {
        using var cancellation = new CancellationTokenSource();
        var result = await SendAsync(abort: cancellation, cancelOnCopy: true);

        Assert.Equal(1, result.Client.DisposedStreamCount);
    }

    /// <summary>
    /// Verifies that media responses send the default seven-day browser cache lifetime.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_DefaultOptions_SendsSevenDayMaxAge()
    {
        var result = await SendAsync();

        CacheControlHeaderValue? cacheControl = result.Context.Response.GetTypedHeaders().CacheControl;
        Assert.NotNull(cacheControl);
        Assert.Equal(TimeSpan.FromDays(7), cacheControl.MaxAge);
        Assert.True(cacheControl.MustRevalidate);
    }

    /// <summary>
    /// Verifies that <see cref="AWSS3FileSystemOptions.BrowserCacheMaxAgeDays" /> sets the <c>Cache-Control</c> max-age.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_ConfiguredBrowserCacheMaxAge_SendsConfiguredMaxAge()
    {
        AWSS3FileSystemOptions options = S3TestInfrastructure.CreateOptions();
        options.BrowserCacheMaxAgeDays = 30;

        var result = await SendAsync(options: options);

        Assert.Equal(TimeSpan.FromDays(30), result.Context.Response.GetTypedHeaders().CacheControl?.MaxAge);
    }

    private async Task<DeliveryResult> SendAsync(
        string? range = null,
        Dictionary<string, string>? headers = null,
        string method = "GET",
        byte[]? content = null,
        CancellationTokenSource? abort = null,
        bool cancelOnCopy = false,
        AWSS3FileSystemOptions? options = null)
    {
        var client = new RangeAwareS3Client(content ?? Content, cancelOnCopy ? abort : null);
        var middleware = new AWSS3FileSystemMiddleware(
            new StaticOptionsMonitor(options ?? S3TestInfrastructure.CreateOptions()),
            new StaticFileSystemProvider(null!),
            new TestUmbracoHostingEnvironment(),
            client,
            _imageSharpServices.GetRequiredService<IRequestParser>(),
            _imageSharpServices.GetRequiredService<RequestAuthorizationUtilities>());

        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = "/media/clip.mp4";
        context.Response.Body = new MemoryStream();
        if (abort != null)
        {
            context.RequestAborted = abort.Token;
        }

        if (range != null)
        {
            context.Request.Headers.Range = range;
        }

        foreach (KeyValuePair<string, string> header in headers ?? [])
        {
            context.Request.Headers[header.Key] = header.Value;
        }

        bool nextInvoked = false;
        await middleware.InvokeAsync(context, _ =>
        {
            nextInvoked = true;
            return Task.CompletedTask;
        });

        string body = Encoding.ASCII.GetString(((MemoryStream)context.Response.Body).ToArray());
        return new DeliveryResult(context, client, body, nextInvoked);
    }

    private sealed record DeliveryResult(DefaultHttpContext Context, RangeAwareS3Client Client, string Body, bool NextInvoked);

    /// <summary>
    /// Serves byte ranges of an in-memory object and records request counts and response disposal.
    /// </summary>
    private sealed class RangeAwareS3Client(byte[] content, CancellationTokenSource? cancelDuringCopy) : AmazonS3Client(
        new AnonymousAWSCredentials(),
        RegionEndpoint.USEast1)
    {
        private int _disposedStreamCount;

        /// <summary>
        /// Gets the number of metadata requests received.
        /// </summary>
        public int MetadataRequestCount { get; private set; }

        /// <summary>
        /// Gets the number of object download requests received.
        /// </summary>
        public int ObjectRequestCount { get; private set; }

        /// <summary>
        /// Gets the number of S3 response streams disposed by the code under test.
        /// </summary>
        public int DisposedStreamCount => _disposedStreamCount;

        public (long Start, long End)? LastByteRange { get; private set; }

        /// <inheritdoc />
        public override Task<GetObjectMetadataResponse> GetObjectMetadataAsync(
            GetObjectMetadataRequest request,
            CancellationToken cancellationToken = default)
        {
            MetadataRequestCount++;
            var response = new GetObjectMetadataResponse
            {
                ContentLength = content.Length,
                ETag = ETag,
                LastModified = LastModified,
                HttpStatusCode = HttpStatusCode.OK
            };
            response.Headers.ContentType = ContentType;
            return Task.FromResult(response);
        }

        /// <inheritdoc />
        public override Task<GetObjectResponse> GetObjectAsync(
            GetObjectRequest request,
            CancellationToken cancellationToken = default)
        {
            ObjectRequestCount++;
            long start = request.ByteRange?.Start ?? 0;
            long end = request.ByteRange?.End ?? content.Length - 1;
            LastByteRange = (start, end);
            byte[] slice = content[(int)start..((int)end + 1)];

            Stream stream = cancelDuringCopy is null
                ? new TrackingStream(slice, () => Interlocked.Increment(ref _disposedStreamCount))
                : new CancellingStream(slice, cancelDuringCopy, () => Interlocked.Increment(ref _disposedStreamCount));
            return Task.FromResult(new GetObjectResponse { ResponseStream = stream });
        }
    }

    /// <summary>
    /// Reports when the S3 response stream is disposed.
    /// </summary>
    private class TrackingStream(byte[] buffer, Action onDispose) : MemoryStream(buffer, writable: false)
    {
        private bool _disposed;

        protected override void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                _disposed = true;
                onDispose();
            }

            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// Simulates a client disconnect by cancelling the request token on the first read.
    /// </summary>
    private sealed class CancellingStream(byte[] buffer, CancellationTokenSource cancellation, Action onDispose) : TrackingStream(buffer, onDispose)
    {
        /// <inheritdoc />
        public override ValueTask<int> ReadAsync(Memory<byte> destination, CancellationToken cancellationToken = default)
        {
            cancellation.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
            return base.ReadAsync(destination, cancellationToken);
        }
    }
}
