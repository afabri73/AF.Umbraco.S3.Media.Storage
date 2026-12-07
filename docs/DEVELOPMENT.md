# Development Guide

## Scope

This guide documents the package project `src/AF.Umbraco.S3.Media.Storage`.
Test hosts are available under:

- `src/Umbraco.Cms.15.x`
- `src/Umbraco.Cms.16.x`
- `src/Umbraco.Cms.17.x`
- `src/Umbraco.Cms.18.x`

## Local build

```bash
dotnet build src/AF.Umbraco.S3.Media.Storage/AF.Umbraco.S3.Media.Storage.csproj
```

## Unit tests

```bash
dotnet test src/AF.Umbraco.S3.Media.Storage.Tests/AF.Umbraco.S3.Media.Storage.Tests.csproj
```

The unit test project targets .NET 9 and .NET 10. It covers shared package rules that do not require a full Umbraco host, including upload validation, S3 exception translation, awaited deletes, ImageSharp provider ordering, missing-media behavior, metadata reuse, query routing, dependency-injection activation, legacy constructors, complete S3 responses, and custom processors.

## Host validation quick checks

- Hosts do not require `Program.cs` changes; the package composer wires everything automatically.
- Run host smoke endpoints with `AF_SMOKE_TESTS=1` and `ASPNETCORE_ENVIRONMENT=Development` to validate boot and media upload path; outside Development the endpoints are not served.
- Smoke endpoints:
  - `GET /smoke/health`
  - `POST /smoke/media-upload`

| Host | Framework | HTTP | HTTPS |
|---|---|---|---|
| Umbraco 15 | .NET 9 / .NET 10 | `http://localhost:5015` | `https://localhost:44375` |
| Umbraco 16 | .NET 9 / .NET 10 | `http://localhost:5016` | `https://localhost:44376` |
| Umbraco 17 | .NET 10 | `http://localhost:5017` | `https://localhost:44377` |
| Umbraco 18 | .NET 10 | `http://localhost:5018` | `https://localhost:44378` |

For standard AWS S3, leave `AWS:ServiceURL` unset. Set it only in `appsettings.Local.json` when validating MinIO or another S3-compatible endpoint.

For Umbraco 18, also set `Umbraco:CMS:Imaging:HMACSecretKey` in git-ignored `appsettings.Local.json`. Keep the tracked placeholder empty.

## VS Code debugging (all hosts at once)

The Run & Debug view exposes a compound named **All hosts** that starts the four Kestrel
configurations (15.x-18.x) in one go, each with its own debug session, breakpoints, and Debug
Console. `stopAll` is enabled, so stopping one session stops them all.

Every configuration in the compound uses the single `build all hosts` task, which runs one
MSBuild invocation over `src/AF.Umbraco.S3.Media.Storage.sln`. This is required: the hosts share
the package `ProjectReference`, and parallel per-project builds would compete over the same
`obj/` and `bin/` folders, producing non-deterministic failures such as
`Unable to use package assets cache due to I/O error`. VS Code does not start a second instance of
a task that is already running, so the compound builds once and then launches everything.

Only the Kestrel configurations take part in the compound; the IIS Express ones are
Windows-only. The per-project build tasks are kept for the configurations outside the compound.

MSBuild logs are written to the git-ignored `_artifacts/msbuild/` folder, one file per task, with
`verbosity=minimal` for the text log (a few KB). Full detail stays in the companion `.binlog`,
readable with MSBuild Structured Log Viewer.

`build all hosts` is also the default build task, so Cmd+Shift+B (Ctrl+Shift+B on Windows/Linux)
builds the whole solution.

When starting the compound, the Terminal panel must show a single build terminal: that confirms
task deduplication is working.

## Caching behavior

- Images are mirrored into cache using the original image stream.
- Non-image files are not cached in this version.
- Image eligibility uses MIME detection first, then extension fallback.
- `bmp`, `tif`, and `tiff` are excluded from image cache.

## Debugging notes

- If an upload fails during cache write, verify S3 credentials and bucket permissions.
- If a file is uploaded but has no cache asset, ensure it is a supported image format.

## Localization behavior

- User-facing alert messages are localized via `.resx` resources.
- Resource files are stored under `src/AF.Umbraco.S3.Media.Storage/Resources`.
- Neutral/default fallback is `AWSS3FileSystem.resx` (English content).
- If a user culture-specific resource is available (for example `it-IT`), it is used automatically; otherwise the default English resource is used.
- `AF.Umbraco.S3.Media.Storage.csproj` keeps explicit `EmbeddedResource` mappings so manifest names remain `AF.Umbraco.S3.Media.Storage.Core.AWSS3FileSystem*` for runtime compatibility.

## Code quality

- Building the package project no longer creates a NuGet package; run `dotnet pack` when a package is needed.
- Nullable reference types are enabled for the whole package project (`<Nullable>enable</Nullable>`); new code must build without nullable warnings.
- Missing or invalid XML documentation (`CS1591`, `CS1573`, `CS1574`) is reported as a warning and is not suppressed: the package project must build without warnings, apart from the `NU1902`/`NU1903` advisories reported for packages that Umbraco brings in transitively, starting from the minimum supported version `15.0.0` (see the README section "Supported Umbraco versions and security").
- `src/AF.Umbraco.S3.Media.Storage/.editorconfig` lists the code analysis rules enabled as warnings. Add a rule only after fixing its findings.
- The `CI` workflow runs on every pull request; see [Testing](TESTING.md).

## Documentation standards

- XML comments are required for classes, interfaces, methods, functions, and properties across the package codebase.
- XML comments and technical documentation for new or updated areas must be written in English.
- Links from the root `README.md` to other repository files must be absolute GitHub URLs (`https://github.com/afabri73/AF.Umbraco.S3.Media.Storage/blob/main/...`): the README is shipped in the NuGet package, and nuget.org does not resolve relative links.
- Prefer explicit XML comments over `<inheritdoc />` to keep implementation details self-contained for long-term maintenance.

<!-- DOCSYNC:START -->
## Implementation Notes (Code-Aligned)
- User-facing alert messages are localized through `.resx` resources and must remain concise and non-technical.
- Technical logs remain in English and include diagnostic context for troubleshooting (while avoiding noisy temporary culture probes).
- Package logs use the `[AFUS3MS]` prefix for quick filtering in Umbraco logs.
- XML documentation is expected on classes, interfaces, methods, properties, and relevant fields to support long-term maintainability.
- `/// <inheritdoc />` placeholders should be replaced with explicit summaries when maintainability documentation is required.
- ImageSharp validation is limited to formats supported by the bundled decoders; SVG media must bypass that validation path.
<!-- DOCSYNC:END -->
