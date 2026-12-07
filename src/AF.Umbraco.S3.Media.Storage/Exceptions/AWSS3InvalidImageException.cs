#nullable enable

using System;

namespace AF.Umbraco.S3.Media.Storage.Exceptions
{
    /// <summary>
    /// Represents an upload rejected because the file content is not a valid image.
    /// </summary>
    /// <remarks>
    /// Derives from <see cref="InvalidOperationException"/> so existing handlers that catch
    /// <see cref="InvalidOperationException"/> keep working.
    /// </remarks>
    public class AWSS3InvalidImageException : InvalidOperationException
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="AWSS3InvalidImageException"/> class.
        /// </summary>
        /// <param name="message">Localized user-facing message.</param>
        public AWSS3InvalidImageException(string message)
            : base(message)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="AWSS3InvalidImageException"/> class.
        /// </summary>
        /// <param name="message">Localized user-facing message.</param>
        /// <param name="innerException">Inner exception.</param>
        public AWSS3InvalidImageException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }
}
