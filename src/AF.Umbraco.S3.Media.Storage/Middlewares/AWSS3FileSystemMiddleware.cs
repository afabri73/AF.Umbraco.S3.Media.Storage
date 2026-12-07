using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Headers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using SixLabors.ImageSharp.Web;
using SixLabors.ImageSharp.Web.Commands;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Umbraco.Cms.Core.Hosting;

namespace AF.Umbraco.S3.Media.Storage.Middlewares
{

    /// <summary>
    /// Serves media requests directly from AWS S3 and applies HTTP cache semantics.
    /// </summary>
    public class AWSS3FileSystemMiddleware : IMiddleware
    {
        /// <summary>
        /// Name of the filesystem options served by the middleware.
        /// </summary>
        private readonly string _name;
        /// <summary>
        /// Provider of the S3 filesystem that resolves request paths to object keys.
        /// </summary>
        private readonly IAWSS3FileSystemProvider _fileSystemProvider;
        /// <summary>
        /// Absolute virtual path served by the middleware, for example <c>/media</c>.
        /// </summary>
        private string _rootPath;
        /// <summary>
        /// The S3 key prefix used as the root container path for media delivery.
        /// Defaults to the media bucket prefix when no custom prefix is configured.
        /// </summary>
        private string _containerRootPath;
        /// <summary>
        /// Name of the bucket that stores the served objects.
        /// </summary>
        private readonly string _bucketName;
        /// <summary>
        /// <c>Cache-Control</c> max-age sent with media responses, from <see cref="AWSS3FileSystemOptions.BrowserCacheMaxAgeDays" />.
        /// </summary>
        private TimeSpan _maxAge;
        /// <summary>
        /// S3 client used to read object metadata and content.
        /// </summary>
        private readonly IAmazonS3 _s3Client;
        /// <summary>
        /// Parses ImageSharp processing commands from the current request.
        /// </summary>
        private readonly IRequestParser _requestParser;
        /// <summary>
        /// Filters request commands using the processors registered with ImageSharp.
        /// Legacy constructors resolve the service from the request service provider.
        /// </summary>
        private readonly RequestAuthorizationUtilities? _requestAuthorizationUtilities;

        /// <summary>
        /// Initializes the middleware through the legacy public signature.
        /// </summary>
        /// <remarks>Command filtering is resolved from the request services during execution.</remarks>
        /// <param name="options">The S3 file-system options.</param>
        /// <param name="fileSystemProvider">The S3 file-system provider.</param>
        /// <param name="hostingEnvironment">The Umbraco hosting environment.</param>
        /// <param name="s3Client">The S3 client used to retrieve media.</param>
        /// <param name="requestParser">The ImageSharp command parser.</param>
        public AWSS3FileSystemMiddleware(IOptionsMonitor<AWSS3FileSystemOptions> options, IAWSS3FileSystemProvider fileSystemProvider, IHostingEnvironment hostingEnvironment, IAmazonS3 s3Client, IRequestParser requestParser)
            : this(AWSS3FileSystemOptions.MediaFileSystemName, options, fileSystemProvider, hostingEnvironment, s3Client, requestParser)
        { }

        /// <summary>
        /// Initializes the middleware with ImageSharp command filtering supplied through dependency injection.
        /// </summary>
        /// <param name="options">The S3 file-system options.</param>
        /// <param name="fileSystemProvider">The S3 file-system provider.</param>
        /// <param name="hostingEnvironment">The Umbraco hosting environment.</param>
        /// <param name="s3Client">The S3 client used to retrieve media.</param>
        /// <param name="requestParser">The ImageSharp command parser.</param>
        /// <param name="requestAuthorizationUtilities">The utilities configured with the registered ImageSharp processors.</param>
        /// <exception cref="ArgumentNullException"><paramref name="requestAuthorizationUtilities" /> is null.</exception>
        public AWSS3FileSystemMiddleware(IOptionsMonitor<AWSS3FileSystemOptions> options, IAWSS3FileSystemProvider fileSystemProvider, IHostingEnvironment hostingEnvironment, IAmazonS3 s3Client, IRequestParser requestParser, RequestAuthorizationUtilities requestAuthorizationUtilities)
            : this(AWSS3FileSystemOptions.MediaFileSystemName, options, fileSystemProvider, hostingEnvironment, s3Client, requestParser, requestAuthorizationUtilities)
        { }

