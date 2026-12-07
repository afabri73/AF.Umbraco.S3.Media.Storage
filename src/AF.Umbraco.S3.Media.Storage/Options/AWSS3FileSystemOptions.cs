#nullable enable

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
        public const string MediaFileSystemName = "Media";

        public const string DefaultMediaBucketPrefix = "media";
        public const string DefaultCacheBucketPrefix = "cache";

        private string _mediaBucketPrefix = DefaultMediaBucketPrefix;
        private string _cacheBucketPrefix = DefaultCacheBucketPrefix;

        public string MediaBucketPrefix
        {
            get => _mediaBucketPrefix;
            set => _mediaBucketPrefix = NormalizeBucketPrefix(value, DefaultMediaBucketPrefix);
        }

        public string CacheBucketPrefix
        {
            get => _cacheBucketPrefix;
            set => _cacheBucketPrefix = NormalizeBucketPrefix(value, DefaultCacheBucketPrefix);
        }

        public string Region { get; set; } = null!;

        [Required]
        public string BucketName { get; set; } = null!;

        [Required]
        public string VirtualPath { get; set; } = null!;

        public string BucketHostName { get; set; } = null!;

        public S3CannedACL? CannedACL { get; set; }

        public ServerSideEncryptionMethod? ServerSideEncryptionMethod { get; set; }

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
        public bool Enabled { get; set; } = true;

        [Range(1, 3650)]
        public int NumberOfDays { get; set; } = 90;

        public bool TestModeEnable { get; set; }

        [Range(5, 86400)]
        public int TestModeSweepSeconds { get; set; } = 30;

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
