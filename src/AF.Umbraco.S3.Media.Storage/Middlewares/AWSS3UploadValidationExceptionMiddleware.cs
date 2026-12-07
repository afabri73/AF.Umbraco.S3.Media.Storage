#nullable enable

using AF.Umbraco.S3.Media.Storage.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.Logging;
using SixLabors.ImageSharp;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace AF.Umbraco.S3.Media.Storage.Middlewares
{

    /// <summary>
    /// Intercepts media upload requests and returns localized, user-friendly error payloads.
    /// </summary>
    /// <param name="logger">Logger instance.</param>
    public class AWSS3UploadValidationExceptionMiddleware(ILogger<AWSS3UploadValidationExceptionMiddleware> logger) : IMiddleware
    {
        /// <summary>
        /// Logger for rejected uploads and storage failures.
        /// </summary>
        private readonly ILogger<AWSS3UploadValidationExceptionMiddleware> _logger = logger;
        /// <summary>
        /// Management API path prefix handled by this middleware.
        /// </summary>
        private static readonly PathString ManagementApiPath = new("/umbraco/management/api");

        /// <summary>
        /// Invokes the middleware pipeline.
        /// </summary>
        /// <remarks>
        /// Only Umbraco Management API requests are inspected; every other request passes through untouched.
        /// The request culture is used only to localize the problem details written by this middleware and is
        /// never assigned to <see cref="CultureInfo.CurrentCulture" /> for the rest of the pipeline.
        /// </remarks>
        /// <param name="context">The HTTP context.</param>
        /// <param name="next">The next request delegate.</param>
        /// <returns>A task that completes when request processing is finished.</returns>
        public async Task InvokeAsync(HttpContext context, RequestDelegate next)
        {
            if (!context.Request.Path.StartsWithSegments(ManagementApiPath, StringComparison.OrdinalIgnoreCase))
            {
                await next(context).ConfigureAwait(false);
                return;
            }

            try
            {
                if (await TryRejectInvalidImageSelectionAsync(context).ConfigureAwait(false))
                {
                    return;
                }

                await next(context).ConfigureAwait(false);
            }
            catch (InvalidOperationException ex) when (IsInvalidImageUploadError(context, ex))
            {
                if (context.Response.HasStarted)
                {
                    throw;
                }

                LogInvalidUploadDetails(context, ex);
                await WriteValidationProblemAsync(context, ResolveRequestCulture(context), ex.Message).ConfigureAwait(false);
            }
            catch (AWSS3UserAlertException ex)
            {
                if (context.Response.HasStarted)
                {
                    throw;
                }

                LogStorageAlertDetails(context, ex);
                await WriteStorageProblemAsync(context, ResolveRequestCulture(context), ex.Message).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Attempts to reject Invalid Image Selection asynchronously.
        /// </summary>
        private async Task<bool> TryRejectInvalidImageSelectionAsync(HttpContext context)
        {
            if (!IsMediaMultipartRequest(context.Request))
            {
                return false;
            }

            IFormCollection form = await context.Request.ReadFormAsync(context.RequestAborted).ConfigureAwait(false);
            IFormFile? invalidFile = null;

            foreach (IFormFile file in form.Files.Where(RequiresImageSharpValidation))
            {
                await using Stream stream = file.OpenReadStream();
                try
                {
                    if (Image.DetectFormat(stream) == null)
                    {
                        invalidFile = file;
                        break;
                    }
                }
                catch (Exception ex) when (ex is UnknownImageFormatException || ex is InvalidImageContentException)
                {
                    invalidFile = file;
                    break;
                }
            }

            if (invalidFile is null)
            {
                return false;
            }

            CultureInfo culture = ResolveRequestCulture(context);
            string message = GetLocalizedMessage(culture, "InvalidImageFileMessage", invalidFile.FileName);
            await WriteValidationProblemAsync(context, culture, message).ConfigureAwait(false);
            return true;
        }

        /// <summary>
        /// Determines whether media multipart request.
        /// </summary>
        private static bool IsMediaMultipartRequest(HttpRequest request)
        {
            if (!HttpMethods.IsPost(request.Method) && !HttpMethods.IsPut(request.Method) && !HttpMethods.IsPatch(request.Method))
            {
                return false;
            }

            if (!request.Path.StartsWithSegments("/umbraco/management/api/v1/media", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return request.HasFormContentType;
        }

        /// <summary>
        /// Determines whether the file should be validated with ImageSharp.
        /// </summary>
        private static bool RequiresImageSharpValidation(IFormFile file)
        {
            return ImageSharpValidationFileTypes.RequiresValidation(file.FileName, file.ContentType);
        }

        /// <summary>
        /// Writes a localized <c>400</c> problem details response for an invalid upload.
        /// </summary>
        private static async Task WriteValidationProblemAsync(HttpContext context, CultureInfo culture, string message)
        {
            context.Response.Clear();
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            context.Response.ContentType = "application/problem+json";

            var problemDetails = new ValidationProblemDetails(new Dictionary<string, string[]>
            {
                ["file"] = [message]
            })
            {
                Title = GetLocalizedMessage(culture, "FileValidationErrorTitle"),
                Detail = message,
                Status = StatusCodes.Status400BadRequest
            };

            await context.Response.WriteAsJsonAsync(problemDetails).ConfigureAwait(false);
        }

        /// <summary>
        /// Writes a localized <c>503</c> problem details response for a storage failure.
        /// </summary>
        private static async Task WriteStorageProblemAsync(HttpContext context, CultureInfo culture, string message)
        {
            context.Response.Clear();
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            context.Response.ContentType = "application/problem+json";

            var problemDetails = new ProblemDetails
            {
                Title = GetLocalizedMessage(culture, "StorageOperationFailedTitle"),
                Detail = message,
                Status = StatusCodes.Status503ServiceUnavailable
            };

            await context.Response.WriteAsJsonAsync(problemDetails).ConfigureAwait(false);
        }

        /// <summary>
        /// Gets a localized message for the request culture, falling back to English.
        /// </summary>
        /// <param name="culture">The request culture.</param>
        /// <param name="key">The resource key.</param>
        /// <param name="args">The format arguments.</param>
        /// <returns>The formatted message.</returns>
        private static string GetLocalizedMessage(CultureInfo culture, string key, params object[] args)
        {
            return AWSS3Localization.GetMessage(
                culture,
                key,
                "The selected file '{0}' cannot be saved because the image data is not valid. You may still see a preview before save because preview is generated locally by your browser.",
                args);
        }

        /// <summary>
        /// Determines whether invalid image upload error.
        /// </summary>
        internal static bool IsInvalidImageUploadError(HttpContext context, InvalidOperationException exception)
        {
            if (!context.Request.Path.StartsWithSegments("/umbraco/management/api", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (exception.InnerException is UnknownImageFormatException || exception.InnerException is InvalidImageContentException)
            {
                return true;
            }

            return exception is AWSS3InvalidImageException;
        }

        /// <summary>
        /// Resolves the culture of the problem details from the request culture feature, UI culture headers, user claims,
        /// then <c>Accept-Language</c>; <c>en-US</c> when none is valid.
        /// </summary>
        private static CultureInfo ResolveRequestCulture(HttpContext context)
        {
            var requestCultureFeature = context.Features.Get<IRequestCultureFeature>();
            if (requestCultureFeature?.RequestCulture?.UICulture is CultureInfo featureCulture)
            {
                return AWSS3Localization.NormalizeSupportedCulture(featureCulture);
            }

            if (AWSS3Localization.TryGetCultureFromHeaders(context.Request, out CultureInfo headerCulture))
            {
                return headerCulture;
            }

            if (AWSS3Localization.TryGetCultureFromClaims(context.User, out CultureInfo claimCulture))
            {
                return claimCulture;
            }

            if (AWSS3Localization.TryGetCultureFromAcceptLanguage(context.Request, out CultureInfo acceptLanguageCulture))
            {
                return acceptLanguageCulture;
            }

            return AWSS3Localization.FallbackCulture;
        }

        /// <summary>
        /// Logs a rejected upload with request, user, and exception context.
        /// </summary>
        private void LogInvalidUploadDetails(HttpContext context, InvalidOperationException exception)
        {
            HttpRequest request = context.Request;
            string user = context.User?.Identity?.Name ?? "anonymous";
            string userAgent = request.Headers.UserAgent.ToString();
            string innerType = exception.InnerException?.GetType().FullName ?? "none";
            string innerMessage = exception.InnerException?.Message ?? "none";

            _logger.LogWarning(exception,
                "{LogPrefix} Invalid media upload rejected. TraceId={TraceId}; Method={Method}; Path={Path}; Query={Query}; ContentType={ContentType}; User={User}; UserAgent={UserAgent}; ExceptionType={ExceptionType}; InnerExceptionType={InnerExceptionType}; InnerExceptionMessage={InnerExceptionMessage}",
                AWSS3Localization.LogPrefix,
                context.TraceIdentifier,
                request.Method,
                request.Path.Value,
                request.QueryString.HasValue ? request.QueryString.Value : string.Empty,
                request.ContentType ?? "none",
                user,
                string.IsNullOrWhiteSpace(userAgent) ? "none" : userAgent,
                exception.GetType().FullName,
                innerType,
                innerMessage);
        }

        /// <summary>
        /// Logs a storage failure with request, user, and root exception context.
        /// </summary>
        private void LogStorageAlertDetails(HttpContext context, AWSS3UserAlertException exception)
        {
            HttpRequest request = context.Request;
            string user = context.User?.Identity?.Name ?? "anonymous";
            string userAgent = request.Headers.UserAgent.ToString();
            Exception rootException = exception.GetBaseException();
            string rootType = rootException.GetType().FullName ?? "none";
            string rootMessage = rootException.Message;

            _logger.LogError(exception.InnerException ?? exception,
                "{LogPrefix} Media storage operation failed. TraceId={TraceId}; Method={Method}; Path={Path}; Query={Query}; ContentType={ContentType}; User={User}; UserAgent={UserAgent}; RootExceptionType={RootExceptionType}; RootExceptionMessage={RootExceptionMessage}; UserAlertMessage={UserAlertMessage}",
                AWSS3Localization.LogPrefix,
                context.TraceIdentifier,
                request.Method,
                request.Path.Value,
                request.QueryString.HasValue ? request.QueryString.Value : string.Empty,
                request.ContentType ?? "none",
                user,
                string.IsNullOrWhiteSpace(userAgent) ? "none" : userAgent,
                rootType,
                rootMessage,
                exception.Message);
        }
    }
}
