#nullable enable

using Microsoft.AspNetCore.Http;
using System;
using System.Globalization;
using System.Resources;
using System.Security.Claims;

namespace AF.Umbraco.S3.Media.Storage.Core
{
    /// <summary>
    /// Shared log prefix, localized resources, and request culture helpers used across the package.
    /// </summary>
    internal static class AWSS3Localization
    {
        /// <summary>
        /// Prefix written at the start of every package log message.
        /// </summary>
        internal const string LogPrefix = "[AFUS3MS]";

        /// <summary>
        /// Culture used when a message is missing for the requested culture.
        /// </summary>
        internal static readonly CultureInfo FallbackCulture = CultureInfo.GetCultureInfo("en-US");

        private static readonly string[] CultureHeaderNames = ["X-UI-Culture", "X-Ui-Culture", "X-UICulture", "X-Umbraco-Culture", "X-UMB-Culture"];

        private static readonly ResourceManager ResourceManager =
            new("AF.Umbraco.S3.Media.Storage.Core.AWSS3FileSystem", typeof(AWSS3Localization).Assembly);

        /// <summary>
        /// Gets a localized message, falling back to English and then to <paramref name="defaultTemplate" />.
        /// </summary>
        /// <param name="culture">The culture of the message.</param>
        /// <param name="key">The resource key.</param>
        /// <param name="defaultTemplate">The template used when the resource is missing.</param>
        /// <param name="args">The format arguments.</param>
        /// <returns>The formatted message.</returns>
        internal static string GetMessage(CultureInfo culture, string key, string defaultTemplate, params object[] args)
        {
            string template = ResourceManager.GetString(key, culture)
                ?? ResourceManager.GetString(key, FallbackCulture)
                ?? defaultTemplate;

            return SafeFormat(culture, template, args);
        }

        /// <summary>
        /// Formats a template without throwing when it does not match the arguments.
        /// </summary>
        /// <param name="culture">The formatting culture.</param>
        /// <param name="template">The composite format string.</param>
        /// <param name="args">The format arguments.</param>
        /// <returns>The formatted text, or the template followed by the arguments when formatting fails.</returns>
        internal static string SafeFormat(CultureInfo culture, string template, params object[] args)
        {
            if (string.IsNullOrEmpty(template))
            {
                return string.Empty;
            }

            try
            {
                return string.Format(culture, template, args);
            }
            catch (FormatException)
            {
                if (args == null || args.Length == 0)
                {
                    return template;
                }

                return template + " " + string.Join(", ", args);
            }
        }

        /// <summary>
        /// Reads the culture from the Umbraco UI culture request headers.
        /// </summary>
        /// <param name="request">The HTTP request.</param>
        /// <param name="culture">The normalized culture when found.</param>
        /// <returns><see langword="true" /> when a header holds a valid culture.</returns>
        internal static bool TryGetCultureFromHeaders(HttpRequest request, out CultureInfo culture)
        {
            foreach (string headerName in CultureHeaderNames)
            {
                string headerValue = request.Headers[headerName].ToString();
                if (!string.IsNullOrWhiteSpace(headerValue) && TryGetCulture(headerValue, out CultureInfo headerCulture))
                {
                    culture = NormalizeSupportedCulture(headerCulture);
                    return true;
                }
            }

            culture = FallbackCulture;
            return false;
        }

        /// <summary>
        /// Reads the first valid culture from the <c>Accept-Language</c> header.
        /// </summary>
        /// <param name="request">The HTTP request.</param>
        /// <param name="culture">The normalized culture when found.</param>
        /// <returns><see langword="true" /> when the header holds a valid culture.</returns>
        internal static bool TryGetCultureFromAcceptLanguage(HttpRequest request, out CultureInfo culture)
        {
            string acceptLanguage = request.Headers.AcceptLanguage.ToString();
            if (!string.IsNullOrWhiteSpace(acceptLanguage))
            {
                foreach (string token in acceptLanguage.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    string candidate = token.Split(';', StringSplitOptions.RemoveEmptyEntries)[0].Trim();
                    if (TryGetCulture(candidate, out CultureInfo parsedCulture))
                    {
                        culture = NormalizeSupportedCulture(parsedCulture);
                        return true;
                    }
                }
            }

            culture = FallbackCulture;
            return false;
        }

        /// <summary>
        /// Reads the culture from a language, culture, or locale claim of an authenticated user.
        /// </summary>
        /// <param name="user">The current user.</param>
        /// <param name="culture">The normalized culture when found.</param>
        /// <returns><see langword="true" /> when a claim holds a valid culture.</returns>
        internal static bool TryGetCultureFromClaims(ClaimsPrincipal user, out CultureInfo culture)
        {
            culture = FallbackCulture;
            if (user?.Identity?.IsAuthenticated != true)
            {
                return false;
            }

            foreach (Claim claim in user.Claims)
            {
                string type = claim.Type ?? string.Empty;
                if (!type.Contains("lang", StringComparison.OrdinalIgnoreCase) &&
                    !type.Contains("culture", StringComparison.OrdinalIgnoreCase) &&
                    !type.Contains("locale", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (TryGetCulture(claim.Value, out CultureInfo parsedCulture))
                {
                    culture = NormalizeSupportedCulture(parsedCulture);
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Parses a culture name.
        /// </summary>
        /// <param name="value">The culture name.</param>
        /// <param name="culture">The normalized culture when valid.</param>
        /// <returns><see langword="true" /> when <paramref name="value" /> is a known culture.</returns>
        internal static bool TryGetCulture(string value, out CultureInfo culture)
        {
            try
            {
                culture = NormalizeSupportedCulture(CultureInfo.GetCultureInfo(value));
                return true;
            }
            catch (CultureNotFoundException)
            {
                culture = FallbackCulture;
                return false;
            }
        }

        /// <summary>
        /// Maps neutral cultures to the specific culture of the shipped resources.
        /// </summary>
        /// <param name="culture">The culture to normalize.</param>
        /// <returns>The culture used to look up resources.</returns>
        internal static CultureInfo NormalizeSupportedCulture(CultureInfo culture)
        {
            if (culture.Name.Equals("it", StringComparison.OrdinalIgnoreCase))
            {
                return CultureInfo.GetCultureInfo("it-IT");
            }

            return culture;
        }
    }
}
