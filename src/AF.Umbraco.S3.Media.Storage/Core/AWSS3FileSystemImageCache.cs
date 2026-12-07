using Amazon.Extensions.NETCore.Setup;
using Amazon.Runtime.CredentialManagement;
using Amazon.Runtime;
using Amazon.S3.Model;
using Amazon.S3;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SixLabors.ImageSharp.Web.Caching.AWS;
using SixLabors.ImageSharp.Web.Caching;
using SixLabors.ImageSharp.Web.Resolvers;
using SixLabors.ImageSharp.Web;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;

namespace AF.Umbraco.S3.Media.Storage.Core
{

    /// <summary>
    /// Persists ImageSharp cache entries in S3.
    /// </summary>
    /// <remarks>
    /// Expired entries are removed by <see cref="Services.AWSS3CacheRetentionHostedService" />, outside user requests.
    /// </remarks>
    public class AWSS3FileSystemImageCache : IImageCache
    {
        /// <summary>
        /// Default root folder used for cached image objects in S3.
        /// </summary>
        private const string DefaultCachePath = "cache";
        /// <summary>
        /// Named filesystem registration used to resolve options.
        /// </summary>
        private readonly string _name;
        /// <summary>
        /// Underlying ImageSharp S3 cache implementation.
        /// </summary>
        private AWSS3StorageCache _baseCache = null;
        /// <summary>
        /// Application configuration used to resolve AWS settings.
        /// </summary>
        private readonly IConfiguration _configuration;
        /// <summary>
        /// Shared AWS S3 client.
        /// </summary>
        private readonly IAmazonS3 _s3Client;
        /// <summary>
        /// Service provider used by ImageSharp cache internals.
        /// </summary>
        private readonly IServiceProvider _serviceProvider;
        /// <summary>
        /// Logger for operational diagnostics.
        /// </summary>
        private readonly ILogger<AWSS3FileSystemImageCache> _logger;
        /// <summary>
        /// Target bucket name used for cache operations.
        /// </summary>
        private string _bucketName = string.Empty;
        /// <summary>
        /// Root folder used for cached image objects in S3.
        /// </summary>
        private string _cachePath = DefaultCachePath;
        /// <summary>
        /// Initializes a new instance of the <see cref="AWSS3FileSystemImageCache" /> class for the media filesystem.
        /// </summary>
        /// <param name="options">The named filesystem options; the cache follows their changes.</param>
        /// <param name="configuration">Application configuration, read for the shared <c>AWS</c> settings.</param>
        /// <param name="s3Client">The package S3 client, reused by the cache when it is an <see cref="Amazon.S3.AmazonS3Client" />.</param>
        /// <param name="serviceProvider">The service provider passed to the underlying ImageSharp AWS cache.</param>
        /// <param name="logger">The logger for cache failures.</param>
        public AWSS3FileSystemImageCache(
            IOptionsMonitor<AWSS3FileSystemOptions> options,
            IConfiguration configuration,
            IAmazonS3 s3Client,
            IServiceProvider serviceProvider,
            ILogger<AWSS3FileSystemImageCache> logger)
            : this(AWSS3FileSystemOptions.MediaFileSystemName, options, configuration, s3Client, serviceProvider, logger)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="AWSS3FileSystemImageCache" /> class for a named filesystem.
        /// </summary>
        /// <param name="name">The name of the filesystem options to use.</param>
        /// <param name="options">The named filesystem options; the cache follows their changes.</param>
        /// <param name="configuration">Application configuration, read for the shared <c>AWS</c> settings.</param>
        /// <param name="s3Client">The package S3 client, reused by the cache when it is an <see cref="Amazon.S3.AmazonS3Client" />.</param>
        /// <param name="serviceProvider">The service provider passed to the underlying ImageSharp AWS cache.</param>
        /// <param name="logger">The logger for cache failures.</param>
        /// <exception cref="System.ArgumentNullException">
        /// <paramref name="name" />, <paramref name="options" />, <paramref name="configuration" />,
        /// <paramref name="serviceProvider" />, or <paramref name="logger" /> is <see langword="null" />.
        /// </exception>
        protected AWSS3FileSystemImageCache(
            string name,
            IOptionsMonitor<AWSS3FileSystemOptions> options,
            IConfiguration configuration,
            IAmazonS3 s3Client,
            IServiceProvider serviceProvider,
            ILogger<AWSS3FileSystemImageCache> logger)
        {
            _name = name ?? throw new ArgumentNullException(nameof(name));

            if (options == null) throw new ArgumentNullException(nameof(options));
            _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));

