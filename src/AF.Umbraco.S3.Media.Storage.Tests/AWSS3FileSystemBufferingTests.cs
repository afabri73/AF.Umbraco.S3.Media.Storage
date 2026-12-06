using AF.Umbraco.S3.Media.Storage.Core;
using AF.Umbraco.S3.Media.Storage.Options;
using Amazon.S3;
using Amazon.S3.Model;
using System.Net;
using Xunit;

namespace AF.Umbraco.S3.Media.Storage.Tests;

/// <summary>
/// Verifies how media content is buffered when files are opened or uploaded.
/// </summary>
public sealed class AWSS3FileSystemBufferingTests
{
    /// <summary>
    /// Verifies that small known lengths use memory and large or unknown lengths use a temporary file deleted on close.
    /// </summary>
    [Fact]
    public void CreateBufferStream_ChoosesMemoryOrTemporaryFile()
    {
        AWSS3FileSystem fileSystem = CreateFileSystem(new TestAmazonS3Client(), limitMB: 1);

        using (Stream small = fileSystem.CreateBufferStream(1024 * 1024))
        {
            Assert.IsType<MemoryStream>(small);
        }

        string tempPath;
        using (Stream large = fileSystem.CreateBufferStream((1024 * 1024) + 1))
        {
            FileStream file = Assert.IsType<FileStream>(large);
            tempPath = file.Name;
            Assert.True(File.Exists(tempPath));
        }

        Assert.False(File.Exists(tempPath));
        using Stream unknown = fileSystem.CreateBufferStream(null);
        Assert.IsType<FileStream>(unknown);
    }

    /// <summary>
    /// Verifies that a large object is opened through a seekable temporary file with its full content.
    /// </summary>
    [Fact]
    public void OpenFile_LargeObject_UsesTemporaryFile()
    {
        byte[] content = [.. Enumerable.Range(0, 4096).Select(i => (byte)(i % 251))];
        using var client = new TestAmazonS3Client
        {
            ObjectHandler = (_, _) => Task.FromResult(new GetObjectResponse { ResponseStream = new MemoryStream(content), ContentLength = content.Length })
        };
        AWSS3FileSystem fileSystem = CreateFileSystem(client, limitMB: 0);

        using Stream stream = fileSystem.OpenFile("1234/video.mp4");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);

        Assert.IsType<FileStream>(stream);
        Assert.True(stream.CanSeek);
        Assert.Equal(content, copy.ToArray());
    }

    /// <summary>
    /// Verifies that the asynchronous open used by ImageSharp returns the object content.
    /// </summary>
    [Fact]
    public async Task OpenFileAsync_ReturnsContent()
    {
        byte[] content = [1, 2, 3];
        using var client = new TestAmazonS3Client
        {
            ObjectHandler = (_, _) => Task.FromResult(new GetObjectResponse { ResponseStream = new MemoryStream(content), ContentLength = content.Length })
        };
        AWSS3FileSystem fileSystem = CreateFileSystem(client, limitMB: 16);

        await using Stream stream = await fileSystem.OpenFileAsync("1234/photo.jpg", CancellationToken.None);
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy);

        Assert.Equal(content, copy.ToArray());
        Assert.Equal("media/1234/photo.jpg", client.LastObjectRequestKey);
    }

    /// <summary>
    /// Verifies that the asynchronous open maps a missing object to <see cref="FileNotFoundException" />.
    /// </summary>
    [Fact]
    public async Task OpenFileAsync_MissingObject_ThrowsFileNotFound()
    {
        using var client = new TestAmazonS3Client
        {
            ObjectHandler = (_, _) => Task.FromException<GetObjectResponse>(new AmazonS3Exception("Not found") { StatusCode = HttpStatusCode.NotFound })
        };
        AWSS3FileSystem fileSystem = CreateFileSystem(client, limitMB: 16);

        await Assert.ThrowsAsync<FileNotFoundException>(() => fileSystem.OpenFileAsync("1234/photo.jpg", CancellationToken.None));
    }

    /// <summary>
    /// Verifies that uploads buffered through a temporary file send the complete content to S3.
    /// </summary>
    [Fact]
    public void AddFile_TemporaryFileBuffer_UploadsCompleteContent()
    {
        byte[] content = [.. Enumerable.Range(0, 2048).Select(i => (byte)(i % 13))];
        byte[]? uploaded = null;
        using var client = new TestAmazonS3Client
        {
            PutHandler = (request, _) =>
            {
                if (request.Key == "media/1234/document.pdf")
                {
                    using var copy = new MemoryStream();
                    request.InputStream.CopyTo(copy);
                    uploaded = copy.ToArray();
                }

                return Task.FromResult(new PutObjectResponse());
            }
        };
        AWSS3FileSystem fileSystem = CreateFileSystem(client, limitMB: 0);

        fileSystem.AddFile("1234/document.pdf", new MemoryStream(content));

        Assert.Equal(content, uploaded);
    }

    /// <summary>
    /// Verifies that an upload with invalid image content is rejected with the dedicated exception type and never reaches S3.
    /// </summary>
    [Fact]
    public void AddFile_InvalidImage_ThrowsInvalidImageException()
    {
        bool uploaded = false;
        using var client = new TestAmazonS3Client
        {
            PutHandler = (_, _) =>
            {
                uploaded = true;
                return Task.FromResult(new PutObjectResponse());
            }
        };
        AWSS3FileSystem fileSystem = CreateFileSystem(client, limitMB: 16);

        var exception = Assert.Throws<AF.Umbraco.S3.Media.Storage.Exceptions.AWSS3InvalidImageException>(
            () => fileSystem.AddFile("1234/broken.png", new MemoryStream(System.Text.Encoding.ASCII.GetBytes("not an image"))));

        Assert.IsAssignableFrom<InvalidOperationException>(exception);
        Assert.False(uploaded);
    }

    private static AWSS3FileSystem CreateFileSystem(TestAmazonS3Client client, int limitMB)
    {
        AWSS3FileSystemOptions options = S3TestInfrastructure.CreateOptions();
        options.InMemoryBufferLimitMB = limitMB;
        return S3TestInfrastructure.CreateFileSystem(client, options);
    }
}
