# Architecture

## Overview

`AF.Umbraco.S3.Media.Storage` replaces Umbraco Media filesystem operations with an AWS S3-backed implementation and integrates ImageSharp with an S3 cache layer.

Core goals:

- Store media assets in S3.
- Serve `/media/*` directly from S3.
- Cache only supported image files in S3 and cache transformed images for ImageSharp requests.
- Keep upload validation and error reporting user-friendly and localized.

Compatibility validation hosts:

- `src/Umbraco.Cms.15.x` (`net9.0`, `net10.0`)
- `src/Umbraco.Cms.16.x` (`net9.0`, `net10.0`)
- `src/Umbraco.Cms.17.x` (`net10.0`)
- `src/Umbraco.Cms.18.x` (`net10.0`)

## High-level flow

1. Umbraco bootstraps and `AWSS3Composer` registers services automatically after Umbraco's `ImageSharpComposer` has configured the default image pipeline.
2. `AddAWSS3MediaFileSystem()` is invoked by the composer (no `Program.cs` changes required).
3. `AWSS3StartupConnectivityHostedService` validates S3 connectivity and blocks boot on failure.
4. `UseAWSS3MediaFileSystem()` is applied by the composer via pipeline filters.
5. Original media requests with no recognized ImageSharp commands are served directly from S3, including URLs that contain only unrelated parameters such as Umbraco's cache-busting `v` value.
6. Media write/read operations flow through `AWSS3FileSystem`.
7. ImageSharp requests (`?width=...`) use:
   - `AWSS3FileSystemImageProvider`, registered ahead of Umbraco's catch-all web-root provider, for a per-object metadata lookup and source resolution; missing keys continue through the pipeline for 404 handling.
   - `AWSS3MediaImageResolver` to reuse the provider metadata response and open the source stream without duplicate HEAD requests.
   - `AWSS3FileSystemImageCache` for cache persistence in S3.
8. Cache key grouping is produced by `AWSS3ScopedCacheHash`.

## Components

### Composition and registration

- `AWSS3Composer`
- `AWSS3StartupConnectivityHostedService`
- `AWSS3FileSystemExtensions`
- `AWSS3MediaFileSystemExtensions`

Responsibilities:

- Bind options from configuration.
- Register AWS SDK clients.
- Apply credentials override from environment variables (`AWS_ACCESS_KEY_ID`/`AWS_SECRET_ACCESS_KEY`) when present.
- Validate S3 connectivity at startup and stop application boot on failure.
- Register filesystem, middleware, image provider, and image cache.
- Replace Umbraco media filesystem with S3-backed implementation.
- Keep hosts neutral (no manual `Program.cs` registration required).

### I/O layer

- `IAWSS3FileSystem`
- `IAWSS3FileSystemProvider`
- `AWSS3FileSystemProvider`
- `AWSS3FileSystem`
- `ImageSharpValidationFileTypes`

Responsibilities:

- Resolve virtual paths into S3 object keys.
- Upload/download/delete/list operations.
- Bridge asynchronous AWS SDK operations into Umbraco's synchronous `IFileSystem` contract inside the shared exception-mapping boundary.
- Translate S3 HTTP 404 responses to `FileNotFoundException` while preserving authorization failures.
- Validate supported raster image payloads before write.
- Bypass ImageSharp validation for image formats that are not decoded by the bundled decoders, including SVG.
- Cache maintenance on media delete (mirrored cache + transformed cache paths).
- Media paths map to S3 keys literally; objects stored by versions up to 1.4.2 under the URL-decoded key (`a b.jpg` for `a+b.jpg`) are found through a single read retry on the legacy key, which logs a warning.

### HTTP middleware

- `AWSS3FileSystemMiddleware`
- `AWSS3UploadValidationExceptionMiddleware`

Responsibilities:

- Serve media responses from S3 for `GET` and `HEAD` requests only; other methods continue through the pipeline, and `HEAD` returns headers without downloading the object.
- Evaluate `If-Match`, `If-Unmodified-Since`, `If-None-Match`, `If-Modified-Since`, and `If-Range` locally against one unconditional S3 metadata read, following RFC 9110 precedence; malformed header values are ignored.
- Serve single and multiple byte ranges with the object's real content type, truncating ranges that end beyond the object and answering `416` only when no requested range starts inside it.
- Dispose every S3 object response after streaming so the HTTP connection returns to the pool, including when the client disconnects.
- Strip unregistered ImageSharp commands before routing, so unrelated query parameters do not prevent direct S3 delivery and registered custom commands still reach ImageSharp.
- Convert malformed raster upload failures into API-friendly localized `400` responses, only for Umbraco Management API requests and without changing the culture of the rest of the pipeline.
- Reuse the shared ImageSharp validation format rule so middleware and filesystem behavior stay consistent.

### Imaging layer

- `AWSS3FileSystemImageProvider`
- `AWSS3MediaImageResolver`
- `AWSS3FileSystemImageCache`
- `AWSS3ScopedCacheHash`
- `AWSS3ScopedCacheKey` (legacy helper, not registered, marked `[Obsolete]`)

Responsibilities:

- Resolve source media streams for ImageSharp with one per-object metadata lookup.
- Return no resolver for missing S3 keys so the remaining middleware pipeline can produce HTTP 404.
- Reuse resolved metadata and avoid redundant bucket and metadata requests.
- Persist transformed images in S3 cache.
- Leave retention cleanup to the background retention service, so cache writes never list the bucket.

## Storage layout in S3

- Original media: `media/{path...}` by default, or `{MediaBucketPrefix}/{path...}` when configured.
- Mirrored media cache: `cache/{path...}` by default, or `{CacheBucketPrefix}/{path...}` when configured (supported images only).
- Image cache: `cache/{path...}` by default, or `{CacheBucketPrefix}/{path...}` when configured.
- For ease of management, the cache folder replicates the media folder hierarchy, ensuring a one-to-one correspondence between each media folder and its cache folder.

## Retention strategy

Retention runs in `AWSS3CacheRetentionHostedService`, a background service outside user requests:

- The first sweep starts one minute after application startup; later sweeps run every `SweepIntervalHours` (default 12).
- Each sweep lists the cache prefix page by page (with `ListObjects`, or `ListObjectsV2` when `UseListObjectsV2` is enabled) and deletes expired objects in batches of up to 1,000 keys.
- If disabled, or if `SweepOnThisInstance` is `false`, the sweep does nothing.
- If test mode is enabled, it overrides `Enabled` and uses fast sweep/max-age values.
- A failed sweep is logged as a warning and retried with exponential backoff: after 1 minute, then 2, 4, 8 minutes and so on, never longer than the sweep interval. A successful sweep restores the normal interval.
- Every instance with `SweepOnThisInstance` enabled runs its own sweep. Deletes are idempotent, so concurrent sweeps are safe but repeat the listing. In load-balanced deployments keep it on one instance, or use an S3 lifecycle rule on the cache prefix.

## Localization strategy

Upload validation messages use RESX resources with culture fallback:

1. The request culture (`IRequestCultureFeature`, UI culture headers, user claims, then `Accept-Language`).
2. Neutral resource (`AWSS3FileSystem.resx`, English).

Supported resource cultures:

- `it-IT`
- `en-US`
- `fr-FR`
- `es-ES`
- `de-DE`
- `da-DK`

---
Current documentation: see also `docs/DEVELOPMENT.md` and `docs/PROJECT_STRUCTURE.md`.
