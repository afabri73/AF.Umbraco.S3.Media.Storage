# Project-specific instructions

These instructions apply only to the current repository and all files below this repository root.

## Language policy

This is a public community project. All source-code comments and all project documentation must be written exclusively in English.

This requirement includes:

- inline comments and XML documentation;
- README files and Markdown documentation under `docs/`;
- technical and user manuals;
- changelog entries and release notes;
- NuGet, package, and marketplace descriptive metadata;
- commit subjects and commit bodies, including Conventional Commit descriptions.

When global quality or documentation directives require Italian, this project-specific policy overrides only that language requirement. All other global quality, testing, documentation, versioning, and commit requirements remain applicable.

Localization resources and translated user-facing content are outside this policy and may use their intended target language.

Before completing a change, verify that no new non-English comments or documentation have been introduced.

## Commit language and format

All commit subjects and bodies must be written exclusively in English. This repository-specific rule overrides any global instruction that requires an Italian commit description.

Commits must use Conventional Commits with an English type and, when the technical scope is identifiable, a short lowercase scope.

The suffix `(release X.Y.Z)` is reserved exclusively for the final commit that actually prepares the new package version for publication. That commit must move the pending changelog entries from `Unreleased` into the corresponding version section and align the complete version across every package manifest and version-bearing metadata file.

Preparatory, development, documentation, test, compatibility, CI, and packaging-workflow commits must not include a release suffix or otherwise present the planned version as already released, even when their changes are intended for that release.

## Release versioning policy

During issue and pull-request development, keep the current published version unchanged in the changelog, README, package manifests, and marketplace metadata. Record pending public changes under the `Unreleased` changelog section.

Only bump the version when all planned changes are complete and the user explicitly requests preparation of a new release or NuGet package. At that point, move the pending changelog entries into the new version section, align every version-bearing file, and apply the `(release X.Y.Z)` suffix only to that final release commit.
