# AF.Umbraco.S3.Media.Storage

AWS S3 media storage provider for Umbraco 15/16/17/18 on .NET 9/10.

This package replaces the default media file system with an S3-backed implementation and includes:

- S3-backed implementation of Umbraco `IFileSystem` for Media.
- Middleware for direct media delivery from S3 under `/media`.
- ImageSharp integration for dynamic thumbnails.
- Mirrored S3 cache for supported image files plus ImageSharp transformed images.
- Localized server-side validation for malformed image uploads.
- HTTP range and conditional requests for direct media delivery, including video playback and seeking on Safari and iOS.
- Startup S3 connectivity check (`HeadBucket`) that blocks app boot on failure by default, plus startup validation of the package options.
- Optional package-hosted smoke endpoints for the Development environment (opt-in via `AF_SMOKE_TESTS=1`).
- Optional background cache-retention cleanup with normal and test modes.
- Cache folder structure that mirrors the media folder structure.

## Credits

This project is a porting of `Our.Umbraco.StorageProviders.AWSS3`  
([adam-werner/Our.Umbraco.StorageProviders.AWSS3](https://github.com/adam-werner/Our.Umbraco.StorageProviders.AWSS3)),
which is not compatible with recent Umbraco versions.

`AF.Umbraco.S3.Media.Storage` was fully refactored to be compatible with modern Umbraco versions and then further optimized and extended.

Thanks to community contributors:

- [koty10](https://github.com/koty10) for the SVG upload-validation fix in [PR #3](https://github.com/afabri73/AF.Umbraco.S3.Media.Storage/pull/3) and the ImageSharp query-routing fix in [PR #9](https://github.com/afabri73/AF.Umbraco.S3.Media.Storage/pull/9).
- [ElBart00](https://github.com/ElBart00) for reporting the asynchronous S3 exception-translation issue in [issue #10](https://github.com/afabri73/AF.Umbraco.S3.Media.Storage/issues/10).
- [proxicode](https://github.com/proxicode) for the configurable bucket-prefix contribution and related integration fixes in [PR #4](https://github.com/afabri73/AF.Umbraco.S3.Media.Storage/pull/4).
- [suedeapple](https://github.com/suedeapple) for Umbraco 18 compatibility and the ImageSharp request-handling and S3 cache integration fixes in [PR #7](https://github.com/afabri73/AF.Umbraco.S3.Media.Storage/pull/7).

## Compatibility

- Current package version: `1.5.0`
- Umbraco CMS: `15.x`, `16.x`, `17.x`, `18.x`
- .NET: `9.0`, `10.0` (Umbraco 17.x and 18.x require `10.0`)
- AWS SDK for .NET: `AWSSDK.S3` + `AWSSDK.Extensions.NETCore.Setup`

## Current Release

`1.5.0` fixes media delivery and storage behavior and hardens the package for production across Umbraco `15.x`-`18.x`:

- **Media delivery:** byte ranges and conditional requests follow RFC 9110. Partial responses carry the real content type and length, which restores video and audio playback on Safari and iOS. Failed preconditions return `412` instead of HTTP 500, `HEAD` no longer downloads the object, and S3 responses are disposed after streaming.
- **Object keys:** media paths are no longer URL-decoded, so `a+b.jpg` is stored as `a+b.jpg`. Objects stored by earlier versions under the decoded key are still found through a one-time read fallback for paths containing `+` or `%`.
- **Cache and memory:** image-cache retention runs in a background service instead of inside user requests (`CacheRetention:SweepOnThisInstance` selects the instances that sweep and `CacheRetention:SweepIntervalHours` sets how often), large media are buffered in temporary files (`InMemoryBufferLimitMB`), and the ImageSharp cache reuses the package S3 client and its credentials.
- **Deletes:** `DeleteLegacyCachePrefixes` can stop deletes from touching the fixed `cache/` prefixes in shared buckets, and a cache cleanup failure after a successful delete is logged as a warning.
- **Startup and validation:** the connectivity check uses `HeadBucket` (only `s3:ListBucket` is needed) and can be made non-blocking with `FailOnStartupCheck`; options are validated at startup; upload validation runs only for Management API requests and no longer changes the request culture; invalid images raise `AWSS3InvalidImageException`.
- **S3 listings:** `UseListObjectsV2` switches listings to the `ListObjectsV2` API (V1 stays the default, and existing media work in both modes); V1 listings of more than 1,000 objects no longer repeat the first page; failed retention sweeps are retried with exponential backoff.
- **Browser cache:** `BrowserCacheMaxAgeDays` sets the `Cache-Control` max-age of media served directly from S3 (default 7 days).
- **Security and packaging:** smoke endpoints require the Development environment; the minimal IAM policy is documented; the package ships Source Link and a symbol package; CI runs on every pull request; the package code has nullable reference types enabled and complete XML documentation.

`AWSS3ScopedCacheKey` is deprecated and will be removed in a future major version. See the [changelog](https://github.com/afabri73/AF.Umbraco.S3.Media.Storage/blob/main/docs/CHANGELOG.md) for the full list.

### Upgrading from 1.4.x

No code changes are required. Before upgrading, check these behavior changes:

- **Options are validated at startup:** a missing `BucketName` or an out-of-range value stops the site with an `OptionsValidationException` that names the setting.
- **Startup check:** it now uses `HeadBucket`, which needs `s3:ListBucket` on the bucket. Grant it, or set `FailOnStartupCheck` to `false`.
- **Smoke endpoints:** they respond only in the `Development` environment, even with `AF_SMOKE_TESTS=1`.
- **Request culture:** the upload validation middleware no longer sets the culture from `Accept-Language` or `X-UI-Culture` outside the Management API. Sites that relied on it must configure ASP.NET Core request localization.
- **Media named with `+` or `%`:** new uploads keep the name literally; objects stored by earlier versions are found through a read fallback that logs a warning. Re-upload them to remove the warning.
- **Custom `UmbracoMediaPath`:** transformed images are regenerated once under the new cache keys.

## Previous Releases

`1.4.2` improves S3 media delivery and ImageSharp integration across Umbraco `15.x`-`18.x`:

Missing S3 objects now follow the filesystem and HTTP not-found paths instead of surfacing asynchronous AWS failures as `AggregateException` and HTTP 500. Synchronous `IFileSystem` operations observe AWS task failures inside the existing exception-mapping boundary, including reads, metadata, listing, uploads, and deletes.

The ImageSharp source provider now checks the requested S3 object rather than the bucket. A missing key is passed to the remaining middleware pipeline for HTTP 404 handling, while authorization failures remain visible. Successful metadata is reused by the resolver, avoiding the previous bucket check and duplicate metadata requests.

The package composer now runs explicitly after Umbraco's ImageSharp composer and inserts the S3 provider ahead of the default web-root provider. This prevents transformed media requests such as `?width=200` from returning HTTP 404 after Umbraco resets its provider collection during startup.

Original media is now delivered from S3 when the URL contains only query parameters unrelated to ImageSharp, such as Umbraco's `v` parameter. Recognized commands, including commands supplied by custom processors, continue to be routed to ImageSharp when combined with unrelated parameters. The behavior remains consistent for dependency-injection activation and legacy constructors.

The `ImageSharpMiddlewareOptions.OnParseCommandsAsync` callback remains exclusively managed by the ImageSharp middleware, avoiding duplicate invocations and related side effects. URLs that rely on commands created only by this callback must include at least one registered command to be routed to ImageSharp.

Thanks to [koty10](https://github.com/koty10) for the query-routing contribution in [PR #9](https://github.com/afabri73/AF.Umbraco.S3.Media.Storage/pull/9), and to [ElBart00](https://github.com/ElBart00) for reporting the asynchronous S3 failure mode in [issue #10](https://github.com/afabri73/AF.Umbraco.S3.Media.Storage/issues/10).

`1.4.1` updates contributor credits in the README and Umbraco Marketplace metadata.

`1.4.0` adds Umbraco `18.x` compatibility and updates `AWSS3Composer` for Umbraco 18's changed `UmbracoPipelineFilter` constructor, continuing compatibility across Umbraco `15.x`-`18.x`. It also ensures ImageSharp resize requests are processed before S3 media delivery and stores transformed images in the configured S3 cache rather than the local default cache.

`1.3.0` adds configurable S3 `MediaBucketPrefix` and `CacheBucketPrefix` support, keeps local public media URLs on Umbraco's media path unless `BucketHostName` is configured, normalizes configured prefixes, and adds regression tests/documentation for the new behavior.

Thanks to [proxicode](https://github.com/proxicode) for the configurable bucket-prefix contribution and related integration fixes in [PR #4](https://github.com/afabri73/AF.Umbraco.S3.Media.Storage/pull/4), and to [koty10](https://github.com/koty10) for the SVG upload-validation fix in [PR #3](https://github.com/afabri73/AF.Umbraco.S3.Media.Storage/pull/3).

## Test hosts and smoke CI

- Local compatibility hosts are included under `src/Umbraco.Cms.15.x`, `src/Umbraco.Cms.16.x`, `src/Umbraco.Cms.17.x`, and `src/Umbraco.Cms.18.x`.
- Each host supports local overrides through `appsettings.Local.json`.
- `scripts/run-host-smoke.sh` temporarily replaces a host's `appsettings.Local.json` with MinIO smoke settings, keeps the original as `appsettings.Local.json.smoke-backup`, and restores it when the run ends. If a run is killed before restoring it, the script refuses to start until the backup is moved back.
- VS Code Run and Debug configurations and their build tasks are available for every compatibility host.
- The `CI` workflow runs the unit tests on .NET 9 and .NET 10 and builds every compatibility host on each pull request; the MinIO smoke test can be started manually. See `docs/TESTING.md`.

| Host | HTTP | HTTPS |
|---|---|---|
| Umbraco 15 | `http://localhost:5015` | `https://localhost:44375` |
| Umbraco 16 | `http://localhost:5016` | `https://localhost:44376` |
| Umbraco 17 | `http://localhost:5017` | `https://localhost:44377` |
| Umbraco 18 | `http://localhost:5018` | `https://localhost:44378` |

Umbraco 18 uses `Umbraco:CMS:Imaging:HMACSecretKey`. The tracked `appsettings.json` contains an empty placeholder; set the real value only in the git-ignored `appsettings.Local.json`.

## Build and test

Build the package:

```bash
dotnet build src/AF.Umbraco.S3.Media.Storage/AF.Umbraco.S3.Media.Storage.csproj --no-restore
```

Run unit tests:

```bash
dotnet test src/AF.Umbraco.S3.Media.Storage.Tests/AF.Umbraco.S3.Media.Storage.Tests.csproj
```

Create the NuGet package:

```bash
dotnet pack src/AF.Umbraco.S3.Media.Storage/AF.Umbraco.S3.Media.Storage.csproj -c Release
```

Building the project no longer creates a package; `dotnet pack` produces the `.nupkg` and a `.snupkg` symbol package with Source Link information.

The suite includes regression coverage for S3 exception translation, awaited deletes, ImageSharp composer/provider ordering, missing-object 404 handling, metadata reuse, authorization failures, query routing, legacy constructors, complete S3 delivery, custom processors, SVG uploads, and rejection of invalid PNG content.

## Installation

Install from NuGet:

```bash
dotnet add package AF.Umbraco.S3.Media.Storage
```

## Basic setup

### 1) No `Program.cs` changes required

The package wires services and middleware automatically via a composer.
You only need to configure `appsettings*.json`.

### 2) Configure `appsettings*.json`

Minimal setup:

```json
{
  "Umbraco": {
    "Storage": {
      "AWSS3": {
        "Media": {
          "BucketName": "your-media-bucket",
          "Region": "eu-west-1"
        }
      }
    }
  }
}
```

Optional S3 object prefixes:

```json
{
  "Umbraco": {
    "Storage": {
      "AWSS3": {
        "Media": {
          "BucketName": "your-media-bucket",
          "Region": "eu-west-1",
          "MediaBucketPrefix": "tenant-a/media",
          "CacheBucketPrefix": "tenant-a/cache"
        }
      }
    }
  }
}
```

`MediaBucketPrefix` controls the internal S3 object key prefix for original media files. `CacheBucketPrefix` controls mirrored media cache and ImageSharp transformed cache keys. Public media URLs still use Umbraco's configured media path, normally `/media`, unless `BucketHostName` is configured for CDN/S3 public URLs.

`DeleteLegacyCachePrefixes` (default `true`) makes media deletes also clean the fixed `cache/` and `cache/cache/` prefixes written by earlier versions, even when `CacheBucketPrefix` is customized. Set it to `false` when the bucket is shared with other content under `cache/`, or once no legacy cache entries remain: deletes then touch only the configured cache prefix and use one S3 list request instead of up to five. The default is planned to become `false` in a future major version.

Optional settings: every key below has a default, so add it to `appsettings*.json` only when you want a different value.

| Setting under `Umbraco:Storage:AWSS3:Media` | Default | Purpose |
|---|---|---|
| `UseListObjectsV2` | `false` | Use the S3 `ListObjectsV2` API, recommended by AWS, instead of `ListObjects` (V1) for directory listings, deletes, and cache cleanup. Both return the same keys, so media uploaded by earlier versions keep working without migration. Leave `false` for S3-compatible storage that does not support V2. |
| `BrowserCacheMaxAgeDays` | `7` | `Cache-Control` max-age, in days, of media served directly from S3 (`0`-`365`). |
| `InMemoryBufferLimitMB` | `16` | Largest object buffered in memory; larger media use a temporary file (`0`-`2048`). |
| `FailOnStartupCheck` | `true` | Block startup when the S3 connectivity check fails; `false` logs an error and starts the site. |
| `DeleteLegacyCachePrefixes` | `true` | Also clean the legacy `cache/` prefixes on delete (see above). |
| `CacheRetention:SweepIntervalHours` | `12` | Hours between cache retention sweeps (`1`-`720`); see [Cache retention](#cache-retention). |

Example that enables `ListObjectsV2` and a 30-day browser cache:

```json
{
  "Umbraco": {
    "Storage": {
      "AWSS3": {
        "Media": {
          "BucketName": "your-media-bucket",
          "Region": "eu-west-1",
          "UseListObjectsV2": true,
          "BrowserCacheMaxAgeDays": 30
        }
      }
    }
  }
}
```

See [docs/CONFIGURATION.md](https://github.com/afabri73/AF.Umbraco.S3.Media.Storage/blob/main/docs/CONFIGURATION.md) for the details of each setting.

For public/open-source repositories, keep placeholders in `appsettings.Development.json` and store real local values in `appsettings.Local.json` (git-ignored).

For standard AWS endpoints, configure only the region and credentials; do not set `ServiceURL`:

```json
{
  "AWS": {
    "Profile": "YOUR_AWS_PROFILE",
    "Region": "eu-west-1"
  }
}
```

Use `ServiceURL` only for a non-standard S3-compatible endpoint such as MinIO, and keep it in the git-ignored `appsettings.Local.json`:

```json
{
  "AWS": {
    "Profile": "YOUR_AWS_PROFILE",
    "Region": "eu-west-1",
    "ServiceURL": "http://localhost:9000",
    "ForcePathStyle": true
  }
}
```

Why two sections:

- `Umbraco:Storage:AWSS3:Media` is package/provider configuration (`BucketName`, retention, media behavior).
- `AWS` is AWS SDK client configuration (`Profile`, `ServiceURL`, `ForcePathStyle`, default `Region`).

In short: `Storage` defines what the provider does, `AWS` defines how the SDK connects. `ServiceURL` overrides the normal regional AWS endpoint resolution, so it must never contain a placeholder value in a configuration file that can be loaded at runtime.

### 3) AWS secrets for local development

Keep AWS secrets out of the repository.

Use local shared credentials on your machine (for example `~/.aws/credentials`):

```ini
[YOUR_AWS_PROFILE]
aws_access_key_id = YOUR_ACCESS_KEY_ID
aws_secret_access_key = YOUR_SECRET_ACCESS_KEY
```

Credential precedence used by this project:

1. `AWS_ACCESS_KEY_ID` / `AWS_SECRET_ACCESS_KEY` (for example set only in local `launchSettings.json`)
2. `~/.aws/credentials` using the profile configured in `AWS:Profile` (for example `YOUR_AWS_PROFILE`)
3. Other standard AWS SDK providers (for example IAM role on cloud hosts)

## Cache retention

Thumbnail cache retention is configurable via:

```json
{
  "Umbraco": {
    "Storage": {
      "AWSS3": {
        "Media": {
          "CacheRetention": {
            "Enabled": false,
            "NumberOfDays": 90,
            "SweepIntervalHours": 12,
            "TestModeEnable": false,
            "TestModeSweepSeconds": 30,
            "TestModeMaxAgeMinutes": 10,
            "SweepOnThisInstance": true
          }
        }
      }
    }
  }
}
```

Rules:

- `TestModeEnable = true` overrides `Enabled`.
- **Do not enable `TestModeEnable` in production.** It sweeps the cache prefix every few seconds and deletes everything older than a few minutes, which multiplies S3 requests and empties the image cache. See `docs/CONFIGURATION.md`.
- In normal mode, cleanup uses `NumberOfDays`.
- In test mode, cleanup sweep/max-age are controlled in seconds/minutes.
- Cleanup runs in a background service, outside user requests: the first sweep starts one minute after startup, then every `SweepIntervalHours` (default 12, range 1-720; test mode uses `TestModeSweepSeconds`).
- A failed sweep is retried after 1 minute, then 2, 4, 8 minutes and so on, never longer than `SweepIntervalHours`.
- `SweepOnThisInstance` (default `true`) decides whether this instance runs the sweep. In load-balanced deployments, keep it `true` on one instance only.
- For production, an S3 lifecycle rule that expires objects under the cache prefix is the recommended alternative. Set `Enabled` to `false` when you use one. Example rule for the default `cache/` prefix and 90 days:

```json
{
  "Rules": [
    {
      "ID": "expire-imagesharp-cache",
      "Filter": { "Prefix": "cache/" },
      "Status": "Enabled",
      "Expiration": { "Days": 90 }
    }
  ]
}
```

Apply it with `aws s3api put-bucket-lifecycle-configuration --bucket YOUR_BUCKET --lifecycle-configuration file://lifecycle.json`. If the bucket already has lifecycle rules, add this rule to the existing configuration instead of replacing it.

## Setup validation

- When Umbraco starts, the package checks the bucket with `HeadBucket` (requires `s3:ListBucket`).
- The minimal IAM policy for the bucket (`s3:ListBucket`, `s3:GetObject`, `s3:PutObject`, `s3:DeleteObject`) is documented in `docs/CONFIGURATION.md`.
- If the check fails, startup is blocked by default. Set `Umbraco:Storage:AWSS3:Media:FailOnStartupCheck` to `false` to log the failure as an error and let the site start anyway.

## Smoke endpoints (opt-in)

For local validation and CI checks you can enable built-in smoke endpoints by setting:

```bash
AF_SMOKE_TESTS=1
```

Endpoints:

- `GET /smoke/health`
- `POST /smoke/media-upload`

These endpoints are disabled by default. They are served only when `AF_SMOKE_TESTS=1` is set **and** the host runs in the `Development` environment; in any other environment the requests continue through the pipeline as if the endpoints did not exist. Never enable them on a public site.

## Logging and alerts

- Package logs are emitted in English and include the `[AFUS3MS]` prefix for easy filtering.
- Startup connectivity failures are logged as critical and block Umbraco startup.
- Upload/cache/delete storage failures are logged with the same prefix and returned to users with localized alert messages.

## S3 object layout

- Original media files: `media/...` by default, or `{MediaBucketPrefix}/...` when configured.
- Mirrored media cache (supported images only): `cache/...` by default, or `{CacheBucketPrefix}/...` when configured.
- ImageSharp transformed cache: `cache/...` by default, or `{CacheBucketPrefix}/...` when configured.
- For ease of management, cached images replicate the corresponding `media` folder hierarchy under the `cache` prefix.

## Localization for validation errors

The package includes localized messages for:

- `it-IT`
- `en-US` (default fallback)
- `fr-FR`
- `es-ES`
- `de-DE`
- `da-DK`

If a specific culture resource is missing, the package falls back to `en-US`.

## Project documentation

For full technical documentation:

- `docs/README.md`
- `docs/API_REFERENCE.md`
- `docs/ARCHITECTURE.md`
- `docs/CONFIGURATION.md`
- `docs/DEVELOPMENT.md`
- `docs/TESTING.md`
- `docs/MAINTENANCE.md`
- `docs/PROJECT_STRUCTURE.md`
- `docs/CHANGELOG.md`
- `docs/manuals/technical-manual.md`
- `docs/manuals/user-manual.md`

## Security checks

This repository runs automated secret scanning in GitHub Actions via Gitleaks (`.github/workflows/secret-scan.yml`).

## Supported Umbraco versions and security

The package supports Umbraco 15, 16, 17, and 18. Umbraco 15 and 16 have reached end of life under [Umbraco's support policy](https://umbraco.com/products/knowledge-center/long-term-support-and-end-of-life/) and no longer receive security fixes from Umbraco. Support for them is kept at the community's request and does not make those Umbraco versions safe to run.

- Install the latest patch of your Umbraco major: older releases, such as Umbraco 15.0.0, are affected by published advisories (for example `GHSA-69cg-w8vm-h229`).
- Plan an upgrade to a supported Umbraco version, such as Umbraco 17 LTS or later.
- The package itself declares the minimum compatible version (`15.0.0`); the Umbraco version installed on your site is the one your project references.

## Attribution request (non-binding)

If you fork or modify this project, please consider adding credits to:

- Project: `AF.Umbraco.S3.Media.Storage`
- Author: `Adriano Fabri`
- Url: `https://github.com/afabri73/AF.Umbraco.S3.Media.Storage`

## License

This project is licensed under MIT. See `LICENSE`.
