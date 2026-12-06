using AF.Umbraco.S3.Media.Storage.Middlewares;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AF.Umbraco.S3.Media.Storage.Tests;

/// <summary>
/// Verifies that the unauthenticated smoke endpoints answer only in Development.
/// </summary>
public sealed class AWSS3SmokeTestsMiddlewareTests
{
    /// <summary>
    /// Verifies the health endpoint answers in Development and passes through in other environments.
    /// </summary>
    /// <param name="environmentName">The host environment.</param>
    /// <param name="expectHandled">Whether the smoke endpoint should answer.</param>
    [Theory]
    [InlineData("Development", true)]
    [InlineData("Production", false)]
    [InlineData("Staging", false)]
    public async Task InvokeAsync_Health_AnswersOnlyInDevelopment(string environmentName, bool expectHandled)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment { EnvironmentName = environmentName });
        using ServiceProvider provider = services.BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = provider };
        context.Request.Method = HttpMethods.Get;
        context.Request.Path = "/smoke/health";
        context.Response.Body = new MemoryStream();
        var middleware = new AWSS3SmokeTestsMiddleware(new StaticFileSystemProvider(null!), NullLogger<AWSS3SmokeTestsMiddleware>.Instance);
        bool nextInvoked = false;

        await middleware.InvokeAsync(context, _ =>
        {
            nextInvoked = true;
            return Task.CompletedTask;
        });

        Assert.Equal(!expectHandled, nextInvoked);
        Assert.Equal(expectHandled, ((MemoryStream)context.Response.Body).Length > 0);
    }
}
