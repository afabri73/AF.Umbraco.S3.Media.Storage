using AF.Umbraco.S3.Media.Storage.Core;
using AF.Umbraco.S3.Media.Storage.Exceptions;
using Amazon.S3;
using System.Net;
using AF.Umbraco.S3.Media.Storage.Options;
using Amazon.S3.Model;
using Xunit;

namespace AF.Umbraco.S3.Media.Storage.Tests;

/// <summary>
/// Verifies which cache prefixes are cleaned when a media file is deleted.
/// </summary>
public sealed class AWSS3FileSystemCacheDeletionTests
{
    /// <summary>
    /// Verifies that, by default, deletes keep cleaning the fixed legacy prefixes for compatibility.
    /// </summary>
    [Fact]
    public void DeleteFile_DefaultOptions_CleansConfiguredAndLegacyPrefixes()
    {
        List<string> prefixes = DeleteAndCaptureListedPrefixes(deleteLegacyCachePrefixes: null);

        Assert.Contains("tenant-a/cache/1234/photo.jpg/", prefixes);
        Assert.Contains("cache/1234/photo.jpg/", prefixes);
        Assert.Contains("cache/cache/1234/photo.jpg/", prefixes);
    }

    /// <summary>
    /// Verifies that disabling legacy prefixes limits deletes to the configured cache prefix.
    /// </summary>
    [Fact]
    public void DeleteFile_LegacyPrefixesDisabled_CleansConfiguredPrefixOnly()
    {
        List<string> prefixes = DeleteAndCaptureListedPrefixes(deleteLegacyCachePrefixes: false);

        Assert.Equal(["tenant-a/cache/1234/photo.jpg/"], prefixes);
    }

    /// <summary>
    /// Verifies that a cache cleanup failure after a successful delete does not surface as a failed delete.
    /// </summary>
    [Fact]
    public void DeleteFile_CacheCleanupFails_DoesNotThrow()
    {
        var deletedKeys = new List<string>();
        using var client = new TestAmazonS3Client
        {
            DeleteHandler = (request, _) =>
            {
                deletedKeys.Add(request.Key);
                return Task.FromResult(new DeleteObjectResponse());
            },
            ListHandler = (_, _) => Task.FromException<ListObjectsResponse>(new AmazonS3Exception("Slow down") { StatusCode = HttpStatusCode.ServiceUnavailable })
        };
        AWSS3FileSystem fileSystem = S3TestInfrastructure.CreateFileSystem(client);

        fileSystem.DeleteFile("1234/photo.jpg");

        Assert.Contains("media/1234/photo.jpg", deletedKeys);
    }

    /// <summary>
    /// Verifies that a failure deleting the original object is still reported to the user.
    /// </summary>
    [Fact]
    public void DeleteFile_OriginalDeleteFails_ThrowsUserAlert()
    {
        using var client = new TestAmazonS3Client
        {
            DeleteHandler = (_, _) => Task.FromException<DeleteObjectResponse>(new AmazonS3Exception("Failed") { StatusCode = HttpStatusCode.InternalServerError })
        };
        AWSS3FileSystem fileSystem = S3TestInfrastructure.CreateFileSystem(client);

        Assert.Throws<AWSS3UserAlertException>(() => fileSystem.DeleteFile("1234/photo.jpg"));
        Assert.Equal(0, client.ListRequestCount);
    }

    private static List<string> DeleteAndCaptureListedPrefixes(bool? deleteLegacyCachePrefixes)
    {
        var prefixes = new List<string>();
        using var client = new TestAmazonS3Client
        {
            ListHandler = (request, _) =>
            {
                prefixes.Add(request.Prefix);
                return Task.FromResult(new ListObjectsResponse());
            }
        };
        AWSS3FileSystemOptions options = S3TestInfrastructure.CreateOptions();
        options.CacheBucketPrefix = "tenant-a/cache";
        if (deleteLegacyCachePrefixes.HasValue)
        {
            options.DeleteLegacyCachePrefixes = deleteLegacyCachePrefixes.Value;
        }

        AWSS3FileSystem fileSystem = S3TestInfrastructure.CreateFileSystem(client, options);
        fileSystem.DeleteFile("1234/photo.jpg");
        return prefixes;
    }
}
