using AF.Umbraco.S3.Media.Storage.Core;
using AF.Umbraco.S3.Media.Storage.Extensions;
using AF.Umbraco.S3.Media.Storage.Options;
using Amazon.S3.Model;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SixLabors.ImageSharp.Web.Caching;
using Umbraco.Cms.Core.Configuration.Models;
using Xunit;

namespace AF.Umbraco.S3.Media.Storage.Tests;

/// <summary>
/// Regression tests for small filesystem and cache hash defects.
/// </summary>
public sealed class AWSS3MinorFixesTests
{
    /// <summary>
    /// Verifies that a missing bucket name reports the options parameter instead of the content type provider.
    /// </summary>
    [Fact]
    public void Constructor_MissingBucketName_ReportsOptions()
    {
        AWSS3FileSystemOptions options = S3TestInfrastructure.CreateOptions();
        options.BucketName = null!;
        using var client = new TestAmazonS3Client();

        var exception = Assert.Throws<ArgumentNullException>(() => S3TestInfrastructure.CreateFileSystem(client, options));

        Assert.Equal("options", exception.ParamName);
        Assert.Contains("BucketName", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Verifies that absolute URLs, including bucket host URLs and buckets whose name starts with "http", resolve to the media-relative path.
    /// </summary>
    /// <param name="bucketName">The configured bucket name.</param>
    /// <param name="url">The absolute media URL.</param>
    [Theory]
    [InlineData("test-bucket", "https://example.com/media/1234/photo.jpg")]
    [InlineData("httpmedia", "https://example.com/media/1234/photo.jpg")]
    [InlineData("test-bucket", "https://cdn.example.com/media/1234/photo.jpg")]
    [InlineData("test-bucket", "HTTP://example.com/media/1234/photo.jpg")]
    public void GetRelativePath_AbsoluteUrl_ReturnsMediaRelativePath(string bucketName, string url)
    {
        AWSS3FileSystemOptions options = S3TestInfrastructure.CreateOptions();
        options.BucketName = bucketName;
        using var client = new TestAmazonS3Client();
        AWSS3FileSystem fileSystem = S3TestInfrastructure.CreateFileSystem(client, options);

        Assert.Equal("1234/photo.jpg", fileSystem.GetRelativePath(url));
    }

    /// <summary>
    /// Verifies that a bucket host URL built with a custom media bucket prefix resolves to the media-relative path.
    /// </summary>
    [Fact]
    public void GetRelativePath_BucketHostUrlWithCustomPrefix_ReturnsMediaRelativePath()
    {
        AWSS3FileSystemOptions options = S3TestInfrastructure.CreateOptions();
        options.MediaBucketPrefix = "assets";
        using var client = new TestAmazonS3Client();
        AWSS3FileSystem fileSystem = S3TestInfrastructure.CreateFileSystem(client, options);

        Assert.Equal("1234/photo.jpg", fileSystem.GetRelativePath("https://cdn.example.com/assets/1234/photo.jpg"));
    }

    /// <summary>
    /// Verifies that the extension filter of <c>GetFiles</c> ignores case.
    /// </summary>
    [Fact]
    public void GetFiles_ExtensionFilter_IgnoresCase()
    {
        using var client = new TestAmazonS3Client
        {
            ListHandler = (_, _) => Task.FromResult(new ListObjectsResponse
            {
                S3Objects =
                [
                    new S3Object { Key = "media/1234/upper.JPG" },
                    new S3Object { Key = "media/1234/lower.jpg" },
                    new S3Object { Key = "media/1234/other.png" }
                ]
            })
        };
        AWSS3FileSystem fileSystem = S3TestInfrastructure.CreateFileSystem(client);

        string[] files = [.. fileSystem.GetFiles("1234", "*.jpg")];

        Assert.Equal(2, files.Length);
        Assert.Contains(files, f => f.EndsWith("upper.JPG", StringComparison.Ordinal));
        Assert.Contains(files, f => f.EndsWith("lower.jpg", StringComparison.Ordinal));
    }

    /// <summary>
    /// Verifies that the cache hash removes the configured Umbraco media path, so cache cleanup finds the entries.
    /// </summary>
    [Fact]
    public void ScopedCacheHash_CustomMediaPath_RemovesConfiguredSegment()
    {
        var hash = new AWSS3ScopedCacheHash(Microsoft.Extensions.Options.Options.Create(new GlobalSettings { UmbracoMediaPath = "~/assets" }));

        string key = hash.Create("/assets/1234/photo.jpg?width=100", 12);

        Assert.StartsWith("1234/photo.jpg/", key, StringComparison.Ordinal);
    }

    /// <summary>
    /// Verifies that the default media path keeps the historic cache layout.
    /// </summary>
    [Fact]
    public void ScopedCacheHash_DefaultMediaPath_KeepsLayout()
    {
        string expected = new AWSS3ScopedCacheHash().Create("/media/1234/photo.jpg?width=100", 12);
        var configured = new AWSS3ScopedCacheHash(Microsoft.Extensions.Options.Options.Create(new GlobalSettings()));

        Assert.StartsWith("1234/photo.jpg/", expected, StringComparison.Ordinal);
        Assert.Equal(expected, configured.Create("/media/1234/photo.jpg?width=100", 12));
    }

    /// <summary>
    /// Verifies that dependency injection builds the cache hash from Umbraco global settings.
    /// </summary>
    [Fact]
    public void ScopedCacheHash_FromDependencyInjection_UsesGlobalSettings()
    {
        var services = new ServiceCollection();
        services.Configure<GlobalSettings>(s => s.UmbracoMediaPath = "~/assets");
        AWSS3MediaFileSystemExtensions.ConfigureImageSharp(services);
        using ServiceProvider provider = services.BuildServiceProvider();

        string key = provider.GetRequiredService<ICacheHash>().Create("/assets/1234/photo.jpg?width=100", 12);

        Assert.StartsWith("1234/photo.jpg/", key, StringComparison.Ordinal);
    }
}
