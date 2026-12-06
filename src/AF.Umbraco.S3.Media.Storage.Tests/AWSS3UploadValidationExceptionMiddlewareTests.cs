using AF.Umbraco.S3.Media.Storage.Middlewares;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Xunit;

namespace AF.Umbraco.S3.Media.Storage.Tests;

/// <summary>
/// Verifies the scope and localization of the upload validation middleware.
/// </summary>
public sealed class AWSS3UploadValidationExceptionMiddlewareTests
{
    /// <summary>
    /// Verifies that requests outside the Management API pass through without changing the culture of the downstream pipeline.
    /// </summary>
    /// <param name="path">The request path.</param>
    [Theory]
    [InlineData("/")]
    [InlineData("/media/1234/photo.jpg")]
    [InlineData("/umbraco/api/custom")]
    public async Task InvokeAsync_OutsideManagementApi_DoesNotChangeCulture(string path)
    {
        CultureInfo cultureInNext = await InvokeAndCaptureCultureAsync(path);

        Assert.Equal(CultureInfo.CurrentUICulture, cultureInNext);
    }

    /// <summary>
    /// Verifies that Management API requests no longer change the culture of the downstream pipeline.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_ManagementApi_DoesNotChangeCulture()
    {
        CultureInfo cultureInNext = await InvokeAndCaptureCultureAsync("/umbraco/management/api/v1/document");

        Assert.Equal(CultureInfo.CurrentUICulture, cultureInNext);
    }

    /// <summary>
    /// Verifies that an invalid image upload is still rejected with a problem localized from the request culture.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_InvalidImageUpload_ReturnsLocalizedProblem()
    {
        var middleware = new AWSS3UploadValidationExceptionMiddleware(NullLogger<AWSS3UploadValidationExceptionMiddleware>.Instance);
        DefaultHttpContext context = CreateContext("/umbraco/management/api/v1/media", "it-IT");
        context.Request.Method = HttpMethods.Post;
        context.Request.ContentType = "multipart/form-data; boundary=test";
        byte[] content = Encoding.ASCII.GetBytes("not an image");
        var file = new FormFile(new MemoryStream(content), 0, content.Length, "file", "broken.png")
        {
            Headers = new HeaderDictionary(),
            ContentType = "image/png"
        };
        context.Request.Form = new FormCollection(new Dictionary<string, StringValues>(), new FormFileCollection { file });
        bool nextInvoked = false;

        await middleware.InvokeAsync(context, _ =>
        {
            nextInvoked = true;
            return Task.CompletedTask;
        });

        Assert.False(nextInvoked);
        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
        using JsonDocument problem = JsonDocument.Parse(((MemoryStream)context.Response.Body).ToArray());
        Assert.Equal("File non valido", problem.RootElement.GetProperty("title").GetString());
        Assert.Contains("broken.png", problem.RootElement.GetProperty("detail").GetString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Verifies that storage alerts raised outside the Management API are not turned into problem details.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_StorageAlertOutsideManagementApi_Propagates()
    {
        var middleware = new AWSS3UploadValidationExceptionMiddleware(NullLogger<AWSS3UploadValidationExceptionMiddleware>.Instance);
        DefaultHttpContext context = CreateContext("/media/1234/photo.jpg", "en-US");

        await Assert.ThrowsAsync<AF.Umbraco.S3.Media.Storage.Exceptions.AWSS3UserAlertException>(() => middleware.InvokeAsync(
            context,
            _ => throw new AF.Umbraco.S3.Media.Storage.Exceptions.AWSS3UserAlertException("cache write failed", new IOException())));
    }

    /// <summary>
    /// Verifies that an invalid image raised by the storage layer is recognized by its exception type and returned as a problem.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_InvalidImageExceptionFromStorage_ReturnsValidationProblem()
    {
        var middleware = new AWSS3UploadValidationExceptionMiddleware(NullLogger<AWSS3UploadValidationExceptionMiddleware>.Instance);
        DefaultHttpContext context = CreateContext("/umbraco/management/api/v1/temporary-file", "en-US");

        await middleware.InvokeAsync(
            context,
            _ => throw new AF.Umbraco.S3.Media.Storage.Exceptions.AWSS3InvalidImageException("broken.png is not a valid image"));

        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
        using JsonDocument problem = JsonDocument.Parse(((MemoryStream)context.Response.Body).ToArray());
        Assert.Contains("broken.png", problem.RootElement.GetProperty("detail").GetString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Verifies that unrelated <see cref="InvalidOperationException"/> instances are no longer treated as invalid images.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_UnrelatedInvalidOperationException_Propagates()
    {
        var middleware = new AWSS3UploadValidationExceptionMiddleware(NullLogger<AWSS3UploadValidationExceptionMiddleware>.Instance);
        DefaultHttpContext context = CreateContext("/umbraco/management/api/v1/media", "en-US");

        await Assert.ThrowsAsync<InvalidOperationException>(() => middleware.InvokeAsync(
            context,
            _ => throw new InvalidOperationException("unrelated failure")));
    }

    private static async Task<CultureInfo> InvokeAndCaptureCultureAsync(string path)
    {
        var middleware = new AWSS3UploadValidationExceptionMiddleware(NullLogger<AWSS3UploadValidationExceptionMiddleware>.Instance);
        DefaultHttpContext context = CreateContext(path, PickDifferentCulture());
        CultureInfo? cultureInNext = null;

        await middleware.InvokeAsync(context, _ =>
        {
            cultureInNext = CultureInfo.CurrentUICulture;
            return Task.CompletedTask;
        });

        return Assert.IsType<CultureInfo>(cultureInNext);
    }

    private static string PickDifferentCulture() =>
        CultureInfo.CurrentUICulture.Name == "da-DK" ? "de-DE" : "da-DK";

    private static DefaultHttpContext CreateContext(string path, string acceptLanguage)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Get;
        context.Request.Path = path;
        context.Request.Headers.AcceptLanguage = acceptLanguage;
        context.Request.Headers["X-UI-Culture"] = acceptLanguage;
        context.Response.Body = new MemoryStream();
        return context;
    }
}
