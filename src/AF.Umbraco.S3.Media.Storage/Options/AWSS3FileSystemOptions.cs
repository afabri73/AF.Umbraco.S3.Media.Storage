using Amazon.S3;
using System;
using System.ComponentModel.DataAnnotations;

namespace AF.Umbraco.S3.Media.Storage.Options
{

    /// <summary>
    /// Defines configuration settings for an AWS S3-backed Umbraco filesystem.
    /// </summary>
    public class AWSS3FileSystemOptions
    {
        /// <summary>
        /// Name of the media filesystem options, bound from <c>Umbraco:Storage:AWSS3:Media</c>.
        /// </summary>
        public const string MediaFileSystemName = "Media";

        /// <summary>
        /// S3 key prefix used for original media files when <see cref="MediaBucketPrefix" /> is not configured.
        /// </summary>
        public const string DefaultMediaBucketPrefix = "media";

        /// <summary>
        /// S3 key prefix used for mirrored and ImageSharp cache objects when <see cref="CacheBucketPrefix" /> is not configured.
        /// </summary>
        public const string DefaultCacheBucketPrefix = "cache";

        private string _mediaBucketPrefix = DefaultMediaBucketPrefix;
        private string _cacheBucketPrefix = DefaultCacheBucketPrefix;

        /// <summary>
        /// Gets or sets the S3 key prefix under which original media files are stored.
        /// </summary>
        /// <remarks>
        /// The value is normalized by <see cref="NormalizeBucketPrefix(string, string)" />: slashes are trimmed, backslashes
        /// become slashes, and the result is lowercase. An empty value falls back to <see cref="DefaultMediaBucketPrefix" />.
        /// </remarks>
        public string MediaBucketPrefix
        {
            get => _mediaBucketPrefix;
            set => _mediaBucketPrefix = NormalizeBucketPrefix(value, DefaultMediaBucketPrefix);
        }

        /// <summary>
        /// Gets or sets the S3 key prefix under which mirrored media and ImageSharp transformed images are cached.
        /// </summary>
        /// <remarks>
        /// Normalized like <see cref="MediaBucketPrefix" />. An empty value falls back to <see cref="DefaultCacheBucketPrefix" />.
        /// </remarks>
        public string CacheBucketPrefix
        {
            get => _cacheBucketPrefix;
            set => _cacheBucketPrefix = NormalizeBucketPrefix(value, DefaultCacheBucketPrefix);
        }

        /// <summary>
        /// Gets or sets the AWS region of the bucket, for example <c>eu-west-1</c>.
        /// </summary>
        /// <remarks>
        /// When empty, the region of the shared <c>AWS</c> configuration section or of the S3 client is used.
        /// </remarks>
        public string Region { get; set; } = null!;

        /// <summary>
        /// Gets or sets the name of the S3 bucket that stores media and cache objects. Required; validated at startup.
        /// </summary>
        [Required]
        public string BucketName { get; set; } = null!;

        /// <summary>
        /// Gets or sets the virtual path served by the filesystem, for example <c>~/media</c>. Required.
        /// </summary>
        /// <remarks>
        /// For the media filesystem it is set from Umbraco's <c>UmbracoMediaPath</c> setting.
        /// </remarks>
        [Required]
        public string VirtualPath { get; set; } = null!;

        /// <summary>
        /// Gets or sets an optional public host, such as a CDN or the bucket website endpoint, used to build media URLs.
        /// </summary>
        /// <remarks>
        /// When empty, media URLs stay on the site under <see cref="VirtualPath" /> and are served by the package middleware.
        /// </remarks>
        public string BucketHostName { get; set; } = null!;

        /// <summary>
        /// Gets or sets the canned ACL applied to uploaded objects, or <see langword="null" /> to send no ACL.
        /// </summary>
        /// <remarks>
        /// Any configured value, <c>private</c> included, requires the <c>s3:PutObjectAcl</c> permission.
        /// </remarks>
        public S3CannedACL? CannedACL { get; set; }

        /// <summary>
        /// Gets or sets the server-side encryption method requested for uploaded objects, or <see langword="null" /> to
        /// use the bucket default.
        /// </summary>
        public ServerSideEncryptionMethod? ServerSideEncryptionMethod { get; set; }

        /// <summary>
        /// Gets or sets the settings of the background cleanup of the image cache.
        /// </summary>
        public AWSS3CacheRetentionOptions CacheRetention { get; set; } = new();

        /// <summary>
        /// Gets or sets a value indicating whether media deletes also remove cache entries under the
        /// fixed legacy prefixes <c>cache/</c> and <c>cache/cache/</c> used by earlier versions.
        /// </summary>
        /// <remarks>
        /// Defaults to <see langword="true" /> for compatibility. When <see cref="CacheBucketPrefix" /> is customized
        /// and the bucket is shared, set it to <see langword="false" /> so deletes only touch the configured cache prefix;
        /// it also saves up to four S3 list requests per deleted file. The default is planned to change to
        /// <see langword="false" /> in a future major version.
        /// </remarks>
        public bool DeleteLegacyCachePrefixes { get; set; } = true;

