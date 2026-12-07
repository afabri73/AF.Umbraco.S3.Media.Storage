using AF.Umbraco.S3.Media.Storage.Core;
using AF.Umbraco.S3.Media.Storage.Interfaces;
using AF.Umbraco.S3.Media.Storage.Options;
using AF.Umbraco.S3.Media.Storage.Providers;
using AF.Umbraco.S3.Media.Storage.Resolvers;
using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Umbraco.Cms.Core.Hosting;

namespace AF.Umbraco.S3.Media.Storage.Tests;

/// <summary>
/// Provides reusable S3 and hosting test doubles for filesystem and ImageSharp regression tests.
/// </summary>
internal static class S3TestInfrastructure
{
    /// <summary>
    /// Creates the standard named filesystem options used by S3 regression tests.
    /// </summary>
    /// <returns>The configured test options.</returns>
    internal static AWSS3FileSystemOptions CreateOptions() =>
        new()
        {
            BucketName = "test-bucket",
            VirtualPath = "~/media"
        };

    /// <summary>
    /// Creates a real filesystem instance backed by the supplied test S3 client.
    /// </summary>
    /// <param name="s3Client">The test S3 client.</param>
    /// <returns>The configured filesystem.</returns>
    internal static AWSS3FileSystem CreateFileSystem(IAmazonS3 s3Client) => CreateFileSystem(s3Client, CreateOptions());

    /// <summary>
    /// Creates a real filesystem instance with explicit options.
    /// </summary>
    /// <param name="s3Client">The test S3 client.</param>
    /// <param name="options">The filesystem options.</param>
    /// <returns>The configured filesystem.</returns>
    internal static AWSS3FileSystem CreateFileSystem(IAmazonS3 s3Client, AWSS3FileSystemOptions options) =>
        new(
            options,
            new TestUmbracoHostingEnvironment(),
            new FileExtensionContentTypeProvider(),
            NullLogger<AWSS3FileSystem>.Instance,
            new TestMimeTypeResolver(),
            s3Client,
            new HttpContextAccessor());
}

/// <summary>
/// Records AWS requests and allows each asynchronous response to be configured independently.
/// </summary>
internal sealed class TestAmazonS3Client : AmazonS3Client
{
    /// <summary>
    /// Initializes a client that never uses network credentials.
    /// </summary>
    internal TestAmazonS3Client()
        : base(new AnonymousAWSCredentials(), RegionEndpoint.USEast1)
    {
    }

    internal Func<GetObjectMetadataRequest, CancellationToken, Task<GetObjectMetadataResponse>>? MetadataHandler { get; init; }

    internal Func<GetObjectRequest, CancellationToken, Task<GetObjectResponse>>? ObjectHandler { get; init; }

    internal Func<ListObjectsRequest, CancellationToken, Task<ListObjectsResponse>>? ListHandler { get; init; }

    internal Func<DeleteObjectRequest, CancellationToken, Task<DeleteObjectResponse>>? DeleteHandler { get; init; }

    internal Func<ListObjectsV2Request, CancellationToken, Task<ListObjectsV2Response>>? ListV2Handler { get; init; }

    internal Func<PutObjectRequest, CancellationToken, Task<PutObjectResponse>>? PutHandler { get; init; }

    internal Func<HeadBucketRequest, CancellationToken, Task<HeadBucketResponse>>? HeadBucketHandler { get; init; }

    internal Func<DeleteObjectsRequest, CancellationToken, Task<DeleteObjectsResponse>>? DeleteObjectsHandler { get; init; }

    internal int MetadataRequestCount { get; private set; }

    internal int ObjectRequestCount { get; private set; }

    internal int ListRequestCount { get; private set; }

    internal int DeleteRequestCount { get; private set; }

    internal string? LastMetadataRequestKey { get; private set; }

    internal string? LastMetadataRequestBucket { get; private set; }

    internal string? LastObjectRequestKey { get; private set; }

    internal CancellationToken LastMetadataCancellationToken { get; private set; }

    /// <inheritdoc />
    public override Task<GetObjectMetadataResponse> GetObjectMetadataAsync(
        GetObjectMetadataRequest request,
        CancellationToken cancellationToken = default)
    {
        MetadataRequestCount++;
        LastMetadataRequestKey = request.Key;
        LastMetadataRequestBucket = request.BucketName;
        LastMetadataCancellationToken = cancellationToken;
        return MetadataHandler?.Invoke(request, cancellationToken)
            ?? Task.FromResult(new GetObjectMetadataResponse());
    }

    /// <inheritdoc />
    public override Task<GetObjectResponse> GetObjectAsync(
        GetObjectRequest request,
        CancellationToken cancellationToken = default)
    {
        ObjectRequestCount++;
        LastObjectRequestKey = request.Key;
        return ObjectHandler?.Invoke(request, cancellationToken)
            ?? Task.FromResult(new GetObjectResponse { ResponseStream = new MemoryStream() });
    }

