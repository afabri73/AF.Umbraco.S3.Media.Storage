using AF.Umbraco.S3.Media.Storage.Core;
using AF.Umbraco.S3.Media.Storage.Options;
using Amazon.S3.Model;
using Xunit;

namespace AF.Umbraco.S3.Media.Storage.Tests;

/// <summary>
/// Verifies the choice between the S3 <c>ListObjects</c> (V1) and <c>ListObjectsV2</c> APIs and V1 pagination.
/// </summary>
public sealed class AWSS3ObjectListingTests
{
    /// <summary>
    /// Verifies that the next V1 marker is <c>NextMarker</c> when present, otherwise the last key or common prefix.
    /// </summary>
    [Fact]
    public void GetNextMarker_UsesNextMarkerThenLastKeyOrPrefix()
    {
        Assert.Equal("m", AWSS3ObjectListing.GetNextMarker(new ListObjectsResponse { NextMarker = "m", S3Objects = [new S3Object { Key = "z" }] }));
        Assert.Equal("media/b.jpg", AWSS3ObjectListing.GetNextMarker(new ListObjectsResponse { S3Objects = [new S3Object { Key = "media/a.jpg" }, new S3Object { Key = "media/b.jpg" }] }));
        Assert.Equal("media/c/", AWSS3ObjectListing.GetNextMarker(new ListObjectsResponse { S3Objects = [new S3Object { Key = "media/b.jpg" }], CommonPrefixes = ["media/c/"] }));
        Assert.Null(AWSS3ObjectListing.GetNextMarker(new ListObjectsResponse()));
    }

    /// <summary>
    /// Verifies that by default a truncated V1 listing without <c>NextMarker</c> continues after the last key and
    /// deletes every page, instead of requesting the first page again.
    /// </summary>
    [Fact]
    public void DeleteDirectory_DefaultV1_PagesWithLastKeyMarker()
    {
        var markers = new List<string?>();
        var deletedKeys = new List<string>();
        using var client = new TestAmazonS3Client
        {
            ListHandler = (request, _) =>
            {
                markers.Add(request.Marker);
                if (!request.Prefix.StartsWith("media/", StringComparison.Ordinal))
                {
                    return Task.FromResult(new ListObjectsResponse());
                }

                return Task.FromResult(request.Marker is null
                    ? new ListObjectsResponse { IsTruncated = true, S3Objects = [new S3Object { Key = "media/dir/a.pdf" }] }
                    : new ListObjectsResponse { IsTruncated = false, S3Objects = [new S3Object { Key = "media/dir/b.pdf" }] });
            },
            ListV2Handler = (_, _) => throw new InvalidOperationException("V2 must not be used by default."),
            DeleteObjectsHandler = (request, _) =>
            {
                deletedKeys.AddRange(request.Objects.Select(o => o.Key));
                return Task.FromResult(new DeleteObjectsResponse());
            }
        };

        S3TestInfrastructure.CreateFileSystem(client).DeleteDirectory("dir");

        Assert.Contains("media/dir/a.pdf", markers);
        Assert.Equal(["media/dir/a.pdf", "media/dir/b.pdf"], deletedKeys);
    }

    /// <summary>
    /// Verifies that with <see cref="AWSS3FileSystemOptions.UseListObjectsV2" /> directory listings use V2 with
    /// continuation tokens and return the same paths.
    /// </summary>
    [Fact]
    public void GetDirectories_UseListObjectsV2_FollowsContinuationTokens()
    {
        var tokens = new List<string?>();
        using var client = new TestAmazonS3Client
        {
            ListHandler = (_, _) => throw new InvalidOperationException("V1 must not be used when V2 is enabled."),
            ListV2Handler = (request, _) =>
            {
                tokens.Add(request.ContinuationToken);
                Assert.Equal("/", request.Delimiter);
                return Task.FromResult(request.ContinuationToken is null
                    ? new ListObjectsV2Response { IsTruncated = true, NextContinuationToken = "t1", CommonPrefixes = ["media/1001/"] }
                    : new ListObjectsV2Response { IsTruncated = false, CommonPrefixes = ["media/1002/"] });
            }
        };
        AWSS3FileSystemOptions options = S3TestInfrastructure.CreateOptions();
        options.UseListObjectsV2 = true;

        string[] directories = [.. S3TestInfrastructure.CreateFileSystem(client, options).GetDirectories(string.Empty)];

        Assert.Equal([null, "t1"], tokens);
        Assert.Equal(2, directories.Length);
        Assert.Contains(directories, d => d.Contains("1001", StringComparison.Ordinal));
        Assert.Contains(directories, d => d.Contains("1002", StringComparison.Ordinal));
    }

    /// <summary>
    /// Verifies that <c>DirectoryExists</c> uses the configured list API.
    /// </summary>
    /// <param name="useV2">The UseListObjectsV2 option.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DirectoryExists_UsesConfiguredListApi(bool useV2)
    {
        int v1Calls = 0;
        int v2Calls = 0;
        using var client = new TestAmazonS3Client
        {
            ListHandler = (_, _) =>
            {
                v1Calls++;
                return Task.FromResult(new ListObjectsResponse { S3Objects = [new S3Object { Key = "media/dir/a.pdf" }] });
            },
            ListV2Handler = (_, _) =>
            {
                v2Calls++;
                return Task.FromResult(new ListObjectsV2Response { S3Objects = [new S3Object { Key = "media/dir/a.pdf" }] });
            }
        };
        AWSS3FileSystemOptions options = S3TestInfrastructure.CreateOptions();
        options.UseListObjectsV2 = useV2;

        Assert.True(S3TestInfrastructure.CreateFileSystem(client, options).DirectoryExists("dir"));
        Assert.Equal(useV2 ? 0 : 1, v1Calls);
        Assert.Equal(useV2 ? 1 : 0, v2Calls);
    }
}
