# Testing

## Goal

The testing strategy covers three levels:

- package unit tests;
- local Umbraco hosts for `15.x`, `16.x`, `17.x`, and `18.x` compatibility;
- optional smoke endpoints for startup, S3 configuration, and media upload validation.

## Unit Tests

The `src/AF.Umbraco.S3.Media.Storage.Tests` project contains focused xUnit tests for shared package rules.

Command:

```bash
dotnet test src/AF.Umbraco.S3.Media.Storage.Tests/AF.Umbraco.S3.Media.Storage.Tests.csproj
```

### Image Validation Regression

The `ImageSharpValidationFileTypesTests` class verifies that:

- a `.svg` file with `image/svg+xml` or `image/svg` content type is not passed to ImageSharp validation;
- a `.png` file still requires ImageSharp validation;
- invalid content declared as PNG is rejected by ImageSharp.

This coverage matters because the same rule is used in two paths:

- Management API upload validation middleware;
- internal filesystem validation before storage in S3.

### ImageSharp Delivery and Cache Regression

The middleware regression suite runs on .NET 9 and .NET 10. It verifies routing for recognized ImageSharp commands, including requests that also contain unrelated parameters, and direct S3 delivery when only parameters such as Umbraco's `v` value remain. Coverage includes dependency-injection activation, the legacy public and protected constructors, complete S3 responses, and commands declared by custom processors. The S3 middleware does not invoke `OnParseCommandsAsync` early; the callback remains exclusively managed by ImageSharp to avoid duplicate invocations. S3 cache registration must also replace Umbraco's default local cache so transformed images remain in S3.

### Direct Media Delivery Regression

The `AWSS3FileSystemMiddlewareDeliveryTests` class covers direct delivery of original media on .NET 9 and .NET 10. It verifies single-byte, open-ended, suffix, oversized, unsatisfiable, malformed, and multiple byte ranges, including the real content type and `Content-Length` on partial responses and CRLF delimiters in `multipart/byteranges` bodies. It also covers `If-None-Match`, `If-Modified-Since` (valid and malformed), `If-Unmodified-Since`, `If-Match`, and `If-Range` with entity tags and dates, `HEAD` and non-read methods, empty objects, disposal of the S3 object response after complete, partial, and aborted downloads, and the `Cache-Control` max-age from `BrowserCacheMaxAgeDays` (default 7 days).

### Media Path and Legacy Key Regression

The `AWSS3FileSystemBucketPathTests` class verifies that `+`, `%`, encoded sequences, spaces, and non-ASCII characters are kept literally in S3 keys and public URLs. It also verifies the legacy URL-decoded key fallback for existence checks, reads, size lookups, and deletes, that plain paths never trigger an extra request, and that a delete never removes a different object whose name differs only by a space. `AWSS3FileSystemImageProviderTests` covers the same fallback for ImageSharp source resolution.

### Image Cache Client Regression

The `AWSS3FileSystemImageCacheTests` class verifies that ImageSharp cache lookups go through the S3 client registered for the package.

### Cache Retention Regression

The `AWSS3CacheRetentionHostedServiceTests` class verifies that the background sweep deletes only expired objects under the configured cache prefix, follows `ListObjectsV2` continuation tokens and, by default, V1 markers (using the last key when S3 returns no `NextMarker`), deletes in batches of at most 1,000 keys, does not contact S3 when retention is disabled or `SweepOnThisInstance` is `false`, applies test-mode ages and intervals, uses `SweepIntervalHours` (default 12 hours) in normal mode, and doubles the retry delay after consecutive failures up to the sweep interval.

The `AWSS3ObjectListingTests` class verifies that the filesystem uses `ListObjects` (V1) by default and `ListObjectsV2` when `UseListObjectsV2` is enabled, that V1 listings without `NextMarker` continue after the last key instead of repeating the first page, and that V2 listings follow continuation tokens.

### Upload Validation Middleware Regression

The `AWSS3UploadValidationExceptionMiddlewareTests` class verifies that requests outside the Management API pass through untouched, that no request changes the culture seen by the downstream pipeline, that invalid image uploads are still rejected with problem details localized from the request culture, and that storage alerts raised outside the Management API propagate.

### Cache Deletion Regression

The `AWSS3FileSystemCacheDeletionTests` class verifies that media deletes clean the configured cache prefix and, by default, the legacy `cache/` and `cache/cache/` prefixes, and that `DeleteLegacyCachePrefixes = false` limits cleanup to the configured prefix. It also verifies that a cache cleanup failure after a successful delete is not reported as a failed delete, while a failure deleting the original object still is.