        /// <summary>
        /// Initializes the middleware through the legacy protected signature.
        /// </summary>
        /// <remarks>Command filtering is resolved from the request services during execution.</remarks>
        /// <param name="name">The S3 configuration name.</param>
        /// <param name="options">The S3 file-system options.</param>
        /// <param name="fileSystemProvider">The S3 file-system provider.</param>
        /// <param name="hostingEnvironment">The Umbraco hosting environment.</param>
        /// <param name="s3Client">The S3 client used to retrieve media.</param>
        /// <param name="requestParser">The ImageSharp command parser.</param>
        /// <exception cref="ArgumentNullException">A required parameter is null.</exception>
        protected AWSS3FileSystemMiddleware(string name, IOptionsMonitor<AWSS3FileSystemOptions> options, IAWSS3FileSystemProvider fileSystemProvider, IHostingEnvironment hostingEnvironment, IAmazonS3 s3Client, IRequestParser requestParser)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));
            if (hostingEnvironment == null) throw new ArgumentNullException(nameof(hostingEnvironment));

            _name = name ?? throw new ArgumentNullException(nameof(name));
            _fileSystemProvider = fileSystemProvider ?? throw new ArgumentNullException(nameof(fileSystemProvider));
            _requestParser = requestParser ?? throw new ArgumentNullException(nameof(requestParser));

            var fileSystemOptions = options.Get(name);
            _rootPath = hostingEnvironment.ToAbsolute(fileSystemOptions.VirtualPath);
            _containerRootPath = AWSS3FileSystemOptions.NormalizeBucketPrefix(fileSystemOptions.MediaBucketPrefix, AWSS3FileSystemOptions.DefaultMediaBucketPrefix);
            _bucketName = fileSystemOptions.BucketName;
            _maxAge = GetBrowserCacheMaxAge(fileSystemOptions);

            _s3Client = s3Client;

            options.OnChange((o, n) => OptionsOnChange(o, n, hostingEnvironment));
        }

        /// <summary>
        /// Initializes the protected middleware with ImageSharp command filtering supplied through dependency injection.
        /// </summary>
        /// <param name="name">The S3 configuration name.</param>
        /// <param name="options">The S3 file-system options.</param>
        /// <param name="fileSystemProvider">The S3 file-system provider.</param>
        /// <param name="hostingEnvironment">The Umbraco hosting environment.</param>
        /// <param name="s3Client">The S3 client used to retrieve media.</param>
        /// <param name="requestParser">The ImageSharp command parser.</param>
        /// <param name="requestAuthorizationUtilities">The utilities configured with the registered ImageSharp processors.</param>
        /// <exception cref="ArgumentNullException"><paramref name="requestAuthorizationUtilities" /> is null.</exception>
        protected AWSS3FileSystemMiddleware(string name, IOptionsMonitor<AWSS3FileSystemOptions> options, IAWSS3FileSystemProvider fileSystemProvider, IHostingEnvironment hostingEnvironment, IAmazonS3 s3Client, IRequestParser requestParser, RequestAuthorizationUtilities requestAuthorizationUtilities)
            : this(name, options, fileSystemProvider, hostingEnvironment, s3Client, requestParser)
        {
            _requestAuthorizationUtilities = requestAuthorizationUtilities ?? throw new ArgumentNullException(nameof(requestAuthorizationUtilities));
        }

        /// <summary>
        /// Invokes the middleware pipeline for the current request.
        /// </summary>
        /// <param name="context">The current HTTP context.</param>
        /// <param name="next">The next middleware, invoked for requests the middleware does not serve.</param>
        /// <returns>A task that completes when the response is written or the next middleware returns.</returns>
        public Task InvokeAsync(HttpContext context, RequestDelegate next)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            if (next == null) throw new ArgumentNullException(nameof(next));

            return HandleRequestAsync(context, next);
        }

        /// <summary>
        /// Serves the requested media object from S3, applying HTTP conditional requests and byte ranges.
        /// </summary>
        /// <remarks>
        /// Only GET and HEAD requests are served; other methods continue through the pipeline.
        /// Conditional headers are evaluated locally against a single unconditional metadata read,
        /// following the precedence defined by RFC 9110 section 13.2.2.
        /// </remarks>
        /// <param name="context">The current HTTP context.</param>
        /// <param name="next">The next middleware in the pipeline.</param>
        /// <returns>A task that completes when the response has been written or delegated.</returns>
        private async Task HandleRequestAsync(HttpContext context, RequestDelegate next)
        {
            var request = context.Request;
            var response = context.Response;

            if (!context.Request.Path.StartsWithSegments(_rootPath, StringComparison.InvariantCultureIgnoreCase))
            {
                await next(context).ConfigureAwait(false);
                return;
            }

            bool isHead = HttpMethods.IsHead(request.Method);
            if (!isHead && !HttpMethods.IsGet(request.Method))
            {
                // Media delivery is read-only; other methods are left to the remaining pipeline.
                await next(context).ConfigureAwait(false);
                return;
            }

            CommandCollection commands = _requestParser.ParseRequestCommands(context);
            RequestAuthorizationUtilities? requestAuthorizationUtilities = _requestAuthorizationUtilities
                ?? context.RequestServices?.GetService<RequestAuthorizationUtilities>();
            requestAuthorizationUtilities?.StripUnknownCommands(commands);
            if (commands.Count > 0)
            {
                // The ImageSharp middleware registered at the same pipeline stage handles requests containing
                // recognized commands. Unrelated parameters, such as Umbraco's "v" value, must not prevent
                // this middleware from serving the original media file from S3.
                await next(context).ConfigureAwait(false);
                return;
            }

            string containerPath = $"{_containerRootPath.TrimEnd('/')}/{(request.Path.Value![_rootPath.Length..]).TrimStart('/')}";
            CancellationToken cancellationToken = context.RequestAborted;

            GetObjectMetadataResponse objectProperties;
            try
            {
                objectProperties = await _s3Client.GetObjectMetadataAsync(
                    new GetObjectMetadataRequest
                    {
                        BucketName = _bucketName,
                        Key = containerPath
                    },
                    cancellationToken).ConfigureAwait(false);
            }
            catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                // the bucket or file does not exist, let other middleware handle it
                await next(context).ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // client cancelled the request before it could finish, just ignore
                return;
            }

            long contentLength = objectProperties.ContentLength;
            DateTimeOffset? lastModified = TruncateToSeconds(objectProperties.LastModified);
            EntityTagHeaderValue? entityTag = ParseEntityTag(objectProperties.ETag);

            var responseHeaders = response.GetTypedHeaders();
            responseHeaders.CacheControl =
                new CacheControlHeaderValue
                {
                    Public = true,
                    MustRevalidate = true,
                    MaxAge = _maxAge,
                };
            responseHeaders.LastModified = lastModified;
            responseHeaders.ETag = entityTag;
            responseHeaders.Append(HeaderNames.Vary, "Accept-Encoding");
            responseHeaders.Append(HeaderNames.AcceptRanges, "bytes");

            var requestHeaders = request.GetTypedHeaders();
            int? preconditionStatus = EvaluatePreconditions(requestHeaders, entityTag, lastModified);
            if (preconditionStatus.HasValue)
            {
                response.StatusCode = preconditionStatus.Value;
                return;
            }

            string contentType = objectProperties.Headers.ContentType;
            RangeHeaderValue? rangeHeader = isHead ? null : requestHeaders.Range;

            if (rangeHeader != null
                && string.Equals(rangeHeader.Unit.ToString(), "bytes", StringComparison.OrdinalIgnoreCase)
                && IsRangeConditionSatisfied(requestHeaders.IfRange, entityTag, lastModified))
            {
                IReadOnlyList<ByteRangeSegment> ranges = NormalizeRanges(rangeHeader.Ranges, contentLength);

                if (ranges.Count == 0)
                {
                    response.StatusCode = StatusCodes.Status416RangeNotSatisfiable;
                    responseHeaders.ContentRange = new ContentRangeHeaderValue(contentLength);
                    return;
                }

                if (ranges.Count == 1)
                {
                    ByteRangeSegment range = ranges[0];
                    response.StatusCode = StatusCodes.Status206PartialContent;
                    response.ContentType = contentType;
                    responseHeaders.ContentRange = new ContentRangeHeaderValue(range.From, range.To, contentLength);
                    responseHeaders.ContentLength = range.Length;

                    await CopyObjectRangeAsync(_s3Client, _bucketName, containerPath, range.From, range.To, response.Body, cancellationToken).ConfigureAwait(false);
                    return;
                }

                await WriteMultipartRangesAsync(response, ranges, contentLength, contentType, containerPath, cancellationToken).ConfigureAwait(false);
                return;
            }

            response.StatusCode = StatusCodes.Status200OK;
            response.ContentType = contentType;
            responseHeaders.ContentLength = contentLength;

            if (isHead || contentLength == 0)
            {
                // HEAD responses carry headers only, and an empty object has no byte range to request.
                return;
            }

            await response.StartAsync(cancellationToken).ConfigureAwait(false);
            await CopyObjectRangeAsync(_s3Client, _bucketName, containerPath, 0L, contentLength - 1, response.Body, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Writes a <c>multipart/byteranges</c> response containing every requested range.
        /// </summary>
        /// <param name="response">The response to write.</param>
        /// <param name="ranges">The normalized, satisfiable ranges.</param>
        /// <param name="contentLength">The complete object length.</param>
        /// <param name="contentType">The object content type.</param>
        /// <param name="key">The S3 object key.</param>
        /// <param name="cancellationToken">The request cancellation token.</param>
        /// <returns>A task that completes when every part has been written.</returns>
        private async Task WriteMultipartRangesAsync(HttpResponse response, IReadOnlyList<ByteRangeSegment> ranges,
            long contentLength, string contentType, string key, CancellationToken cancellationToken)
        {
            const string NewLine = "\r\n";
            string boundary = Guid.NewGuid().ToString("N");
            response.StatusCode = StatusCodes.Status206PartialContent;
            response.ContentType = $"multipart/byteranges; boundary={boundary}";

            foreach (ByteRangeSegment range in ranges)
            {
                var partHeaders = new System.Text.StringBuilder()
                    .Append("--").Append(boundary).Append(NewLine);
                if (!string.IsNullOrEmpty(contentType))
                {
                    partHeaders.Append(HeaderNames.ContentType).Append(": ").Append(contentType).Append(NewLine);
                }

                partHeaders
                    .Append(HeaderNames.ContentRange).Append(": ")
                    .Append(new ContentRangeHeaderValue(range.From, range.To, contentLength)).Append(NewLine)
                    .Append(NewLine);

                await response.WriteAsync(partHeaders.ToString(), cancellationToken).ConfigureAwait(false);
                await CopyObjectRangeAsync(_s3Client, _bucketName, key, range.From, range.To, response.Body, cancellationToken).ConfigureAwait(false);
                await response.WriteAsync(NewLine, cancellationToken).ConfigureAwait(false);
            }

            await response.WriteAsync($"--{boundary}--{NewLine}", cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Evaluates the request preconditions against the current object state.
        /// </summary>
        /// <param name="requestHeaders">The typed request headers; malformed values are exposed as absent.</param>
        /// <param name="entityTag">The current object entity tag, or <see langword="null" /> when unknown.</param>
        /// <param name="lastModified">The current object modification date truncated to whole seconds.</param>
        /// <returns>
        /// <see cref="StatusCodes.Status412PreconditionFailed" />, <see cref="StatusCodes.Status304NotModified" />,
        /// or <see langword="null" /> when the request must be served.
        /// </returns>
        internal static int? EvaluatePreconditions(RequestHeaders requestHeaders, EntityTagHeaderValue? entityTag, DateTimeOffset? lastModified)
        {
            IList<EntityTagHeaderValue> ifMatch = requestHeaders.IfMatch;
            if (ifMatch?.Count > 0)
            {
                if (!ifMatch.Any(tag => tag.Equals(EntityTagHeaderValue.Any) || (entityTag != null && tag.Compare(entityTag, useStrongComparison: true))))
                {
                    return StatusCodes.Status412PreconditionFailed;
                }
            }
            else if (requestHeaders.IfUnmodifiedSince is DateTimeOffset ifUnmodifiedSince
                && lastModified.HasValue
                && lastModified.Value > ifUnmodifiedSince)
            {
                return StatusCodes.Status412PreconditionFailed;
            }

            IList<EntityTagHeaderValue> ifNoneMatch = requestHeaders.IfNoneMatch;
            if (ifNoneMatch?.Count > 0)
            {
                if (ifNoneMatch.Any(tag => tag.Equals(EntityTagHeaderValue.Any) || (entityTag != null && tag.Compare(entityTag, useStrongComparison: false))))
                {
                    return StatusCodes.Status304NotModified;
                }
            }
            else if (requestHeaders.IfModifiedSince is DateTimeOffset ifModifiedSince
                && lastModified.HasValue
                && lastModified.Value <= ifModifiedSince)
            {
                return StatusCodes.Status304NotModified;
            }

            return null;
        }

        /// <summary>
        /// Determines whether an <c>If-Range</c> condition allows a partial response.
        /// </summary>
        /// <param name="ifRange">The parsed <c>If-Range</c> header, or <see langword="null" /> when absent or malformed.</param>
        /// <param name="entityTag">The current object entity tag.</param>
        /// <param name="lastModified">The current object modification date truncated to whole seconds.</param>
        /// <returns><see langword="true" /> when the range can be applied; otherwise the full object must be sent.</returns>
        internal static bool IsRangeConditionSatisfied(RangeConditionHeaderValue? ifRange, EntityTagHeaderValue? entityTag, DateTimeOffset? lastModified)
        {
            if (ifRange == null)
            {
                return true;
            }

            if (ifRange.EntityTag != null)
            {
                return entityTag != null && ifRange.EntityTag.Compare(entityTag, useStrongComparison: true);
            }

            return ifRange.LastModified.HasValue
                && lastModified.HasValue
                && ifRange.LastModified.Value == lastModified.Value;
        }

        /// <summary>
        /// Converts requested byte ranges into satisfiable, inclusive offsets within the object.
        /// </summary>
        /// <remarks>
        /// Last positions beyond the object are truncated to its final byte, suffix ranges longer than the
        /// object cover the whole object, and ranges starting beyond the object are discarded (RFC 9110 section 14.1.2).
        /// </remarks>
        /// <param name="ranges">The requested ranges.</param>
        /// <param name="contentLength">The object length in bytes.</param>
        /// <returns>The satisfiable ranges in request order; empty when none can be served.</returns>
        internal static IReadOnlyList<ByteRangeSegment> NormalizeRanges(IEnumerable<RangeItemHeaderValue> ranges, long contentLength)
        {
            var result = new List<ByteRangeSegment>();
            if (ranges == null || contentLength <= 0)
            {
                return result;
            }

            long lastByte = contentLength - 1;
            foreach (RangeItemHeaderValue range in ranges)
            {
                if (range.From.HasValue)
                {
                    long from = range.From.Value;
                    if (from > lastByte)
                    {
                        continue;
                    }

                    long to = range.To.HasValue ? Math.Min(range.To.Value, lastByte) : lastByte;
                    if (to >= from)
                    {
                        result.Add(new ByteRangeSegment(from, to));
                    }
                }
                else if (range.To.HasValue && range.To.Value > 0)
                {
                    long from = Math.Max(contentLength - range.To.Value, 0L);
                    result.Add(new ByteRangeSegment(from, lastByte));
                }
            }

            return result;
        }

        /// <summary>
        /// Copies an inclusive byte range of an S3 object to the output stream and releases the S3 response.
        /// </summary>
        /// <param name="s3Client">The S3 client.</param>
        /// <param name="bucketName">The bucket name.</param>
        /// <param name="key">The object key.</param>
        /// <param name="from">The first byte to copy.</param>
        /// <param name="to">The last byte to copy, inclusive.</param>
        /// <param name="outputStream">The destination stream.</param>
        /// <param name="cancellationToken">The request cancellation token.</param>
        /// <returns>A task that completes when the range has been copied or the client disconnected.</returns>
        private static async Task CopyObjectRangeAsync(IAmazonS3 s3Client, string bucketName, string key,
            long from, long to, Stream outputStream, CancellationToken cancellationToken)
        {
            try
            {
                var request = new GetObjectRequest
                {
                    BucketName = bucketName,
                    Key = key,
                    ByteRange = new ByteRange(from, to)
                };

                // Disposing the response returns the underlying HTTP connection to the pool.
                using GetObjectResponse response = await s3Client.GetObjectAsync(request, cancellationToken).ConfigureAwait(false);
                await response.ResponseStream.CopyToAsync(outputStream, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // client cancelled the request before it could finish, just ignore
            }
        }

        /// <summary>
        /// Parses the S3 entity tag into a typed header value.
        /// </summary>
        /// <param name="etag">The raw S3 entity tag, quoted or unquoted.</param>
        /// <returns>The typed entity tag, or <see langword="null" /> when S3 did not return a valid value.</returns>
        private static EntityTagHeaderValue? ParseEntityTag(string? etag)
        {
            if (string.IsNullOrWhiteSpace(etag))
            {
                return null;
            }

            string value = etag.StartsWith('"') || etag.StartsWith("W/", StringComparison.Ordinal) ? etag : $"\"{etag}\"";
            return EntityTagHeaderValue.TryParse(value, out EntityTagHeaderValue? parsed) ? parsed : null;
        }

        /// <summary>
        /// Truncates a modification date to whole seconds, the precision of HTTP dates.
        /// </summary>
        /// <param name="value">The S3 modification date.</param>
        /// <returns>The truncated UTC date, or <see langword="null" /> when unknown.</returns>
        private static DateTimeOffset? TruncateToSeconds(DateTime? value)
        {
            if (!value.HasValue)
            {
                return null;
            }

            DateTime utc = value.Value.Kind == DateTimeKind.Local ? value.Value.ToUniversalTime() : DateTime.SpecifyKind(value.Value, DateTimeKind.Utc);
            return new DateTimeOffset(utc.Ticks - (utc.Ticks % TimeSpan.TicksPerSecond), TimeSpan.Zero);
        }

        /// <summary>
        /// Represents an inclusive, satisfiable byte range within an S3 object.
        /// </summary>
        /// <param name="From">The first byte offset.</param>
        /// <param name="To">The last byte offset, inclusive.</param>
        internal readonly record struct ByteRangeSegment(long From, long To)
        {
            /// <summary>
            /// Gets the number of bytes covered by the range.
            /// </summary>
            public long Length => To - From + 1;
        }

        /// <summary>
        /// Applies updated options when configuration changes are detected,
        /// refreshing the virtual path and container root path from the new options.
        /// </summary>
        private void OptionsOnChange(AWSS3FileSystemOptions options, string? name, IHostingEnvironment hostingEnvironment)
        {
            if (name != _name) return;

            _rootPath = hostingEnvironment.ToAbsolute(options.VirtualPath);
            _containerRootPath = AWSS3FileSystemOptions.NormalizeBucketPrefix(options.MediaBucketPrefix, AWSS3FileSystemOptions.DefaultMediaBucketPrefix);
            _maxAge = GetBrowserCacheMaxAge(options);
        }

        /// <summary>
        /// Converts <see cref="AWSS3FileSystemOptions.BrowserCacheMaxAgeDays" /> to the <c>Cache-Control</c> max-age.
        /// </summary>
        /// <param name="options">The filesystem options.</param>
        /// <returns>The configured lifetime; negative values are treated as 0.</returns>
        internal static TimeSpan GetBrowserCacheMaxAge(AWSS3FileSystemOptions options)
            => TimeSpan.FromDays(Math.Max(0, options.BrowserCacheMaxAgeDays));
    }
}
