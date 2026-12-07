using AF.Umbraco.S3.Media.Storage.Core;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.Extensions.Options;
using SixLabors.ImageSharp.Web;
using SixLabors.ImageSharp.Web.Providers;
using SixLabors.ImageSharp.Web.Resolvers;
using System;
using System.Net;
using System.Threading.Tasks;
using Umbraco.Cms.Core.Hosting;

namespace AF.Umbraco.S3.Media.Storage.Providers
{

    /// <summary>
    /// Resolves source media streams from S3 for ImageSharp processing.
    /// </summary>
    public class AWSS3FileSystemImageProvider : IImageProvider
    {
        /// <summary>
        /// Gets the named S3 filesystem configuration used by this provider.
        /// </summary>
        private readonly string _name;
        /// <summary>
        /// Name of the bucket that stores the source images.
        /// </summary>
        private string _bucketName;
        /// <summary>
        /// Provider of the S3 filesystem that resolves request paths to object keys.
        /// </summary>
        private readonly IAWSS3FileSystemProvider _fileSystemProvider;
        /// <summary>
        /// Absolute virtual path of the media root, for example <c>/media</c>.
        /// </summary>
        private string _rootPath;
        /// <summary>
        /// ImageSharp format utilities used to recognize supported image extensions.
        /// </summary>
        private readonly FormatUtilities _formatUtilities;
        /// <summary>
        /// S3 client used to read source object metadata.
        /// </summary>
        private readonly IAmazonS3 _s3Client;

        /// <summary>
        /// A match function used by the resolver to identify itself as the correct resolver to use.
        /// </summary>
        private Func<HttpContext, bool>? _match;

        /// <summary>
        /// Initializes a new instance of the <see cref="AWSS3FileSystemImageProvider" /> class.
        /// </summary>
        /// <param name="options">The named filesystem options.</param>
        /// <param name="fileSystemProvider">The file system provider.</param>
        /// <param name="hostingEnvironment">The hosting environment.</param>
        /// <param name="formatUtilities">The format utilities.</param>
        /// <param name="s3Client">AWS S3 client.</param>
        public AWSS3FileSystemImageProvider(IOptionsMonitor<AWSS3FileSystemOptions> options, IAWSS3FileSystemProvider fileSystemProvider, IHostingEnvironment hostingEnvironment, FormatUtilities formatUtilities, IAmazonS3 s3Client)
            : this(AWSS3FileSystemOptions.MediaFileSystemName, options, fileSystemProvider, hostingEnvironment, formatUtilities, s3Client)
        { }