### Buffering Regression

The `AWSS3FileSystemBufferingTests` class verifies that content within `InMemoryBufferLimitMB` is buffered in memory and larger or unknown-length content in a temporary file deleted on close, that large objects open with their full content, that the asynchronous open used by ImageSharp returns content and maps missing objects to `FileNotFoundException`, and that uploads buffered through a temporary file send the complete content.

### Startup Check Regression

The `AWSS3StartupConnectivityHostedServiceTests` class verifies that the startup check calls `HeadBucket` on the configured bucket, blocks startup on failure by default, and lets startup continue when `FailOnStartupCheck` is `false`.

### S3 Failure and Missing Media Regression

The `AWSS3FileSystemS3OperationTests` class verifies that asynchronous AWS failures are observed inside the synchronous filesystem exception boundary. Coverage includes metadata, object reads, list operations, existence checks, awaited deletes, `FileNotFoundException` translation for HTTP 404, and propagation of HTTP 403 authorization failures.

The `AWSS3FileSystemImageProviderTests` class verifies that the package composer runs after Umbraco's ImageSharp composer, the S3 provider remains ahead of the catch-all web-root provider, and the S3 cache/hash replace ImageSharp defaults. It also verifies that the provider performs one metadata request for the resolved S3 key, reuses successful metadata in the image resolver, propagates request cancellation, and does not hide HTTP 401 or 403 responses. Its pipeline regression invokes the real ImageSharp middleware and confirms that a missing S3 source reaches the next middleware as HTTP 404 instead of throwing HTTP 500.

## Package Build

Command:

```bash
dotnet build src/AF.Umbraco.S3.Media.Storage/AF.Umbraco.S3.Media.Storage.csproj --no-restore
```

The package targets both `net9.0` and `net10.0`; the build must remain free of errors on both targets.

## Continuous integration

`.github/workflows/ci.yml` runs on every pull request, on pushes to `main`, and on demand:

- **Unit tests** install the .NET 9 and .NET 10 SDKs and run the test project on both `net9.0` and `net10.0`.
- **Host build** builds each compatibility host in Release: Umbraco 15 and 16 on `net9.0` and `net10.0`, Umbraco 17 and 18 on `net10.0`.
- **Smoke test** (optional) runs only from *Run workflow* with `run_smoke` checked. Each host job starts a MinIO container, creates `smoke-bucket`, and runs `scripts/run-host-smoke.sh` against it.

All workflow actions are pinned to a commit SHA, with the version in a comment. Dependabot (`.github/dependabot.yml`) proposes weekly updates for the actions and the NuGet packages. It does not propose Umbraco updates for the package, which keeps its `[15.0.0,19.0.0)` range, nor major updates of ImageSharp or the AWS SDK; each compatibility host only receives minor and patch updates within its Umbraco major.

## Smoke endpoint

For explicitly enabled local or CI checks:

```bash
AF_SMOKE_TESTS=1
```

Available endpoints:

- `GET /smoke/health`
- `POST /smoke/media-upload`

The endpoints are disabled by default and must not be exposed in production without an explicit operational decision.

## Compatibility Hosts

The solution includes these hosts:

- `src/Umbraco.Cms.15.x`
- `src/Umbraco.Cms.16.x`
- `src/Umbraco.Cms.17.x`
- `src/Umbraco.Cms.18.x`

Use these hosts to validate Umbraco startup, media upload, `/media` reads, ImageSharp resize requests, S3 cache behavior, and localized messages. For standard AWS S3, also verify startup with `AWS:ServiceURL` unset.

The workspace Run and Debug configuration includes Kestrel and IIS Express entries, with matching pre-launch build tasks, for every compatibility host from Umbraco 15.x through 18.x.

| Host | HTTP | HTTPS |
|---|---|---|
| Umbraco 15 | `http://localhost:5015` | `https://localhost:44375` |
| Umbraco 16 | `http://localhost:5016` | `https://localhost:44376` |
| Umbraco 17 | `http://localhost:5017` | `https://localhost:44377` |
| Umbraco 18 | `http://localhost:5018` | `https://localhost:44378` |

For Umbraco 18, set a local `Umbraco:CMS:Imaging:HMACSecretKey` in git-ignored `appsettings.Local.json` before exercising ImageSharp URLs. Release validation must cover an original URL with only `?v=...`, a transformed URL such as `?width=200&v=...`, a missing object, and confirmation that transformed output is written to the configured S3 cache.
