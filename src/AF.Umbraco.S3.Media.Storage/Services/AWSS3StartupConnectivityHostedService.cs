#nullable enable

using Amazon.S3.Model;
using Amazon.S3;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Threading.Tasks;
using System.Threading;

namespace AF.Umbraco.S3.Media.Storage.Services
{

    /// <summary>
    /// Verifies S3 bucket connectivity at startup with <c>HeadBucket</c>.
    /// </summary>
    /// <remarks>
    /// A failed check blocks application boot unless <see cref="AWSS3FileSystemOptions.FailOnStartupCheck" /> is
    /// <see langword="false" />, in which case it is logged as an error and startup continues.
    /// </remarks>
    internal sealed class AWSS3StartupConnectivityHostedService(
        IAmazonS3 s3Client,
        IOptionsMonitor<AWSS3FileSystemOptions> options,
        ILogger<AWSS3StartupConnectivityHostedService> logger) : IHostedService
    {
        /// <summary>
        /// S3 client used for the <c>HeadBucket</c> check.
        /// </summary>
        private readonly IAmazonS3 _s3Client = s3Client;
        /// <summary>
        /// Named filesystem options providing the media bucket.
        /// </summary>
        private readonly IOptionsMonitor<AWSS3FileSystemOptions> _options = options;
        /// <summary>
        /// Logger for the check result.
        /// </summary>
        private readonly ILogger<AWSS3StartupConnectivityHostedService> _logger = logger;

        /// <summary>
        /// Validates startup connectivity against the configured media bucket.
        /// </summary>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>A task that completes when validation is finished.</returns>
        public async Task StartAsync(CancellationToken cancellationToken)
        {
            AWSS3FileSystemOptions mediaOptions = _options.Get(AWSS3FileSystemOptions.MediaFileSystemName);
            string bucketName = mediaOptions.BucketName;

            if (string.IsNullOrWhiteSpace(bucketName))
            {
                _logger.LogCritical(
                    "{LogPrefix} Missing required bucket configuration for {FileSystemName}.",
                    AWSS3Localization.LogPrefix,
                    AWSS3FileSystemOptions.MediaFileSystemName);
                throw new InvalidOperationException(
                    $"{AWSS3Localization.LogPrefix} Missing required bucket configuration for {AWSS3FileSystemOptions.MediaFileSystemName}.");
            }

            try
            {
                // HeadBucket needs only s3:ListBucket, which media listing already requires,
                // unlike GetBucketLocation, which minimal IAM policies often omit.
                await _s3Client.HeadBucketAsync(
                    new HeadBucketRequest { BucketName = bucketName },
                    cancellationToken).ConfigureAwait(false);

                _logger.LogInformation("{LogPrefix} S3 startup connectivity check passed for bucket {BucketName}.", AWSS3Localization.LogPrefix, bucketName);
            }
            catch (Exception ex) when (!mediaOptions.FailOnStartupCheck && ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "{LogPrefix} S3 startup connectivity check failed for bucket {BucketName}. Startup continues because FailOnStartupCheck is disabled.", AWSS3Localization.LogPrefix, bucketName);
            }
            catch (Exception ex)
            {
                _logger.LogCritical(ex, "{LogPrefix} S3 startup connectivity check failed for bucket {BucketName}. Application startup is blocked.", AWSS3Localization.LogPrefix, bucketName);
                throw;
            }
        }

        /// <summary>
        /// Stops the hosted service.
        /// </summary>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>A completed task.</returns>
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
