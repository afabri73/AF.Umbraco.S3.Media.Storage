using AF.Umbraco.S3.Media.Storage.Core;
using Amazon.S3;
using Amazon.S3.Model;
using System.Net;
using Xunit;

namespace AF.Umbraco.S3.Media.Storage.Tests;

/// <summary>
/// Verifies that media paths map to literal S3 keys and that objects stored with the legacy URL-decoded key remain readable.
/// </summary>
public sealed class AWSS3FileSystemBucketPathTests
{
    /// <summary>
    /// Verifies that characters altered by URL decoding are kept literally in the object key.
    /// </summary>
    /// <param name="path">The media path.</param>
    /// <param name="expectedKey">The expected S3 key.</param>
    [Theory]
    [InlineData("1234/a+b.jpg", "media/1234/a+b.jpg")]
    [InlineData("1234/50%25off.jpg", "media/1234/50%25off.jpg")]
    [InlineData("1234/a%20b.jpg", "media/1234/a%20b.jpg")]
    [InlineData("1234/a b.jpg", "media/1234/a b.jpg")]
    [InlineData("1234/caffè ñ 東京.jpg", "media/1234/caffè ñ 東京.jpg")]
    [InlineData("/media/1234/a+b.jpg", "media/1234/a+b.jpg")]
    public void ResolveBucketPath_KeepsCharactersLiterally(string path, string expectedKey)
    {
        AWSS3FileSystem fileSystem = S3TestInfrastructure.CreateFileSystem(new TestAmazonS3Client());

        Assert.Equal(expectedKey, fileSystem.ResolveBucketPath(path));
    }

    /// <summary>
    /// Verifies that the public URL keeps the plus sign instead of turning it into a space.
    /// </summary>
    [Fact]
    public void GetUrl_PlusSign_IsKeptInUrl()
    {
        AWSS3FileSystem fileSystem = S3TestInfrastructure.CreateFileSystem(new TestAmazonS3Client());

        Assert.Equal("/media/1234/a+b.jpg", fileSystem.GetUrl("1234/a+b.jpg"));
    }

    /// <summary>
    /// Verifies that a legacy key is offered only for paths whose decoding would change the key.
    /// </summary>
    /// <param name="path">The media path.</param>
    /// <param name="expectedLegacyKey">The expected legacy key, or null.</param>
    [Theory]
    [InlineData("1234/a+b.jpg", "media/1234/a b.jpg")]
    [InlineData("1234/a%20b.jpg", "media/1234/a b.jpg")]
    [InlineData("1234/a b.jpg", null)]
    [InlineData("1234/plain.jpg", null)]
    public void ResolveLegacyBucketPath_OnlyForDecodablePaths(string path, string? expectedLegacyKey)
    {
        AWSS3FileSystem fileSystem = S3TestInfrastructure.CreateFileSystem(new TestAmazonS3Client());

        Assert.Equal(expectedLegacyKey, fileSystem.ResolveLegacyBucketPath(path));
    }

    /// <summary>
    /// Verifies that an object stored under the literal key is found with a single request.
    /// </summary>
    [Fact]
    public void FileExists_LiteralKey_UsesSingleRequest()
    {
        var requestedKeys = new List<string>();
        using TestAmazonS3Client client = CreateClient(requestedKeys, "media/1234/a+b.jpg");
        AWSS3FileSystem fileSystem = S3TestInfrastructure.CreateFileSystem(client);

        Assert.True(fileSystem.FileExists("1234/a+b.jpg"));
        Assert.Equal(["media/1234/a+b.jpg"], requestedKeys);
    }

    /// <summary>
    /// Verifies that an object stored by earlier versions under the URL-decoded key is still found.
    /// </summary>
    [Fact]
    public void FileExists_LegacyKey_FallsBack()
    {
        var requestedKeys = new List<string>();
        using TestAmazonS3Client client = CreateClient(requestedKeys, "media/1234/a b.jpg");
        AWSS3FileSystem fileSystem = S3TestInfrastructure.CreateFileSystem(client);

        Assert.True(fileSystem.FileExists("1234/a+b.jpg"));
        Assert.Equal(["media/1234/a+b.jpg", "media/1234/a b.jpg"], requestedKeys);
    }