        /// <summary>
        /// Gets or sets the largest object size, in megabytes, buffered in memory when a media file is opened or uploaded.
        /// </summary>
        /// <remarks>
        /// Larger objects, and uploads whose length is unknown, are buffered in a temporary file that is deleted when the
        /// stream is closed, so videos and large PDFs do not put pressure on process memory. Defaults to 16 MB; 0 always
        /// uses a temporary file.
        /// </remarks>
        [Range(0, 2048)]
        public int InMemoryBufferLimitMB { get; set; } = 16;

        /// <summary>
        /// Gets or sets a value indicating whether a failed S3 connectivity check at startup blocks the application.
        /// </summary>
        /// <remarks>
        /// Defaults to <see langword="true" />. Set it to <see langword="false" /> to log the failure as an error and
        /// let the site start, for example while S3 is temporarily unreachable.
        /// </remarks>
        public bool FailOnStartupCheck { get; set; } = true;

        /// <summary>
        /// Gets or sets the browser cache lifetime, in days, sent as <c>Cache-Control: max-age</c> with media served
        /// directly from S3. Defaults to 7.
        /// </summary>
        /// <remarks>
        /// Responses also carry <c>must-revalidate</c>, an entity tag, and <c>Last-Modified</c>, so a browser revalidates
        /// with a conditional request once the lifetime expires. 0 makes browsers revalidate on every request.
        /// </remarks>
        [Range(0, 365)]
        public int BrowserCacheMaxAgeDays { get; set; } = 7;

        /// <summary>
        /// Gets or sets a value indicating whether S3 listings use the <c>ListObjectsV2</c> API instead of
        /// <c>ListObjects</c> (V1). Defaults to <see langword="false" />.
        /// </summary>
        /// <remarks>
        /// Both APIs return the same object keys, so media uploaded by any version of the package are found in either
        /// mode. V2 is the API recommended by AWS; keep V1 for S3-compatible storage that does not support V2. The
        /// setting applies to directory listings, deletes, cache cleanup, and the background retention sweep.
        /// </remarks>
        public bool UseListObjectsV2 { get; set; }

        /// <summary>
        /// Normalizes an S3 key prefix: trims it, replaces backslashes with slashes, removes empty segments and outer
        /// slashes, and converts it to lowercase.
        /// </summary>
        /// <param name="value">The configured prefix.</param>
        /// <param name="defaultPrefix">The prefix returned when <paramref name="value" /> is empty or contains only separators.</param>
        /// <returns>The normalized prefix, without leading or trailing slashes.</returns>
        public static string NormalizeBucketPrefix(string value, string defaultPrefix)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return defaultPrefix;
            }

            string normalized = value.Trim().Replace("\\", "/", StringComparison.Ordinal);
            normalized = string.Join("/", normalized.Split('/', StringSplitOptions.RemoveEmptyEntries));

            return string.IsNullOrWhiteSpace(normalized)
                ? defaultPrefix
                : normalized.ToLowerInvariant();
        }
    }

    /// <summary>
    /// Options that control lifecycle cleanup behavior for the S3 thumbnail cache.
    /// </summary>
    public class AWSS3CacheRetentionOptions
    {
        /// <summary>
        /// Gets or sets a value indicating whether expired cache objects are deleted by the background sweep. Defaults to <see langword="true" />.
        /// </summary>
        /// <remarks>
        /// Set it to <see langword="false" /> when an S3 lifecycle rule on the cache prefix handles expiration.
        /// </remarks>
        public bool Enabled { get; set; } = true;

        /// <summary>
        /// Gets or sets how many days a cache object is kept after its last modification. Defaults to 90.
        /// </summary>
        [Range(1, 3650)]
        public int NumberOfDays { get; set; } = 90;

        /// <summary>
        /// Gets or sets the interval, in hours, between two sweeps outside test mode. Defaults to 12.
        /// </summary>
        /// <remarks>
        /// Each sweep lists every object under the cache prefix, so a shorter interval removes expired objects sooner at
        /// the cost of more S3 list requests.
        /// </remarks>
        [Range(1, 720)]
        public int SweepIntervalHours { get; set; } = 12;

        /// <summary>
        /// Gets or sets a value indicating whether the sweep runs in test mode, using <see cref="TestModeSweepSeconds" />
        /// and <see cref="TestModeMaxAgeMinutes" /> instead of the normal schedule.
        /// </summary>
        /// <remarks>
        /// Test mode overrides <see cref="Enabled" /> and empties the cache continuously. Use it only in test environments.
        /// </remarks>
        public bool TestModeEnable { get; set; }

        /// <summary>
        /// Gets or sets the interval, in seconds, between sweeps in test mode. Defaults to 30.
        /// </summary>
        [Range(5, 86400)]
        public int TestModeSweepSeconds { get; set; } = 30;

        /// <summary>
        /// Gets or sets the age, in minutes, after which cache objects are deleted in test mode. Defaults to 10.
        /// </summary>
        [Range(1, 525600)]
        public int TestModeMaxAgeMinutes { get; set; } = 10;

        /// <summary>
        /// Gets or sets a value indicating whether this application instance runs the background retention sweep.
        /// </summary>
        /// <remarks>
        /// Defaults to <see langword="true" />. In load-balanced deployments, keep it enabled on one instance only,
        /// or disable it everywhere and use an S3 lifecycle rule on the cache prefix instead.
        /// </remarks>
        public bool SweepOnThisInstance { get; set; } = true;
    }
}
