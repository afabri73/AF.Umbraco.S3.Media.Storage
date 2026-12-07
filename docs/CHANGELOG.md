# Changelog

## Unreleased

## 1.5.0 - 2026-12-07

Upgrading from 1.4.x: no code changes are required. Review the **BREAKING** entries below: options are now validated at startup, the startup check needs `s3:ListBucket`, smoke endpoints run only in the `Development` environment, and the upload validation middleware no longer sets the request culture outside the Management API. Media named with `+` or `%` stored by earlier versions are still found through a read fallback; sites with a custom `UmbracoMediaPath` regenerate transformed images once.

- **BREAKING** Changed file system options to be validated when the host starts (`ValidateOnStart`), so a missing `BucketName` or an out-of-range value such as `InMemoryBufferLimitMB` stops startup with a clear `OptionsValidationException` instead of failing on the first media request. Check the `Umbraco:Storage:AWSS3:Media` settings before upgrading.
- **BREAKING** Restricted the smoke endpoints (`/smoke/health`, `/smoke/media-upload`) to the `Development` environment. Setting `AF_SMOKE_TESTS=1` on a staging or production host no longer exposes an unauthenticated upload endpoint. Run smoke tests only with `ASPNETCORE_ENVIRONMENT=Development`.
- **BREAKING** Changed the startup S3 connectivity check from `GetBucketLocation` to `HeadBucket`, which needs only `s3:ListBucket` instead of `s3:GetBucketLocation`, often missing from minimal IAM policies. Make sure the IAM policy grants `s3:ListBucket` on the bucket, or set `FailOnStartupCheck` to `false`.
- **BREAKING** Limited the upload validation middleware to Umbraco Management API requests (`/umbraco/management/api`). It no longer assigns `CurrentCulture` and `CurrentUICulture` from request headers such as `Accept-Language` or `X-UI-Culture` for the rest of the pipeline, including the website; the request culture now only localizes the problem details the middleware writes. Storage alerts raised outside the Management API are no longer turned into `503` problem details. Sites that relied on these headers to set the website culture must configure ASP.NET Core request localization themselves.
- Added `UseListObjectsV2` (default `false`) to list S3 objects with the `ListObjectsV2` API instead of `ListObjects` (V1). Both APIs return the same keys, so media uploaded by earlier versions are found in either mode. The setting also applies to the background retention sweep.
- Added `BrowserCacheMaxAgeDays` (default `7`, range `0`-`365`) to set the `Cache-Control` max-age of media served directly from S3, previously fixed at seven days.
- Added `CacheRetention:SweepIntervalHours` (default `12`, range `1`-`720`) to set the interval between retention sweeps, previously fixed at 12 hours.
- Added `CacheRetention:SweepOnThisInstance` (default `true`) to choose which instances run the retention sweep, and documented an S3 lifecycle rule as the recommended production alternative.
- Added `DeleteLegacyCachePrefixes` (default `true`, unchanged behavior). When set to `false`, media deletes clean only the configured `CacheBucketPrefix` instead of also listing and deleting under the fixed `cache/` and `cache/cache/` prefixes, which could remove unrelated objects in a shared bucket. The default is planned to become `false` in a future major version.
- Added `FailOnStartupCheck` (default `true`, unchanged behavior). When set to `false`, a failed startup connectivity check is logged as an error and the site starts anyway.
- Added `AWSS3InvalidImageException`, thrown when an upload is rejected as an invalid image. It derives from `InvalidOperationException`, so existing handlers keep working, and the upload validation middleware now recognizes it by type instead of inspecting the exception stack trace, which could miss the error in optimized or trimmed builds.
- Added a read fallback for objects stored by earlier versions under the URL-decoded key: when the literal key is missing and the path contains `+` or `%`, existence checks, reads, size and date lookups, deletes, and ImageSharp source resolution retry the legacy key once and log a warning.
- Fixed media paths being URL-decoded when resolving S3 keys, which stored `a+b.jpg` as `a b.jpg` and decoded literal `%xx` sequences. Keys now keep the path exactly as Umbraco provides it.
- Failed retention sweeps are retried with exponential backoff (1, 2, 4, 8 minutes and so on, capped at the sweep interval), so a persistent error such as a missing permission does not produce a warning and an S3 listing every minute. The warning reports the attempt number and the next delay.
- Moved S3 image-cache retention out of user requests: cleanup no longer runs inside ImageSharp cache writes but in a background service that lists the cache prefix, deletes expired objects in batches, and lists the prefix once instead of twice.
- Changed media deletes so that a cache cleanup failure after the original object was deleted is logged as a warning instead of reporting the whole delete as failed to the backoffice user.
- Reduced memory use with large media: `OpenFile` and uploads buffer objects up to `InMemoryBufferLimitMB` (default 16 MB) in memory and larger or unknown-length content in a temporary file deleted on close, instead of always copying the whole object into a `MemoryStream`.
- Changed the ImageSharp source resolver to download originals asynchronously instead of blocking a thread-pool thread on the synchronous filesystem call.
- Changed the S3 image cache to reuse the S3 client registered for the package instead of building its own client from a one-time copy of the access key and secret. The cache now follows the same endpoint, path-style, and credential settings as media delivery, including credentials that refresh (SSO, assume-role, session tokens).
- Changed direct media delivery to serve only `GET` and `HEAD`: `HEAD` returns headers without downloading the object, other methods continue through the pipeline, and empty objects no longer request an impossible byte range from S3.
- Moved the log prefix, the localized resource lookup, and the request culture helpers into one internal `AWSS3Localization` class instead of copies in the filesystem, image cache, upload middleware, and hosted services. Localized messages now never throw on a template that does not match its arguments.
- Enabled nullable reference types for the whole package project (`<Nullable>enable</Nullable>`), replacing the per-file `#nullable` directives. `CannedACL` and `ServerSideEncryptionMethod` are now annotated as nullable, matching their unset default, and `IFileSystem.GetUrl` accepts a `null` path, which resolves to the media root.
- Enabled the string-comparison (`CA1309`, `CA1310`, `CA1847`, `CA1866`, `CA2249`) and constant logging template (`CA2254`) analyzers as warnings and fixed their findings. Media root and bucket prefix matching now use ordinal, case-insensitive comparison instead of the invariant culture.
- Deprecated `AWSS3ScopedCacheKey` with `[Obsolete]`. The package never registered it (the S3 image cache uses `AWSS3ScopedCacheHash`); it stays available for sites that register it themselves and will be removed in a future major version.
- Fixed V1 listings of more than 1,000 objects without a delimiter (directory deletes and cache cleanup): S3 returns no `NextMarker` in that case, so the listing requested the first page again; it now continues after the last key.
- Fixed direct media delivery returning the whole object for `Range: bytes=0-0` while declaring a one-byte `Content-Range`.
- Fixed partial (`206`) media responses using `application/octet-stream`; they now carry the object's real content type and `Content-Length`, restoring video and audio playback on Safari and iOS.
- Fixed S3 object responses never being disposed after streaming, which could exhaust the pooled HTTP connections to S3 under load.
- Fixed conditional media requests: preconditions are now evaluated locally against a single S3 metadata read, a failed `If-Unmodified-Since` or `If-Match` returns `412` instead of HTTP 500, `If-Range` is honored, and malformed date headers are ignored instead of failing the request.
- Fixed byte ranges that end beyond the object or use a suffix longer than the object returning `416`; they are now truncated as RFC 9110 requires, while ranges starting beyond the object return `416` instead of an empty partial response. Multipart range bodies now use CRLF delimiters.
- Fixed the filesystem constructor reporting a missing `BucketName` as a null `contentTypeProvider`; the exception now names `options` and `BucketName`.
- Fixed `GetRelativePath` for absolute URLs: the scheme and host are now removed before the media root and bucket prefix, so `BucketHostName` URLs resolve to the media-relative path. Protocol stripping no longer depends on whether the bucket name starts with `http`.
- Fixed the `GetFiles` extension filter being case-sensitive, which skipped files such as `photo.JPG` for `*.jpg`.
- Fixed `AWSS3ScopedCacheHash` always removing a fixed `media/` segment: it now removes the configured `Umbraco:CMS:Global:UmbracoMediaPath`, so media deletes also clean the ImageSharp cache on sites with a custom media path. On those sites existing transformed images are regenerated once under the new keys; the default `~/media` layout is unchanged.
- Updated `AWSSDK.S3` to `4.0.104.12` and `AWSSDK.Extensions.NETCore.Setup` to `4.0.102.11`, keeping both on the same `AWSSDK.Core` 4.0 line, and kept `SixLabors.ImageSharp.Web.Providers.AWS` on `3.2.0` so the package stays on the ImageSharp 3.x line used by Umbraco 15-18.
- Updated the test project dependencies (`Microsoft.NET.Test.Sdk` 17.14.2, `xunit` 2.9.3, `xunit.runner.visualstudio` 4.0.2, `coverlet.collector` 8.0.1) and the Umbraco 17 and 18 compatibility hosts to 17.8.2 and 18.3.2.
- Added a VS Code **All hosts** compound that debugs the four Kestrel hosts (15.x-18.x) together, backed by a single `build all hosts` task over the solution to avoid concurrent builds of the shared package project. The same task is now the default build task, replacing the previous per-host default.
- Reduced MSBuild file-log verbosity to `minimal` and moved build logs to the git-ignored `_artifacts/msbuild/` folder, with one log file per task instead of a shared 160 MB `msbuild.log` at the repository root.
- Removed `UpgradeUnattended` from the configuration generated by `scripts/run-host-smoke.sh`, so the smoke run can no longer trigger an unattended schema upgrade on an existing database.
- Removed `UpgradeUnattended` from the tracked configuration of the four compatibility hosts, so running them in debug can no longer upgrade an existing database schema unattended.
- Fixed `scripts/run-host-smoke.sh` overwriting the host's `appsettings.Local.json`: the script now backs it up, restores it on exit, failure, or interruption, and refuses to start while a backup from an interrupted run is still present.
- Added a `CI` workflow that runs on pull requests and pushes to `main`: unit tests on .NET 9 and .NET 10, a Release build of the Umbraco 15, 16, 17, and 18 compatibility hosts, and an optional, manually started MinIO smoke test for each host.
- Changed the release workflow to install the .NET 9 SDK alongside .NET 10, so the `net9.0` tests run on the .NET 9 runtime.
- Added Source Link repository information, embedded untracked sources, and a `.snupkg` symbol package, with deterministic `ContinuousIntegrationBuild` on GitHub Actions. The release workflow uploads the symbol package with the `.nupkg`.
- Made `<Version>` the single source of the package version (removed the duplicate `PackageVersion`) and stopped creating a package on every local build (`GeneratePackageOnBuild`); use `dotnet pack` instead.
- Pinned every GitHub Action to a commit SHA and added Dependabot for GitHub Actions and NuGet, configured to keep the package's Umbraco range, the ImageSharp 3.x line, and each compatibility host's Umbraco major.
- Documented every public and protected member with XML comments and removed the `CS1591`, `CS1573`, and `CS1574` suppressions, so missing or invalid documentation now fails the warning-free build. Generic summaries that only repeated member names were rewritten.
- Rewrote the NuGet description and the README security section: instead of stating that the package introduces no Umbraco advisories, they now say that Umbraco 15 and 16 have reached end of life, remain supported at the community's request, and that sites should run the latest Umbraco patch and plan an upgrade. The description also notes that smoke endpoints need the Development environment.
- Documented the minimal IAM policy for the media bucket and added a warning against enabling `CacheRetention:TestModeEnable` in production.
- Added the 1.5.0 release notes and upgrade notes to the Umbraco Marketplace description.
- Added an optional settings table to the README, with defaults and an example that enables `UseListObjectsV2` and a custom browser cache lifetime.

