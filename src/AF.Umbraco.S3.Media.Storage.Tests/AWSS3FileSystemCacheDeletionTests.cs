using AF.Umbraco.S3.Media.Storage.Core;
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
