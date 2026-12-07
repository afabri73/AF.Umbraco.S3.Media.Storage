using AF.Umbraco.S3.Media.Storage.Core;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace AF.Umbraco.S3.Media.Storage.Services
{
    /// <summary>
    /// Deletes expired objects under the S3 image cache prefix on a background timer.
    /// </summary>
    /// <remarks>
    /// The sweep runs outside user requests. Every instance that keeps
    /// <see cref="AWSS3CacheRetentionOptions.SweepOnThisInstance" /> enabled runs its own sweep; deletes are
    /// idempotent, so concurrent sweeps are safe but repeat the listing work. For production workloads an S3
    /// lifecycle rule on the cache prefix is the recommended alternative.
    /// </remarks>
    internal sealed class AWSS3CacheRetentionHostedService : BackgroundService
    {
        /// <summary>
        /// Maximum number of keys accepted by a single S3 batch delete.
        /// </summary>
        private const int DeleteBatchSize = 1000;

        /// <summary>
        /// Delay applied after the first failed sweep; it doubles after each further consecutive failure.
        /// </summary>
        private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(1);

        /// <summary>
        /// Highest doubling applied to <see cref="RetryDelay" />, which keeps the computed delay from overflowing.
        /// </summary>
        private const int MaxRetryDoublings = 20;

        /// <summary>
        /// Delay before the first sweep, so the sweep does not compete with application startup.
        /// </summary>
        private static readonly TimeSpan StartupDelay = TimeSpan.FromMinutes(1);

        /// <summary>
        /// Normal-mode interval between sweeps when <see cref="AWSS3CacheRetentionOptions.SweepIntervalHours" /> is not positive.
        /// </summary>
        private static readonly TimeSpan DefaultSweepInterval = TimeSpan.FromHours(12);

        private readonly IOptionsMonitor<AWSS3FileSystemOptions> _options;
        private readonly IAmazonS3 _s3Client;
        private readonly ILogger<AWSS3CacheRetentionHostedService> _logger;
        private readonly TimeProvider _timeProvider;

        /// <summary>
        /// Initializes the retention service.
        /// </summary>
        /// <param name="options">The named S3 filesystem options; read again before every sweep.</param>
        /// <param name="s3Client">The S3 client registered for the package.</param>
        /// <param name="logger">The logger.</param>
        /// <exception cref="ArgumentNullException">A required dependency is null.</exception>
        public AWSS3CacheRetentionHostedService(
            IOptionsMonitor<AWSS3FileSystemOptions> options,
            IAmazonS3 s3Client,
            ILogger<AWSS3CacheRetentionHostedService> logger)
            : this(options, s3Client, logger, TimeProvider.System)
        {
        }

        /// <summary>
        /// Initializes the retention service with an explicit clock, used by tests.
        /// </summary>
        /// <param name="options">The named S3 filesystem options.</param>
        /// <param name="s3Client">The S3 client.</param>
        /// <param name="logger">The logger.</param>
        /// <param name="timeProvider">The clock used to compute the expiry cutoff.</param>
        internal AWSS3CacheRetentionHostedService(
            IOptionsMonitor<AWSS3FileSystemOptions> options,
            IAmazonS3 s3Client,
            ILogger<AWSS3CacheRetentionHostedService> logger,
            TimeProvider timeProvider)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _s3Client = s3Client ?? throw new ArgumentNullException(nameof(s3Client));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        }

        /// <summary>
        /// Runs retention sweeps until the host stops.
        /// </summary>
        /// <param name="stoppingToken">Signals host shutdown.</param>
        /// <returns>A task that completes when the host stops.</returns>
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                await Task.Delay(StartupDelay, _timeProvider, stoppingToken).ConfigureAwait(false);

                int consecutiveFailures = 0;
                while (!stoppingToken.IsCancellationRequested)
                {
                    TimeSpan delay;
                    try
                    {
                        await SweepAsync(stoppingToken).ConfigureAwait(false);
                        consecutiveFailures = 0;
                        delay = GetSettings(_options.Get(AWSS3FileSystemOptions.MediaFileSystemName)).Interval;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        consecutiveFailures++;
                        delay = GetRetryDelay(consecutiveFailures, GetSettings(_options.Get(AWSS3FileSystemOptions.MediaFileSystemName)).Interval);
                        _logger.LogWarning(
                            ex,
                            "{LogPrefix} Unable to apply S3 cache retention cleanup (attempt {Attempt}); retrying in {RetryDelay}.",
                            AWSS3Localization.LogPrefix,
                            consecutiveFailures,
                            delay);
                    }

                    await Task.Delay(delay, _timeProvider, stoppingToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Host shutdown.
            }
        }

        /// <summary>
        /// Lists the cache prefix with <c>ListObjectsV2</c> and deletes objects older than the configured age.
        /// </summary>
        /// <param name="cancellationToken">Cancels the sweep.</param>
        /// <returns>The number of objects deleted.</returns>
        internal async Task<int> SweepAsync(CancellationToken cancellationToken)
        {
            AWSS3FileSystemOptions options = _options.Get(AWSS3FileSystemOptions.MediaFileSystemName);
            RetentionSettings settings = GetSettings(options);
            if (!settings.Enabled || string.IsNullOrWhiteSpace(options.BucketName))
            {
                return 0;
            }

            DateTime cutoff = _timeProvider.GetUtcNow().UtcDateTime.Subtract(settings.MaxAge);
            var request = new ListObjectsRequest
            {
                BucketName = options.BucketName,
                Prefix = AWSS3FileSystemImageCache.BuildCachePath(options.CacheBucketPrefix).TrimEnd('/') + "/"
            };

            int deleted = 0;
            var pending = new List<KeyVersion>(DeleteBatchSize);
            await foreach (ListObjectsResponse page in ListPagesAsync(request, options.UseListObjectsV2, cancellationToken).ConfigureAwait(false))
            {
                foreach (S3Object s3Object in page.S3Objects ?? Enumerable.Empty<S3Object>())
                {
                    if (s3Object.LastModified.HasValue && s3Object.LastModified.Value.ToUniversalTime() < cutoff)
                    {
                        pending.Add(new KeyVersion { Key = s3Object.Key });
                        if (pending.Count == DeleteBatchSize)
                        {
                            deleted += await DeleteBatchAsync(options.BucketName, pending, cancellationToken).ConfigureAwait(false);
                        }
                    }
                }
            }

            if (pending.Count > 0)
            {
                deleted += await DeleteBatchAsync(options.BucketName, pending, cancellationToken).ConfigureAwait(false);
            }

            return deleted;
        }

        /// <summary>
        /// Lists every page under the request prefix with the configured S3 list API.
        /// </summary>
        /// <param name="request">The V1 request describing the listing; in V1 mode its <c>Marker</c> is updated between pages.</param>
        /// <param name="useV2">Whether to use <c>ListObjectsV2</c> instead of <c>ListObjects</c> (V1).</param>
        /// <param name="cancellationToken">Signals host shutdown.</param>
        /// <returns>The pages, as V1 responses.</returns>
        private async IAsyncEnumerable<ListObjectsResponse> ListPagesAsync(
            ListObjectsRequest request,
            bool useV2,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            if (useV2)
            {
                ListObjectsV2Request v2Request = AWSS3ObjectListing.ToV2Request(request);
                ListObjectsV2Response v2Response;
                do
                {
                    v2Response = await _s3Client.ListObjectsV2Async(v2Request, cancellationToken).ConfigureAwait(false);
                    yield return AWSS3ObjectListing.ToV1Response(v2Response);
                    v2Request.ContinuationToken = v2Response.NextContinuationToken;
                }
                while (v2Response.IsTruncated == true && !string.IsNullOrEmpty(v2Response.NextContinuationToken));

                yield break;
            }

            ListObjectsResponse response;
            while (true)
            {
                response = await _s3Client.ListObjectsAsync(request, cancellationToken).ConfigureAwait(false);
                yield return response;

                string? marker = response.IsTruncated == true ? AWSS3ObjectListing.GetNextMarker(response) : null;
                if (string.IsNullOrEmpty(marker) || string.Equals(marker, request.Marker, StringComparison.Ordinal))
                {
                    yield break;
                }

                request.Marker = marker;
            }
        }

        /// <summary>
        /// Deletes a batch of keys and clears the batch.
        /// </summary>
        private async Task<int> DeleteBatchAsync(string bucketName, List<KeyVersion> batch, CancellationToken cancellationToken)
        {
            int count = batch.Count;
            await _s3Client.DeleteObjectsAsync(
                new DeleteObjectsRequest { BucketName = bucketName, Objects = [.. batch] },
                cancellationToken).ConfigureAwait(false);
            batch.Clear();
            return count;
        }

        /// <summary>
        /// Computes the delay before retrying a failed sweep: one minute after the first failure, doubling after each
        /// further consecutive failure, and never longer than the normal sweep interval.
        /// </summary>
        /// <param name="consecutiveFailures">The number of consecutive failed sweeps, starting from 1.</param>
        /// <param name="interval">The normal interval between sweeps, used as the upper bound.</param>
        /// <returns>The delay before the next attempt.</returns>
        internal static TimeSpan GetRetryDelay(int consecutiveFailures, TimeSpan interval)
        {
            int doublings = Math.Clamp(consecutiveFailures - 1, 0, MaxRetryDoublings);
            TimeSpan delay = TimeSpan.FromTicks(RetryDelay.Ticks << doublings);
            return interval > TimeSpan.Zero && delay > interval ? interval : delay;
        }

        /// <summary>
        /// Resolves the effective retention settings, applying test mode when enabled.
        /// </summary>
        /// <param name="options">The filesystem options.</param>
        /// <returns>The effective settings.</returns>
        internal static RetentionSettings GetSettings(AWSS3FileSystemOptions options)
        {
            AWSS3CacheRetentionOptions retention = options.CacheRetention ?? new AWSS3CacheRetentionOptions();
            if (!retention.SweepOnThisInstance)
            {
                return new RetentionSettings(false, TimeSpan.Zero, DefaultSweepInterval);
            }

            if (retention.TestModeEnable)
            {
                return new RetentionSettings(
                    true,
                    TimeSpan.FromMinutes(retention.TestModeMaxAgeMinutes > 0 ? retention.TestModeMaxAgeMinutes : 10),
                    TimeSpan.FromSeconds(retention.TestModeSweepSeconds > 0 ? retention.TestModeSweepSeconds : 30));
            }

            return new RetentionSettings(
                retention.Enabled,
                TimeSpan.FromDays(retention.NumberOfDays > 0 ? retention.NumberOfDays : 90),
                retention.SweepIntervalHours > 0 ? TimeSpan.FromHours(retention.SweepIntervalHours) : DefaultSweepInterval);
        }

        /// <summary>
        /// Effective retention settings for one sweep.
        /// </summary>
        /// <param name="Enabled">Whether the sweep deletes anything.</param>
        /// <param name="MaxAge">Maximum age of cache objects.</param>
        /// <param name="Interval">Delay before the next sweep.</param>
        internal readonly record struct RetentionSettings(bool Enabled, TimeSpan MaxAge, TimeSpan Interval);
    }
}