            _s3Client = s3Client;
            _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));

            var fileSystemOptions = options.Get(name);

            ApplyCacheSettings(fileSystemOptions);

            AWSOptions awsOptions = _configuration.GetAWSOptions();
            AWSS3StorageCacheOptions cacheOptions = GetAWSS3StorageCacheOptions(fileSystemOptions, awsOptions);

            _baseCache = new AWSS3StorageCache(Microsoft.Extensions.Options.Options.Create(cacheOptions), _serviceProvider);

            options.OnChange(OptionsOnChange);
        }

        /// <summary>
        /// Retrieves an existing cache entry for the provided key.
        /// </summary>
        /// <param name="key">The ImageSharp cache key, stored under the configured cache prefix.</param>
        /// <returns>A task containing the cache resolver for the key.</returns>
        public async Task<IImageCacheResolver> GetAsync(string key)
        {
            string cacheAndKey = BuildCacheKey(key);

            return await _baseCache.GetAsync(cacheAndKey);
        }

        /// <summary>
        /// Stores a cache entry in S3.
        /// </summary>
        /// <param name="key">The ImageSharp cache key, stored under the configured cache prefix.</param>
        /// <param name="stream">The transformed image content.</param>
        /// <param name="metadata">The ImageSharp metadata stored with the object.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task SetAsync(string key, Stream stream, ImageCacheMetadata metadata)
        {
            string cacheAndKey = BuildCacheKey(key);
            return SetCoreAsync(cacheAndKey, stream, metadata);
        }

        /// <summary>
        /// Rebuilds cache configuration when named filesystem options change.
        /// </summary>
        private void OptionsOnChange(AWSS3FileSystemOptions options, string name)
        {
            if (name != _name) return;

            AWSOptions awsOptions = _configuration.GetAWSOptions();
            var cacheOptions = GetAWSS3StorageCacheOptions(options, awsOptions);
            ApplyCacheSettings(options);

            _baseCache = new AWSS3StorageCache(Microsoft.Extensions.Options.Options.Create(cacheOptions), _serviceProvider);
        }

        /// <summary>
        /// Writes a cache entry and translates failures into a localized user alert.
        /// </summary>
        private async Task SetCoreAsync(string cacheAndKey, Stream stream, ImageCacheMetadata metadata)
        {
            try
            {
                await _baseCache.SetAsync(cacheAndKey, stream, metadata).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                string fileName = Path.GetFileName(cacheAndKey);
                string userFriendlyName = string.IsNullOrWhiteSpace(fileName) ? "image" : fileName;

                _logger.LogError(ex,
                    "{LogPrefix} S3 cache write failed. Bucket={Bucket}; CacheKey={CacheKey}; ExceptionType={ExceptionType}; InnerExceptionType={InnerExceptionType}; InnerExceptionMessage={InnerExceptionMessage}",
                    AWSS3Localization.LogPrefix,
                    _bucketName,
                    cacheAndKey,
                    ex.GetType().FullName,
                    ex.InnerException?.GetType().FullName ?? "none",
                    ex.InnerException?.Message ?? "none");

                throw new AWSS3UserAlertException(GetLocalizedMessage("CacheToS3FailedMessage", userFriendlyName), ex);
            }
        }

        /// <summary>
        /// Resolves the AWS region used by the cache client.
        /// </summary>
        private string GetRegionName(AWSS3FileSystemOptions options)
        {
            // Prefer the filesystem region, then the shared AWS options, and finally the client configuration.
            string region = options.Region;
            if (string.IsNullOrEmpty(region))
            {
                AWSOptions awsOptions = _configuration.GetAWSOptions();
                if (awsOptions != null && awsOptions.Region != null)
                {
                    region = awsOptions.Region.SystemName;
                }
                else if (_s3Client != null)
                {
                    region = _s3Client.Config?.RegionEndpoint?.SystemName;
                }
            }

            return region;
        }

        /// <summary>
        /// Builds ImageSharp S3 cache options from package settings and AWS credential sources.
        /// </summary>
        /// <param name="awss3FileSystemOptions">Named S3 filesystem options.</param>
        /// <param name="awsOptions">Resolved AWS SDK options.</param>
        /// <returns>The configured ImageSharp S3 cache options.</returns>
        private AWSS3StorageCacheOptions GetAWSS3StorageCacheOptions(AWSS3FileSystemOptions awss3FileSystemOptions, AWSOptions awsOptions)
        {
            AWSS3StorageCacheOptions cacheOptions = new()
            {
                BucketName = awss3FileSystemOptions.BucketName,
                Region = GetRegionName(awss3FileSystemOptions)
            };

            if (_s3Client is AmazonS3Client sharedClient)
            {
                // Reuse the client registered for the package, so the cache uses the same endpoint, path style,
                // and refreshing credential chain (SSO, assume-role, session tokens) as media delivery.
                string bucketName = awss3FileSystemOptions.BucketName;
                cacheOptions.S3ClientFactory = (_, _) => new AmazonS3BucketClient(bucketName, sharedClient, false);
                return cacheOptions;
            }

            // Respect custom S3-compatible endpoints (for example, MinIO) for the thumbnail cache.
            string endpoint = _configuration["AWS:ServiceURL"] ?? _configuration["AWS:ServiceUrl"];
            if (!string.IsNullOrWhiteSpace(endpoint))
            {
                cacheOptions.Endpoint = endpoint;
            }

            // Prefer explicit environment credentials when running locally/in containers.
            string envAccessKey = Environment.GetEnvironmentVariable("AWS_ACCESS_KEY_ID");
            string envSecretKey = Environment.GetEnvironmentVariable("AWS_SECRET_ACCESS_KEY");
            if (!string.IsNullOrWhiteSpace(envAccessKey) && !string.IsNullOrWhiteSpace(envSecretKey))
            {
                cacheOptions.AccessKey = envAccessKey;
                cacheOptions.AccessSecret = envSecretKey;
            }

            // If profile is configured, resolve credentials from shared profile store.
            if (!string.IsNullOrWhiteSpace(awsOptions.Profile))
            {
                var chain = string.IsNullOrWhiteSpace(awsOptions.ProfilesLocation)
                    ? new CredentialProfileStoreChain()
                    : new CredentialProfileStoreChain(awsOptions.ProfilesLocation);

                if (chain.TryGetAWSCredentials(awsOptions.Profile, out AWSCredentials awsCredentials))
                {
                    cacheOptions.AccessKey = awsCredentials.GetCredentials().AccessKey;
                    cacheOptions.AccessSecret = awsCredentials.GetCredentials().SecretKey;
                }
            }

            return cacheOptions;
        }

        /// <summary>
        /// Applies the bucket and cache prefix from configuration to runtime fields.
        /// </summary>
        private void ApplyCacheSettings(AWSS3FileSystemOptions options)
        {
            _bucketName = options.BucketName ?? string.Empty;
            _cachePath = BuildCachePath(options.CacheBucketPrefix);
        }

        private string BuildCacheKey(string key) =>
            string.Concat(_cachePath.TrimEnd('/'), "/", key.TrimStart('/').Replace("\\", "/", StringComparison.Ordinal));

        /// <summary>
        /// Resolves the S3 key prefix used for transformed-image cache objects.
        /// </summary>
        /// <param name="bucketPrefix">The configured cache bucket prefix.</param>
        /// <returns>The cache root prefix without a trailing delimiter.</returns>
        internal static string BuildCachePath(string bucketPrefix)
        {
            string normalizedBucketPrefix = AWSS3FileSystemOptions.NormalizeBucketPrefix(bucketPrefix, AWSS3FileSystemOptions.DefaultCacheBucketPrefix);

            return normalizedBucketPrefix == AWSS3FileSystemOptions.DefaultCacheBucketPrefix
                ? DefaultCachePath
                : normalizedBucketPrefix;
        }

        /// <summary>
        /// Resolves a localized message from resource files with English fallback.
        /// </summary>
        private static string GetLocalizedMessage(string key, params object[] args)
        {
            return AWSS3Localization.GetMessage(CultureInfo.CurrentUICulture, key, "S3 cache operation failed for '{0}'.", args);
        }
    }
}
