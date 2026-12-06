using AF.Umbraco.S3.Media.Storage.Options;
using AF.Umbraco.S3.Media.Storage.Services;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Logging.Abstractions;
using System.Net;
using Xunit;

namespace AF.Umbraco.S3.Media.Storage.Tests;

/// <summary>
/// Verifies the S3 connectivity check run at application startup.
/// </summary>
public sealed class AWSS3StartupConnectivityHostedServiceTests
{
    /// <summary>
    /// Verifies that the check uses HeadBucket on the configured bucket.
    /// </summary>
    [Fact]
    public async Task StartAsync_UsesHeadBucket()
    {
        string? bucket = null;
        using var client = new TestAmazonS3Client
        {
            HeadBucketHandler = (request, _) =>
            {
                bucket = request.BucketName;
                return Task.FromResult(new HeadBucketResponse());
            }
        };

        await CreateService(client, failOnStartupCheck: true).StartAsync(CancellationToken.None);

        Assert.Equal("test-bucket", bucket);
    }

    /// <summary>
    /// Verifies that a failed check blocks startup by default.
    /// </summary>
    [Fact]
    public async Task StartAsync_CheckFails_BlocksStartupByDefault()
    {
        using TestAmazonS3Client client = CreateFailingClient();

        await Assert.ThrowsAsync<AmazonS3Exception>(() => CreateService(client, failOnStartupCheck: true).StartAsync(CancellationToken.None));
    }

    /// <summary>
    /// Verifies that FailOnStartupCheck = false lets startup continue after a failed check.
    /// </summary>
    [Fact]
    public async Task StartAsync_CheckFailsWithFailOnStartupCheckDisabled_Continues()
    {
        using TestAmazonS3Client client = CreateFailingClient();

        await CreateService(client, failOnStartupCheck: false).StartAsync(CancellationToken.None);
    }

    private static TestAmazonS3Client CreateFailingClient() =>
        new()
        {
            HeadBucketHandler = (_, _) => Task.FromException<HeadBucketResponse>(new AmazonS3Exception("Forbidden") { StatusCode = HttpStatusCode.Forbidden })
        };

    private static AWSS3StartupConnectivityHostedService CreateService(TestAmazonS3Client client, bool failOnStartupCheck)
    {
        AWSS3FileSystemOptions options = S3TestInfrastructure.CreateOptions();
        options.FailOnStartupCheck = failOnStartupCheck;
        return new AWSS3StartupConnectivityHostedService(client, new StaticOptionsMonitor(options), NullLogger<AWSS3StartupConnectivityHostedService>.Instance);
    }
}
