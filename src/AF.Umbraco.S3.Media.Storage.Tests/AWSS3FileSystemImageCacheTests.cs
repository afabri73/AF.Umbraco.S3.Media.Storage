using AF.Umbraco.S3.Media.Storage.Core;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using System.Net;
using Xunit;

namespace AF.Umbraco.S3.Media.Storage.Tests;

/// <summary>
/// Verifies that the S3 image cache uses the S3 client registered for the package.
/// </summary>
public sealed class AWSS3FileSystemImageCacheTests
{
    /// <summary>
    /// Verifies that cache lookups go through the shared client, so they inherit its endpoint and refreshing credentials.
    /// </summary>
    [Fact]
    public async Task GetAsync_UsesRegisteredS3Client()
    {
        var requestedKeys = new List<string>();
        using var client = new TestAmazonS3Client
        {
            MetadataHandler = (request, _) =>
            {
                requestedKeys.Add($"{request.BucketName}/{request.Key}");
                return Task.FromException<GetObjectMetadataResponse>(new AmazonS3Exception("Not found") { StatusCode = HttpStatusCode.NotFound });
            }
        };
        using ServiceProvider services = new ServiceCollection().BuildServiceProvider();
        var cache = new AWSS3FileSystemImageCache(
            new StaticOptionsMonitor(S3TestInfrastructure.CreateOptions()),
            new ConfigurationBuilder().Build(),
            client,
            services,
            NullLogger<AWSS3FileSystemImageCache>.Instance);

        var resolver = await cache.GetAsync("1234/photo.jpg/abcdef.jpg");

        Assert.Null(resolver);
        Assert.Equal(["test-bucket/cache/1234/photo.jpg/abcdef.jpg"], requestedKeys);
    }
}
