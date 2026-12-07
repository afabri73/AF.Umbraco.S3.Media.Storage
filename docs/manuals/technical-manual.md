# Technical Manual

## Purpose

This manual describes the operational activities required to configure, test, release, and maintain `AF.Umbraco.S3.Media.Storage`.

## Requirements

- .NET SDK compatible with the package targets: `net9.0` and `net10.0`. Umbraco 17.x and 18.x require .NET 10; Umbraco 15.x and 16.x run on .NET 9 or .NET 10.
- Umbraco CMS `15.x`, `16.x`, `17.x`, or `18.x` (`18.x` requires `net10.0`).
- An AWS S3 bucket or a compatible local service, for example MinIO.
- AWS credentials configured through environment variables, a local profile, or the standard AWS SDK provider chain.
- The S3 permissions of the [minimal IAM policy](../CONFIGURATION.md#minimal-iam-policy).

## Local Setup

1. Clone the repository.
2. Configure one host under `src/Umbraco.Cms.*.x`.
3. Store real local values only in `appsettings.Local.json`, which must stay out of version control.
4. Verify `BucketName` and `Region`. Configure `ServiceURL` and `ForcePathStyle` only when using MinIO or another S3-compatible endpoint; standard AWS S3 must use regional endpoint resolution without a `ServiceURL` placeholder.
5. Select the matching workspace Run and Debug entry; pre-launch build tasks are available for every compatibility host from Umbraco 15.x through 18.x.
6. For the Umbraco 18 host, set `Umbraco:CMS:Imaging:HMACSecretKey` only in git-ignored `appsettings.Local.json`; leave the tracked placeholder empty.

| Host | HTTP | HTTPS |
|---|---|---|
| Umbraco 15 | `http://localhost:5015` | `https://localhost:44375` |
| Umbraco 16 | `http://localhost:5016` | `https://localhost:44376` |
| Umbraco 17 | `http://localhost:5017` | `https://localhost:44377` |
| Umbraco 18 | `http://localhost:5018` | `https://localhost:44378` |

## Build

```bash
dotnet build src/AF.Umbraco.S3.Media.Storage/AF.Umbraco.S3.Media.Storage.csproj --no-restore
```

## Test

```bash
dotnet test src/AF.Umbraco.S3.Media.Storage.Tests/AF.Umbraco.S3.Media.Storage.Tests.csproj
```

The unit tests run on .NET 9 and .NET 10. They include regressions for accepted SVG uploads, rejected invalid PNG content, S3 exception translation, awaited deletes, ImageSharp provider ordering, missing-media handling, metadata reuse, query routing, dependency-injection activation, legacy constructors, complete S3 responses, and custom processors.

## Smoke Test

Enable smoke endpoints only for development or CI. They respond only when the host runs in the `Development` environment:

```bash
AF_SMOKE_TESTS=1
```

Verify:

- `GET /smoke/health`;
- `POST /smoke/media-upload`;
- no package-level errors in logs filtered by the `[AFUS3MS]` prefix.

## Release

1. Run build and tests.
2. Validate the affected Umbraco hosts with a real media upload, direct media delivery, an ImageSharp transformation, and S3 cache inspection.
3. Update the single `<Version>` property, release notes, changelog, README, and `umbraco-marketplace.json`.
4. Generate the NuGet package with `dotnet pack` (builds no longer create packages).
5. Inspect the package metadata, dependency ranges, README, assemblies, XML documentation, release notes, repository commit, and the `.snupkg` symbol package.
6. Publish and tag only after the generated package has passed validation.

## Troubleshooting

- SVG upload rejected: verify the installed version includes the `ImageSharpValidationFileTypes` rule.
- Corrupted PNG/JPG files accepted: verify the write path goes through ImageSharp validation and unit tests are executed.
- S3 errors during startup: check credentials, bucket, region, and the `s3:ListBucket` permission used by the `HeadBucket` check. Set `FailOnStartupCheck` to `false` to let the site start while the problem is investigated.
- `OptionsValidationException` at startup: a required setting such as `BucketName` is missing or a value such as `InMemoryBufferLimitMB` is out of range; the exception names the setting.
- Video does not play or seek on Safari or iOS: verify the installed version is 1.5.0 or later, which returns partial responses with the real content type.
- Media named with `+` or `%` stored before 1.5.0: these objects are found through a read fallback that logs a warning; re-upload them to remove the warning.
- Media uploaded but cache missing: verify image format, MIME detection, ImageSharp request commands, and write permissions on the `cache/` prefix.
- Existing media loads but a transformed URL such as `?width=200` returns HTTP 404: verify that the installed package composes after Umbraco's ImageSharp setup and that `AWSS3FileSystemImageProvider` is the first registered `IImageProvider`.
- Existing media with `?v=...` is not delivered: verify that the installed package strips unregistered ImageSharp commands before deciding whether the S3 middleware should serve the original object.
- Missing media returns HTTP 500: verify that the installed package includes per-object ImageSharp source checks and synchronous S3 exception translation; the regression suite must pass `ImageSharpPipeline_MissingObject_InvokesNextMiddlewareWith404`.
- Startup waits before failing: remove any placeholder `AWS:ServiceURL`; the setting overrides the regional AWS endpoint and is intended only for explicit S3-compatible endpoints.
