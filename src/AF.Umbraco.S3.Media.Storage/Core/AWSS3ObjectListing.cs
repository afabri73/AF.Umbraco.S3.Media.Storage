using Amazon.S3.Model;
using System.Linq;

namespace AF.Umbraco.S3.Media.Storage.Core
{
    /// <summary>
    /// Converts between the S3 <c>ListObjects</c> (V1) and <c>ListObjectsV2</c> APIs and resolves V1 pagination markers.
    /// </summary>
    /// <remarks>
    /// Both APIs list the same object keys; they differ only in how pages are requested. The package uses V1 by default
    /// and V2 when <see cref="Options.AWSS3FileSystemOptions.UseListObjectsV2" /> is enabled.
    /// </remarks>
    internal static class AWSS3ObjectListing
    {
        /// <summary>
        /// Creates a V2 request with the bucket, prefix, delimiter, and page size of a V1 request.
        /// </summary>
        /// <param name="request">The V1 request.</param>
        /// <returns>A V2 request for the first page.</returns>
        internal static ListObjectsV2Request ToV2Request(ListObjectsRequest request) =>
            new()
            {
                BucketName = request.BucketName,
                Prefix = request.Prefix,
                Delimiter = request.Delimiter,
                MaxKeys = request.MaxKeys
            };

        /// <summary>
        /// Wraps a V2 page in a V1 response, so callers written for V1 can consume it unchanged.
        /// </summary>
        /// <param name="response">The V2 page.</param>
        /// <returns>A V1 response with the same objects, common prefixes, and truncation flag.</returns>
        internal static ListObjectsResponse ToV1Response(ListObjectsV2Response response) =>
            new()
            {
                S3Objects = response.S3Objects ?? [],
                CommonPrefixes = response.CommonPrefixes ?? [],
                IsTruncated = response.IsTruncated
            };

        /// <summary>
        /// Gets the marker that requests the page after a truncated V1 response.
        /// </summary>
        /// <remarks>
        /// S3 returns <c>NextMarker</c> only when the request has a delimiter. Without one, the next page starts after the
        /// last key of the current page, as the V1 API documents.
        /// </remarks>
        /// <param name="response">The truncated V1 response.</param>
        /// <returns>The next marker, or <see langword="null" /> when the response contains no key to continue from.</returns>
        internal static string? GetNextMarker(ListObjectsResponse response)
        {
            if (!string.IsNullOrEmpty(response.NextMarker))
            {
                return response.NextMarker;
            }

            string? lastKey = response.S3Objects?.LastOrDefault()?.Key;
            string? lastPrefix = response.CommonPrefixes?.LastOrDefault();

            if (lastKey == null)
            {
                return lastPrefix;
            }

            return lastPrefix != null && string.CompareOrdinal(lastPrefix, lastKey) > 0 ? lastPrefix : lastKey;
        }
    }
}