## 1.4.2 - 2026-09-08

- Added VS Code Run and Debug configurations and matching build tasks for the Umbraco 15.x and 16.x compatibility hosts.
- Fixed transformed ImageSharp requests returning HTTP 404 by composing the S3 integration after Umbraco's ImageSharp setup and keeping the S3 provider ahead of the default web-root provider.
- Added a direct compatible-range dependency on `Umbraco.Cms.Imaging.ImageSharp` and regression coverage for composer and provider ordering across the supported target frameworks.
- Fixed asynchronous AWS SDK failures bypassing the filesystem exception mapping, which caused missing S3 media to surface as `AggregateException` instead of `FileNotFoundException`.
- Fixed missing ImageSharp source objects returning HTTP 500 by checking the requested S3 key and passing unresolved requests to the remaining middleware pipeline for HTTP 404 handling.
- Reused the ImageSharp provider's S3 metadata response in the resolver, removing the per-request bucket check and two duplicate metadata reads.
- Added .NET 9 and .NET 10 regression coverage for filesystem exception translation, awaited deletes, authorization failures, metadata reuse, and missing-image pipeline behavior.
- Fixed direct delivery of original media from S3 when URLs contain query parameters unrelated to ImageSharp, including Umbraco's cache-busting `v` parameter.
- Preserved ImageSharp command filtering for the legacy public and protected constructors without breaking compatibility with their existing signatures.
- Added regression coverage on .NET 9 and .NET 10 for dependency-injection activation, legacy constructors, complete S3 responses, and custom ImageSharp processors.
- Added an empty, version-safe `Umbraco:CMS:Imaging:HMACSecretKey` placeholder to the Umbraco 18 compatibility host while keeping the real local secret in git-ignored configuration.
- Added package build and test validation to the release workflow before manual NuGet artifact generation.
- Validated media delivery and ImageSharp transformations with the Umbraco 18 compatibility host and confirmed S3-backed transformed-image caching without package-level S3 or ImageSharp errors.
- Thanks to [koty10](https://github.com/koty10) for the ImageSharp query-routing contribution in [PR #9](https://github.com/afabri73/AF.Umbraco.S3.Media.Storage/pull/9).
- Thanks to [ElBart00](https://github.com/ElBart00) for reporting the asynchronous S3 exception-translation issue in [issue #10](https://github.com/afabri73/AF.Umbraco.S3.Media.Storage/issues/10).

## 1.4.1 - 2026-08-23
- Updated README and Umbraco Marketplace contributor credits to acknowledge [suedeapple](https://github.com/suedeapple) for the Umbraco 18 compatibility, ImageSharp request-handling, and S3 cache integration fixes contributed in [PR #7](https://github.com/afabri73/AF.Umbraco.S3.Media.Storage/pull/7).

## 1.4.0 - 2026-08-23
- Added Umbraco 18.x compatibility by widening the `Umbraco.Cms.Web.Common` package reference range to `[15.0.0,19.0.0)`.
- Fixed a runtime `MissingMethodException` on `UmbracoPipelineFilter..ctor` under Umbraco 18: the composer previously called the 6-parameter constructor (`name` + 5 `Action<IApplicationBuilder>`), which Umbraco 18 replaced with an 8-parameter constructor that also adds `Action<IEndpointRouteBuilder>` stages. `AWSS3Composer` now uses the single-argument constructor plus object-initializer property assignment (`PrePipeline = ...`), which is stable across Umbraco 15-18.
- Added a dedicated `Umbraco.Cms.18.x` local test host (targets `net10.0` only, matching Umbraco 18's own framework support).
- Verified via `dotnet run` against all four hosts (15.x-18.x): each now boots through hosted-service startup and only fails at the (expected) placeholder S3 connectivity check, with no constructor-binding errors.
- Updated README, package metadata, and Marketplace description/tags to include Umbraco 18.
- Fixed `AWSS3FileSystemMiddleware` ignoring ImageSharp resize commands (`?width=`/`?height=`/crop): requests with processing commands now continue to ImageSharp instead of always returning the original S3 object.
- Fixed `IImageCache` registration so `AWSS3FileSystemImageCache` replaces Umbraco's local default cache and transformed images are stored in S3.
- Removed the placeholder `AWS:ServiceURL` override from development sample configurations. Standard AWS S3 now relies on the configured region; custom endpoint configuration remains documented for MinIO and other S3-compatible services.
- Updated `AWSSDK.S3` to `4.0.101.4`; `AWSSDK.Extensions.NETCore.Setup` remains at `4.0.3.22`.

## 1.3.0 - 2026-04-28
- Added configurable S3 `MediaBucketPrefix` and `CacheBucketPrefix` support while keeping public media URLs based on Umbraco's media path unless `BucketHostName` is configured.
- Normalized configured media/cache bucket prefixes to avoid malformed keys and cross-prefix collisions.
- Fixed public URL generation so custom media bucket prefixes do not leak into local Umbraco media URLs unless `BucketHostName` is configured.
- Added configurable cache-prefix handling for mirrored media cache and ImageSharp transformed cache files.
- Updated package metadata, README, Marketplace description, and release notes for the new prefix support.
- Thanks to [proxicode](https://github.com/proxicode) for the configurable bucket-prefix contribution and related integration fixes in [PR #4](https://github.com/afabri73/AF.Umbraco.S3.Media.Storage/pull/4).
- Thanks to [koty10](https://github.com/koty10) for the SVG upload-validation fix in [PR #3](https://github.com/afabri73/AF.Umbraco.S3.Media.Storage/pull/3).
- Added xUnit regression tests for ImageSharp upload validation rules:
  - SVG files are not passed to ImageSharp validation;
  - invalid PNG content still requires ImageSharp validation and is rejected.
- Added testing documentation and manuals for SVG/raster upload validation.

## 1.2.1 - 2026-02-10
- Rebuilt package to include composer auto-registration and smoke endpoints in the shipped DLLs.
- Documentation and marketplace metadata updated to reflect the changes.

## 1.2.0 - 2026-02-08
- Removed Program.cs requirements by moving registration to the package composer.
- Added package-hosted smoke endpoints (opt-in via AF_SMOKE_TESTS=1).
- Updated docs/metadata to reflect automatic composition.

## 1.1.0 - 2026-02-05

- Added multi-target support: `net9.0` and `net10.0`.
- Updated package version to align with cross-version Umbraco support (15/16/17).
- Added security advisory note in docs: users should run patched Umbraco versions for known platform advisories.
- Added dedicated Umbraco test hosts: `Umbraco.Cms.15.x` and `Umbraco.Cms.16.x`, aligned with local config overrides (`appsettings.Local.json`).
- Updated host package references to latest validated patch lines:
  - Umbraco 15 host: `Umbraco.Cms` `15.4.4`
  - Umbraco 16 host: `Umbraco.Cms` `16.4.1`
- Fixed smoke endpoint service resolution and validated smoke endpoints on `.NET 9` for Umbraco 15 and 16 (`/smoke/health`, `/smoke/media-upload` => `exists:true`).
- Completed log validation with `[AFUS3MS]` filter on test hosts without package-level `Error/Fatal` events during startup/upload/cache/delete checks.

## [1.0.0] - 2026-02-05
- Aligned release metadata and documentation with the current package naming.
- Added startup S3 connectivity validation that blocks Umbraco boot on AWS connection failures.
- Added standardized package logging prefix `[AFUS3MS]` with English messages for filtering.
- Added localized user alerts for S3 upload, cache and delete failures.
- Added local configuration override support via optional `appsettings.Local.json` loading in `Program.cs`.
- Sanitized development configuration approach for public repositories (placeholders in `appsettings.Development.json`, real secrets locally only).
- Added AWS credentials precedence behavior:
  - environment variables (`AWS_ACCESS_KEY_ID` / `AWS_SECRET_ACCESS_KEY`) override
  - fallback to local shared credentials (`~/.aws/credentials`) and standard SDK chain.
- Kept documentation profile-agnostic using placeholders (for example `YOUR_AWS_PROFILE`).
- Updated release documentation to match manual package flow:
  - build on push
  - manual workflow run to generate `.nupkg`
  - manual upload to NuGet.
- Moved all `AWSS3FileSystem*.resx` localization resources to `Resources/`.
- Added explicit `.csproj` resource mappings to preserve manifest names used by runtime localization lookup.
- Added comprehensive project documentation:
  - `README.md` (expanded usage and configuration guide)
  - `docs/API_REFERENCE.md` (JSDoc-style API reference)
  - `docs/ARCHITECTURE.md`
  - `docs/CONFIGURATION.md`
  - `docs/MAINTENANCE.md`
- Updated NuGet package metadata:
  - improved package title and description
  - added package README embedding
  - added package release notes
  - enabled XML documentation file generation
- Updated Umbraco Marketplace description and title to reflect current capabilities.
- Clarified in technical/project documentation that for ease of management, the S3 `cache` folder replicates the `media` folder hierarchy, ensuring a one-to-one correspondence between each media folder and its cache folder.
- Project migration to Umbraco 17 / .NET 10.
- S3 media provider integration and middleware alignment.
- ImageSharp provider/cache integration updates.
- Legacy implementation lineage and earlier package versions.
- This package is a full porting and refactor of `Our.Umbraco.StorageProviders.AWSS3`.

---
Current documentation: see also `docs/DEVELOPMENT.md` and `docs/PROJECT_STRUCTURE.md`.
