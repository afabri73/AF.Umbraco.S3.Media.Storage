# API Reference
_Last updated: 2026-12-07_

## Package surface
The package exposes Umbraco-integrated filesystem behavior through its S3 filesystem implementation and registers the required services and middleware automatically.

## Public types and options

| Type or option | Notes |
|---|---|
| `AWSS3FileSystemOptions` | Bound from `Umbraco:Storage:AWSS3:{name}` and validated at startup (`ValidateOnStart`). Options added in 1.5.0: `DeleteLegacyCachePrefixes`, `InMemoryBufferLimitMB`, `FailOnStartupCheck`, `BrowserCacheMaxAgeDays`, `UseListObjectsV2`, `CacheRetention:SweepOnThisInstance`, `CacheRetention:SweepIntervalHours`. `CannedACL` and `ServerSideEncryptionMethod` are nullable and unset by default. |
| `AWSS3UserAlertException` | Storage failure with a localized message, returned as `503` problem details for Management API requests. |
| `AWSS3InvalidImageException` | Upload rejected as an invalid image. Derives from `InvalidOperationException`; returned as `400` problem details for Management API requests. |
| `AWSS3ScopedCacheHash` | ImageSharp cache hash registered by the package. The constructor that takes `IOptions<GlobalSettings>` removes the configured `UmbracoMediaPath` from cache keys; the parameterless constructor assumes `~/media`. |
| `AWSS3ScopedCacheKey` | Not registered by the package. Marked `[Obsolete]` and planned for removal in a future major version. |

## Main runtime responsibilities
- Handle stream upload to S3 for media files.
- Resolve and read media streams from S3.
- Map missing S3 objects to filesystem not-found behavior while preserving authorization failures.
- Route original and transformed media requests between the S3 delivery middleware and ImageSharp.
- Serve `GET` and `HEAD` media requests with RFC 9110 byte ranges and conditional requests.
- Clean expired image-cache objects from a background service.
- Check bucket access at startup with `HeadBucket`.
- Create mirrored and transformed caches only for supported image formats.
- Validate supported raster uploads and return localized validation errors.

## Internal behavior notes
- Non-image cache generation is currently disabled.
- Image cache supports common formats except `bmp`, `tif`, and `tiff`.
- `IAWSS3FileSystem` remains synchronous because it implements Umbraco's filesystem contract; AWS task completion and exception translation are contained inside the shared operation boundary.
- `AWSS3FileSystemImageProvider` performs the source-object metadata request and passes the result to `AWSS3MediaImageResolver`, preventing duplicate metadata reads.
- `AWSS3FileSystemMiddleware` passes requests containing recognized ImageSharp commands to the next middleware. Query parameters unrelated to ImageSharp do not stop direct delivery of the original S3 object.
