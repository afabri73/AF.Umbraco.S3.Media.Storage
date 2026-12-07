# Project Structure
_Last updated: 2026-12-07_

This document describes the package structure for `AF.Umbraco.S3.Media.Storage`.

## Rules

- Package source code lives under `src/AF.Umbraco.S3.Media.Storage`.
- Unit tests live under `src/AF.Umbraco.S3.Media.Storage.Tests`.
- `src/Umbraco.Cms.15.x`, `src/Umbraco.Cms.16.x`, `src/Umbraco.Cms.17.x`, and `src/Umbraco.Cms.18.x` are test hosts used for compatibility validation.
- Folders are organized by technical responsibility.
- XML documentation is expected across the package codebase (classes, methods, and properties).

## Main folders

- `Composers/`: Umbraco composition and dependency registration.
- `Core/`: Core S3 filesystem and stream handling logic.
- `Exceptions/`: Custom package exceptions.
- `Extensions/`: Extension methods and glue code.
- `Interfaces/`: Interfaces for abstractions and testing.
- `Middlewares/`: HTTP middleware integration points.
- `Options/`: Configuration option models.
- `Providers/`: External provider integrations.
- `Resources/`: Localized `.resx` resources for user-facing alert messages.
- `Resolvers/`: Runtime resolution and strategy helpers.
- `Services/`: Application services and orchestration logic.

## Key files

- `src/AF.Umbraco.S3.Media.Storage/Core/AWSS3FileSystem.cs`: main S3 filesystem implementation and cache flow.
- `src/AF.Umbraco.S3.Media.Storage/Core/ImageSharpValidationFileTypes.cs`: shared allow-list for formats that can be safely validated by ImageSharp.
- `src/AF.Umbraco.S3.Media.Storage/Core/AWSS3Localization.cs`: shared log prefix, localized resource lookup, and request culture helpers.
- `src/AF.Umbraco.S3.Media.Storage/Core/AWSS3ObjectListing.cs`: conversions between the S3 `ListObjects` (V1) and `ListObjectsV2` APIs and V1 pagination markers.
- `src/AF.Umbraco.S3.Media.Storage/Services/AWSS3CacheRetentionHostedService.cs`: background sweep of expired image-cache objects.
- `src/AF.Umbraco.S3.Media.Storage/Services/AWSS3StartupConnectivityHostedService.cs`: `HeadBucket` connectivity check at startup.
- `src/AF.Umbraco.S3.Media.Storage/.editorconfig`: code analysis rules enabled as warnings for the package.
- `src/AF.Umbraco.S3.Media.Storage/Middlewares/AWSS3FileSystemMiddleware.cs`: direct S3 media delivery and ImageSharp command routing.
- `src/AF.Umbraco.S3.Media.Storage/Providers/AWSS3FileSystemImageProvider.cs`: per-object ImageSharp source resolution and missing-object handling.
- `src/AF.Umbraco.S3.Media.Storage/Resolvers/AWSS3MediaImageResolver.cs`: source stream resolution with provider-supplied metadata.
- `src/AF.Umbraco.S3.Media.Storage.Tests/ImageSharpValidationFileTypesTests.cs`: regression tests for SVG bypass and invalid PNG rejection.
- `src/AF.Umbraco.S3.Media.Storage.Tests/AWSS3FileSystemS3OperationTests.cs`: regression tests for AWS exception translation and awaited operations.
- `src/AF.Umbraco.S3.Media.Storage.Tests/AWSS3FileSystemImageProviderTests.cs`: regression tests for provider ordering, metadata reuse, and missing-media pipeline behavior.
- `src/AF.Umbraco.S3.Media.Storage.Tests/AWSS3FileSystemMiddlewareImageSharpTests.cs`: regression tests for original/transformed media query routing and constructor compatibility.
- `src/AF.Umbraco.S3.Media.Storage.Tests/AWSS3FileSystemMiddlewareDeliveryTests.cs`: regression tests for range, conditional, and `HEAD` media delivery.
- `.github/workflows/build-release-to-nuget.yaml`: package build, test, and manual NuGet and symbol package generation.
- `.github/workflows/ci.yml`: unit tests and host builds on pull requests and pushes to `main`, with an optional MinIO smoke test.
- `.github/dependabot.yml`: weekly updates for GitHub Actions and NuGet packages.

## Localization resources

- Localized resource files for `AWSS3FileSystem` are centralized in `src/AF.Umbraco.S3.Media.Storage/Resources`.
- Resource embedding is configured in `src/AF.Umbraco.S3.Media.Storage/AF.Umbraco.S3.Media.Storage.csproj` with explicit `EmbeddedResource` mappings to preserve runtime manifest names.

<!-- DOCSYNC:START -->
## Implementation Notes (Code-Aligned)

- User-facing alert messages are localized through `.resx` resources and must remain concise and non-technical.
- Technical logs remain in English and include diagnostic context for troubleshooting (while avoiding noisy temporary culture probes).
- Package logs use the `[AFUS3MS]` prefix for quick filtering in Umbraco logs.
- XML documentation is expected on classes, interfaces, methods, properties, and relevant fields to support long-term maintainability.
- `/// <inheritdoc />` placeholders should be replaced with explicit summaries when maintainability documentation is required.
- Shared validation rules must remain covered by unit tests when they affect both middleware and filesystem paths.
<!-- DOCSYNC:END -->
