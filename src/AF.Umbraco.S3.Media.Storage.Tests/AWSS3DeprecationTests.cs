using System.Reflection;
using AF.Umbraco.S3.Media.Storage.Core;
using Xunit;

namespace AF.Umbraco.S3.Media.Storage.Tests;

/// <summary>
/// Verifies that unused public types stay available but are marked as deprecated.
/// </summary>
public sealed class AWSS3DeprecationTests
{
    /// <summary>
    /// Verifies that <c>AWSS3ScopedCacheKey</c> is marked obsolete without breaking compilation.
    /// </summary>
    [Fact]
    public void ScopedCacheKey_IsObsoleteWarningOnly()
    {
#pragma warning disable CS0618
        ObsoleteAttribute? attribute = typeof(AWSS3ScopedCacheKey).GetCustomAttribute<ObsoleteAttribute>();
#pragma warning restore CS0618

        Assert.NotNull(attribute);
        Assert.False(attribute.IsError);
    }
}
