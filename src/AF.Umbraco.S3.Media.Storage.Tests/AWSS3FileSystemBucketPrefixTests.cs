using AF.Umbraco.S3.Media.Storage.Core;
using AF.Umbraco.S3.Media.Storage.Options;
using AF.Umbraco.S3.Media.Storage.Resolvers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Logging.Abstractions;
using System.Reflection;
using Umbraco.Cms.Core.Hosting;
using Xunit;

namespace AF.Umbraco.S3.Media.Storage.Tests;

/// <summary>
/// Verifies that S3 bucket prefixes stay separate from public Umbraco media URLs.
/// </summary>
public sealed class AWSS3FileSystemBucketPrefixTests
{
    /// <summary>
    /// Verifies that the media bucket prefix is trimmed, uses forward slashes, is lowercased, and falls back to <c>media</c> when empty.
    /// </summary>
    /// <param name="configuredPrefix">The configured prefix.</param>
    /// <param name="expectedPrefix">The expected normalized prefix.</param>
    [Theory]
    [InlineData("", "media")]
    [InlineData("   ", "media")]
    [InlineData("/Tenant-A/Media/", "tenant-a/media")]
    [InlineData(@"Tenant-A\Media", "tenant-a/media")]
    public void MediaBucketPrefix_NormalizesConfiguredValue(string configuredPrefix, string expectedPrefix)
    {
        var options = new AWSS3FileSystemOptions { MediaBucketPrefix = configuredPrefix };

        Assert.Equal(expectedPrefix, options.MediaBucketPrefix);
    }

    /// <summary>
    /// Verifies that the cache bucket prefix is trimmed, uses forward slashes, is lowercased, and falls back to <c>cache</c> when empty.
    /// </summary>
    /// <param name="configuredPrefix">The configured prefix.</param>
    /// <param name="expectedPrefix">The expected normalized prefix.</param>
    [Theory]
    [InlineData("", "cache")]
    [InlineData("   ", "cache")]
    [InlineData("/Tenant-A/Cache/", "tenant-a/cache")]
    [InlineData(@"Tenant-A\Cache", "tenant-a/cache")]
    public void CacheBucketPrefix_NormalizesConfiguredValue(string configuredPrefix, string expectedPrefix)
    {
        var options = new AWSS3FileSystemOptions { CacheBucketPrefix = configuredPrefix };

        Assert.Equal(expectedPrefix, options.CacheBucketPrefix);
    }

    /// <summary>
    /// Verifies that a custom media bucket prefix changes the S3 key but not the public media URL when no bucket host is configured.
    /// </summary>
    [Fact]
    public void GetUrl_CustomMediaBucketPrefixWithoutHost_UsesPublicMediaPath()
    {
        AWSS3FileSystem fileSystem = CreateFileSystem(mediaBucketPrefix: "tenant-a/media");

        Assert.Equal("tenant-a/media/example.jpg", fileSystem.ResolveBucketPath("/media/example.jpg"));
        Assert.Equal("/media/example.jpg", fileSystem.GetUrl("/media/example.jpg"));
    }

    /// <summary>
    /// Verifies that, with a bucket host name, public URLs point to the prefixed S3 key behind that host.
    /// </summary>
    [Fact]
    public void GetUrl_CustomMediaBucketPrefixWithHost_UsesBucketPathBehindHost()
    {
        AWSS3FileSystem fileSystem = CreateFileSystem(
            mediaBucketPrefix: "tenant-a/media",
            bucketHostName: "https://cdn.example.com/");

        Assert.Equal("https://cdn.example.com/tenant-a/media/example.jpg", fileSystem.GetUrl("/media/example.jpg"));
    }

    /// <summary>
    /// Verifies that a folder whose name starts with the media prefix, such as <c>media-assets</c>, is not mistaken for the prefix itself.
    /// </summary>
    [Fact]
    public void ResolveBucketPath_DoesNotTreatSiblingPrefixAsDuplicate()
    {
        AWSS3FileSystem fileSystem = CreateFileSystem(mediaBucketPrefix: "media");

        Assert.Equal("media/media-assets/example.jpg", fileSystem.ResolveBucketPath("media-assets/example.jpg"));
        Assert.Equal("media/media-assets/example.jpg", fileSystem.ResolveBucketPath("/media-assets/example.jpg"));
    }

    /// <summary>
    /// Verifies that mirrored cache keys use the configured cache prefix in place of the media prefix.
    /// </summary>
    [Fact]
    public void BuildMirroredCacheKey_CustomPrefixes_UsesConfiguredCacheBucketPrefix()
    {
        AWSS3FileSystem fileSystem = CreateFileSystem(
            mediaBucketPrefix: "tenant-a/media",
            cacheBucketPrefix: "tenant-a/cache");

        MethodInfo method = typeof(AWSS3FileSystem).GetMethod("BuildMirroredCacheKey", BindingFlags.Instance | BindingFlags.NonPublic)!;
        string cacheKey = (string)method.Invoke(fileSystem, ["tenant-a/media/example.jpg"])!;

        Assert.Equal("tenant-a/cache/example.jpg", cacheKey);
    }

    private static AWSS3FileSystem CreateFileSystem(string mediaBucketPrefix, string cacheBucketPrefix = "cache", string bucketHostName = "")
    {
        var options = new AWSS3FileSystemOptions
        {
            BucketName = "test-bucket",
            VirtualPath = "~/media",
            MediaBucketPrefix = mediaBucketPrefix,
            CacheBucketPrefix = cacheBucketPrefix,
            BucketHostName = bucketHostName
        };

        return new AWSS3FileSystem(
            options,
            new TestHostingEnvironment(),
            new FileExtensionContentTypeProvider(),
            NullLogger<AWSS3FileSystem>.Instance,
            new TestMimeTypeResolver(),
            null!,
            new HttpContextAccessor());
    }

    private sealed class TestMimeTypeResolver : IMimeTypeResolver
    {
        /// <inheritdoc />
        public string Resolve(string path) => "application/octet-stream";
    }

    private sealed class TestHostingEnvironment : IHostingEnvironment
    {
        /// <inheritdoc />
        public string ApplicationId => "test";

        /// <inheritdoc />
        public string ApplicationPhysicalPath => "/";

        /// <inheritdoc />
        public string ApplicationVirtualPath => "/";

        /// <inheritdoc />
        public string SiteName => "test";

        /// <inheritdoc />
        public string LocalTempPath => "/tmp";

        /// <inheritdoc />
        public bool IsHosted => true;

        /// <inheritdoc />
        public bool IsDebugMode => false;

        /// <inheritdoc />
        public Uri ApplicationMainUrl => new("https://example.com/");

        /// <inheritdoc />
        public string MapPathWebRoot(string path) => path;

        /// <inheritdoc />
        public string MapPathContentRoot(string path) => path;

        /// <inheritdoc />
        public string ToAbsolute(string virtualPath)
        {
            if (virtualPath.StartsWith("~/", StringComparison.Ordinal))
            {
                return "/" + virtualPath[2..];
            }

            return virtualPath;
        }

        /// <inheritdoc />
        public void EnsureApplicationMainUrl(Uri? currentApplicationUrl)
        {
        }
    }
}