    /// <inheritdoc />
    public override Task<ListObjectsResponse> ListObjectsAsync(
        ListObjectsRequest request,
        CancellationToken cancellationToken = default)
    {
        ListRequestCount++;
        return ListHandler?.Invoke(request, cancellationToken)
            ?? Task.FromResult(new ListObjectsResponse());
    }

    /// <inheritdoc />
    public override Task<HeadBucketResponse> HeadBucketAsync(
        HeadBucketRequest request,
        CancellationToken cancellationToken = default) =>
        HeadBucketHandler?.Invoke(request, cancellationToken)
            ?? Task.FromResult(new HeadBucketResponse());

    /// <inheritdoc />
    public override Task<PutObjectResponse> PutObjectAsync(
        PutObjectRequest request,
        CancellationToken cancellationToken = default) =>
        PutHandler?.Invoke(request, cancellationToken)
            ?? Task.FromResult(new PutObjectResponse());

    /// <inheritdoc />
    public override Task<ListObjectsV2Response> ListObjectsV2Async(
        ListObjectsV2Request request,
        CancellationToken cancellationToken = default)
    {
        ListRequestCount++;
        return ListV2Handler?.Invoke(request, cancellationToken)
            ?? Task.FromResult(new ListObjectsV2Response());
    }

    /// <inheritdoc />
    public override Task<DeleteObjectsResponse> DeleteObjectsAsync(
        DeleteObjectsRequest request,
        CancellationToken cancellationToken = default)
    {
        DeleteRequestCount++;
        return DeleteObjectsHandler?.Invoke(request, cancellationToken)
            ?? Task.FromResult(new DeleteObjectsResponse());
    }

    /// <inheritdoc />
    public override Task<DeleteObjectResponse> DeleteObjectAsync(
        DeleteObjectRequest request,
        CancellationToken cancellationToken = default)
    {
        DeleteRequestCount++;
        return DeleteHandler?.Invoke(request, cancellationToken)
            ?? Task.FromResult(new DeleteObjectResponse());
    }
}

/// <summary>
/// Supplies one filesystem instance for a named provider lookup.
/// </summary>
/// <param name="fileSystem">The filesystem returned for every name.</param>
internal sealed class StaticFileSystemProvider(IAWSS3FileSystem fileSystem) : IAWSS3FileSystemProvider
{
    /// <inheritdoc />
    public IAWSS3FileSystem GetFileSystem(string name) => fileSystem;
}

/// <summary>
/// Supplies immutable named options to components under test.
/// </summary>
/// <param name="options">The options returned for every name.</param>
internal sealed class StaticOptionsMonitor(AWSS3FileSystemOptions options) : IOptionsMonitor<AWSS3FileSystemOptions>
{
    /// <inheritdoc />
    public AWSS3FileSystemOptions CurrentValue => options;

    /// <inheritdoc />
    public AWSS3FileSystemOptions Get(string? name) => options;

    /// <inheritdoc />
    public IDisposable? OnChange(Action<AWSS3FileSystemOptions, string?> listener) => null;
}

/// <summary>
/// Resolves a stable binary content type for filesystem tests.
/// </summary>
internal sealed class TestMimeTypeResolver : IMimeTypeResolver
{
    /// <inheritdoc />
    public string Resolve(string path) => "application/octet-stream";
}

/// <summary>
/// Maps Umbraco virtual paths without requiring a running host.
/// </summary>
internal sealed class TestUmbracoHostingEnvironment : IHostingEnvironment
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
    public string ToAbsolute(string virtualPath) => virtualPath.StartsWith("~/", StringComparison.Ordinal)
        ? "/" + virtualPath[2..]
        : virtualPath;

    /// <inheritdoc />
    public void EnsureApplicationMainUrl(Uri? currentApplicationUrl)
    {
    }
}

/// <summary>
/// Provides ImageSharp with minimal host paths and inert file providers.
/// </summary>
internal sealed class TestWebHostEnvironment : Microsoft.AspNetCore.Hosting.IWebHostEnvironment
{
    /// <inheritdoc />
    public string ApplicationName { get; set; } = "AF.Umbraco.S3.Media.Storage.Tests";

    /// <inheritdoc />
    public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();

    /// <inheritdoc />
    public string WebRootPath { get; set; } = Path.GetTempPath();

    /// <inheritdoc />
    public string EnvironmentName { get; set; } = Microsoft.Extensions.Hosting.Environments.Development;

    /// <inheritdoc />
    public string ContentRootPath { get; set; } = Path.GetTempPath();

    /// <inheritdoc />
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
}