    /// <summary>
    /// Verifies that paths without decodable characters do not trigger an extra request.
    /// </summary>
    [Fact]
    public void FileExists_MissingPlainPath_DoesNotFallBack()
    {
        var requestedKeys = new List<string>();
        using TestAmazonS3Client client = CreateClient(requestedKeys, "media/other.jpg");
        AWSS3FileSystem fileSystem = S3TestInfrastructure.CreateFileSystem(client);

        Assert.False(fileSystem.FileExists("1234/plain.jpg"));
        Assert.Single(requestedKeys);
    }

    /// <summary>
    /// Verifies that reads use the legacy key when only that object exists.
    /// </summary>
    [Fact]
    public void OpenFileAndGetSize_LegacyKey_FallBack()
    {
        var requestedKeys = new List<string>();
        using TestAmazonS3Client client = CreateClient(requestedKeys, "media/1234/a b.jpg", [1, 2, 3]);
        AWSS3FileSystem fileSystem = S3TestInfrastructure.CreateFileSystem(client);

        using Stream stream = fileSystem.OpenFile("1234/a+b.jpg");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);

        Assert.Equal([1, 2, 3], copy.ToArray());
        Assert.Equal(3, fileSystem.GetSize("1234/a+b.jpg"));
        Assert.Equal("media/1234/a b.jpg", client.LastObjectRequestKey);
    }

    /// <summary>
    /// Verifies that a missing object with a decodable path still reports not found after the fallback.
    /// </summary>
    [Fact]
    public void GetSize_MissingEverywhere_ThrowsFileNotFound()
    {
        using TestAmazonS3Client client = CreateClient([], "media/other.jpg");
        AWSS3FileSystem fileSystem = S3TestInfrastructure.CreateFileSystem(client);

        Assert.Throws<FileNotFoundException>(() => fileSystem.GetSize("1234/a+b.jpg"));
    }

    /// <summary>
    /// Verifies that deleting a legacy object removes the URL-decoded key.
    /// </summary>
    [Fact]
    public void DeleteFile_LegacyKeyOnly_DeletesLegacyKey()
    {
        var deletedKeys = new List<string>();
        using TestAmazonS3Client client = CreateClient([], "media/1234/a b.jpg", deletedKeys: deletedKeys);
        AWSS3FileSystem fileSystem = S3TestInfrastructure.CreateFileSystem(client);

        fileSystem.DeleteFile("1234/a+b.jpg");

        Assert.Equal(["media/1234/a b.jpg"], deletedKeys.Where(key => key.StartsWith("media/", StringComparison.Ordinal)));
    }

    /// <summary>
    /// Verifies that deleting an object stored under the literal key never touches a different object named with a space.
    /// </summary>
    [Fact]
    public void DeleteFile_LiteralKeyExists_DeletesLiteralKeyOnly()
    {
        var deletedKeys = new List<string>();
        using TestAmazonS3Client client = CreateClient([], ["media/1234/a+b.jpg", "media/1234/a b.jpg"], deletedKeys: deletedKeys);
        AWSS3FileSystem fileSystem = S3TestInfrastructure.CreateFileSystem(client);

        fileSystem.DeleteFile("1234/a+b.jpg");

        Assert.Equal(["media/1234/a+b.jpg"], deletedKeys.Where(key => key.StartsWith("media/", StringComparison.Ordinal)));
    }

    private static TestAmazonS3Client CreateClient(List<string> requestedKeys, string existingKey, byte[]? content = null, List<string>? deletedKeys = null) =>
        CreateClient(requestedKeys, [existingKey], content, deletedKeys);

    private static TestAmazonS3Client CreateClient(List<string> requestedKeys, string[] existingKeys, byte[]? content = null, List<string>? deletedKeys = null)
    {
        content ??= [];
        return new TestAmazonS3Client
        {
            MetadataHandler = (request, _) =>
            {
                requestedKeys.Add(request.Key);
                return existingKeys.Contains(request.Key)
                    ? Task.FromResult(new GetObjectMetadataResponse { ContentLength = content.Length })
                    : Task.FromException<GetObjectMetadataResponse>(new AmazonS3Exception("Not found") { StatusCode = HttpStatusCode.NotFound });
            },
            ObjectHandler = (request, _) => existingKeys.Contains(request.Key)
                ? Task.FromResult(new GetObjectResponse { ResponseStream = new MemoryStream(content, writable: false) })
                : Task.FromException<GetObjectResponse>(new AmazonS3Exception("Not found") { StatusCode = HttpStatusCode.NotFound }),
            DeleteHandler = (request, _) =>
            {
                deletedKeys?.Add(request.Key);
                return Task.FromResult(new DeleteObjectResponse());
            }
        };
    }
}