        /// <summary>
        /// Creates a new instance of <see cref="AWSS3FileSystemImageProvider" />.
        /// </summary>
        /// <param name="name">The name of the filesystem options to use.</param>
        /// <param name="options">The named filesystem options.</param>
        /// <param name="fileSystemProvider">The provider of the S3 filesystem that stores the source images.</param>
        /// <param name="hostingEnvironment">The hosting environment used to resolve the media virtual path.</param>
        /// <param name="formatUtilities">ImageSharp format utilities used to recognize supported image extensions.</param>
        /// <param name="s3Client">The S3 client used to read source object metadata.</param>
        /// <exception cref="System.ArgumentNullException">
        /// <paramref name="name" />, <paramref name="options" />, <paramref name="hostingEnvironment" />,
        /// <paramref name="fileSystemProvider" />, or <paramref name="formatUtilities" /> is <see langword="null" />.
        /// </exception>
        protected AWSS3FileSystemImageProvider(string name, IOptionsMonitor<AWSS3FileSystemOptions> options, IAWSS3FileSystemProvider fileSystemProvider, IHostingEnvironment hostingEnvironment, FormatUtilities formatUtilities, IAmazonS3 s3Client)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));
            if (hostingEnvironment == null) throw new ArgumentNullException(nameof(hostingEnvironment));

            _name = name ?? throw new ArgumentNullException(nameof(name));
            _fileSystemProvider = fileSystemProvider ?? throw new ArgumentNullException(nameof(fileSystemProvider));
            _formatUtilities = formatUtilities ?? throw new ArgumentNullException(nameof(formatUtilities));

            var fileSystemOptions = options.Get(name);
            _rootPath = hostingEnvironment.ToAbsolute(fileSystemOptions.VirtualPath);
            _bucketName = fileSystemOptions.BucketName;

            _s3Client = s3Client;

            options.OnChange((o, n) => OptionsOnChange(o, n, hostingEnvironment));
        }

        /// <summary>
        /// Determines whether the request targets a supported image extension.
        /// </summary>
        /// <param name="context">The current HTTP context.</param>
        /// <returns><see langword="true" /> when the request contains a supported extension; otherwise, <see langword="false" />.</returns>
        public bool IsValidRequest(HttpContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));

            return _formatUtilities.TryGetExtensionFromUri(context.Request.GetDisplayUrl(), out _);
        }

        /// <summary>
        /// Resolves an existing S3 object for ImageSharp processing.
        /// </summary>
        /// <param name="context">The current HTTP context.</param>
        /// <returns>A resolver for an existing object, or <see langword="null" /> when S3 returns HTTP 404.</returns>
        /// <remarks>Authorization failures are propagated so IAM configuration errors remain observable.</remarks>
        public Task<IImageResolver?> GetAsync(HttpContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));

            return GetResolverAsync(context);
        }

        /// <summary>
        /// Performs the S3 metadata lookup and creates a resolver that reuses the response.
        /// </summary>
        private async Task<IImageResolver?> GetResolverAsync(HttpContext context)
        {
            IAWSS3FileSystem fileSystem = _fileSystemProvider.GetFileSystem(_name);
            string path = context.Request.Path.Value ?? string.Empty;
            var request = new GetObjectMetadataRequest
            {
                BucketName = _bucketName,
                Key = fileSystem.ResolveBucketPath(path)
            };

            try
            {
                GetObjectMetadataResponse response = await _s3Client
                    .GetObjectMetadataAsync(request, context.RequestAborted)
                    .ConfigureAwait(false);
                var metadata = new ImageMetadata(
                    new DateTimeOffset(response.LastModified ?? DateTime.UtcNow).UtcDateTime,
                    response.ContentLength);

                return new AWSS3MediaImageResolver(fileSystem, path, metadata);
            }
            catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                // Objects stored by versions up to 1.4.2 may use the URL-decoded key.
                string? legacyKey = (fileSystem as AWSS3FileSystem)?.ResolveLegacyBucketPath(path);
                if (legacyKey == null)
                {
                    return null;
                }

                try
                {
                    GetObjectMetadataResponse legacyResponse = await _s3Client
                        .GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = _bucketName, Key = legacyKey }, context.RequestAborted)
                        .ConfigureAwait(false);
                    var legacyMetadata = new ImageMetadata(
                        new DateTimeOffset(legacyResponse.LastModified ?? DateTime.UtcNow).UtcDateTime,
                        legacyResponse.ContentLength);

                    return new AWSS3MediaImageResolver(fileSystem, path, legacyMetadata);
                }
                catch (AmazonS3Exception legacyEx) when (legacyEx.StatusCode == HttpStatusCode.NotFound)
                {
                    return null;
                }
            }
        }

        /// <summary>
        /// Gets the ProcessingBehavior value.
        /// </summary>
        public ProcessingBehavior ProcessingBehavior => ProcessingBehavior.CommandOnly;

        /// <summary>
        /// Gets or sets the request match function used to determine whether this provider should handle a request.
        /// </summary>
        public Func<HttpContext, bool> Match
        {
            get => this._match ?? IsMatch;
            set => this._match = value;
        }

        /// <summary>
        /// Determines whether match.
        /// </summary>
        private bool IsMatch(HttpContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));

            return context.Request.Path.StartsWithSegments(_rootPath, StringComparison.InvariantCultureIgnoreCase);
        }

        /// <summary>
        /// Applies updated options when configuration changes are detected.
        /// </summary>
        private void OptionsOnChange(AWSS3FileSystemOptions options, string? name, IHostingEnvironment hostingEnvironment)
        {
            if (!string.Equals(name, _name, StringComparison.Ordinal)) return;

            _rootPath = hostingEnvironment.ToAbsolute(options.VirtualPath);
            _bucketName = options.BucketName;
        }
    }
}
