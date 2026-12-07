#nullable enable

using Microsoft.AspNetCore.StaticFiles;

namespace AF.Umbraco.S3.Media.Storage.Resolvers
{

    /// <summary>
    /// Resolves MIME types using ASP.NET Core's file extension content type provider.
    /// </summary>
    class MimeTypeResolver : IMimeTypeResolver
    {
        /// <summary>
        /// Resolves the MIME type of a file from its extension.
        /// </summary>
        /// <param name="filename">The file name or path.</param>
        /// <returns>The MIME type, or <c>application/octet-stream</c> when the extension is unknown.</returns>
        public string Resolve(string filename)
        {
            new FileExtensionContentTypeProvider().TryGetContentType(filename, out string? contentType);
            return contentType ?? "application/octet-stream";
        }
    }
}
