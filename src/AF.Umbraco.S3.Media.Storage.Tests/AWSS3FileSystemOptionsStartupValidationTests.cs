using System.Reflection;
using AF.Umbraco.S3.Media.Storage.Extensions;
using AF.Umbraco.S3.Media.Storage.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Umbraco.Cms.Core.DependencyInjection;
using Xunit;

namespace AF.Umbraco.S3.Media.Storage.Tests;

/// <summary>
/// Verifies that file system options are validated when the host starts.
/// </summary>
public sealed class AWSS3FileSystemOptionsStartupValidationTests
{
    private const string Name = "Media";

    /// <summary>
    /// Verifies that a missing bucket name fails startup validation instead of surfacing on the first request.
    /// </summary>
    [Fact]
    public void StartupValidation_MissingBucketName_Throws()
    {
        using ServiceProvider provider = BuildProvider(new Dictionary<string, string?>());

        var exception = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IStartupValidator>().Validate());

        Assert.Contains(exception.Failures, failure => failure.Contains(nameof(AWSS3FileSystemOptions.BucketName), StringComparison.Ordinal));
    }

    /// <summary>
    /// Verifies that a valid configuration passes startup validation.
    /// </summary>
    [Fact]
    public void StartupValidation_ValidConfiguration_Succeeds()
    {
        using ServiceProvider provider = BuildProvider(new Dictionary<string, string?>
        {
            [$"Umbraco:Storage:AWSS3:{Name}:BucketName"] = "test-bucket",
        });

        provider.GetRequiredService<IStartupValidator>().Validate();
    }

    private static ServiceProvider BuildProvider(Dictionary<string, string?> settings)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        UmbracoBuilderProxy.Create(services).AddAWSS3FileSystem(Name, "~/media");
        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Minimal <see cref="IUmbracoBuilder"/> exposing only <see cref="IUmbracoBuilder.Services"/>.
    /// </summary>
    public class UmbracoBuilderProxy : DispatchProxy
    {
        private IServiceCollection _services = null!;

        internal static IUmbracoBuilder Create(IServiceCollection services)
        {
            IUmbracoBuilder builder = Create<IUmbracoBuilder, UmbracoBuilderProxy>();
            ((UmbracoBuilderProxy)(object)builder)._services = services;
            return builder;
        }

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod?.Name == "get_Services"
                ? _services
                : throw new NotSupportedException(targetMethod?.Name);
    }
}
