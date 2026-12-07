using System.Globalization;
using System.Security.Claims;
using AF.Umbraco.S3.Media.Storage.Core;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace AF.Umbraco.S3.Media.Storage.Tests;

/// <summary>
/// Verifies the shared localization helpers.
/// </summary>
public sealed class AWSS3LocalizationTests
{
    /// <summary>
    /// Verifies that the UI culture header is read and neutral Italian maps to it-IT.
    /// </summary>
    [Fact]
    public void TryGetCultureFromHeaders_NeutralItalian_ReturnsItalianItaly()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["X-UMB-Culture"] = "it";

        Assert.True(AWSS3Localization.TryGetCultureFromHeaders(context.Request, out CultureInfo culture));
        Assert.Equal("it-IT", culture.Name);
    }

    /// <summary>
    /// Verifies that the first valid Accept-Language entry wins.
    /// </summary>
    [Fact]
    public void TryGetCultureFromAcceptLanguage_SkipsInvalidEntries()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers.AcceptLanguage = "!!, de-DE;q=0.8, en-US;q=0.5";

        Assert.True(AWSS3Localization.TryGetCultureFromAcceptLanguage(context.Request, out CultureInfo culture));
        Assert.Equal("de-DE", culture.Name);
    }

    /// <summary>
    /// Verifies that culture claims are ignored for anonymous users.
    /// </summary>
    [Fact]
    public void TryGetCultureFromClaims_Anonymous_ReturnsFalse()
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim("culture", "da-DK")]));

        Assert.False(AWSS3Localization.TryGetCultureFromClaims(user, out _));
    }

    /// <summary>
    /// Verifies that a culture claim of an authenticated user is read.
    /// </summary>
    [Fact]
    public void TryGetCultureFromClaims_Authenticated_ReturnsCulture()
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim("locale", "da-DK")], "test"));

        Assert.True(AWSS3Localization.TryGetCultureFromClaims(user, out CultureInfo culture));
        Assert.Equal("da-DK", culture.Name);
    }

    /// <summary>
    /// Verifies that messages fall back to English and that a malformed template does not throw.
    /// </summary>
    [Fact]
    public void GetMessage_MissingKey_UsesDefaultTemplateSafely()
    {
        string message = AWSS3Localization.GetMessage(CultureInfo.GetCultureInfo("it-IT"), "NoSuchKey", "broken {0} {1}", "a");

        Assert.Equal("broken {0} {1} a", message);
    }
}
