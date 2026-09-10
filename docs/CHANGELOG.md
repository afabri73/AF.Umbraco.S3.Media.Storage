# Changelog

## Unreleased

- Added a VS Code **All hosts** compound that debugs the four Kestrel hosts (15.x-18.x) together, backed by a single `build all hosts` task over the solution to avoid concurrent builds of the shared package project. The same task is now the default build task, replacing the previous per-host default.
- Reduced MSBuild file-log verbosity to `minimal` and moved build logs to the git-ignored `_artifacts/msbuild/` folder, with one log file per task instead of a shared 160 MB `msbuild.log` at the repository root.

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
