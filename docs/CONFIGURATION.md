# Configuration Reference

## Required settings

Configure the S3 provider settings used by the package in your Umbraco host configuration. No `Program.cs` changes are required.

Typical configuration areas:

- AWS access key / secret key
- AWS region
- Bucket name
- Optional prefix / path settings

The file system options are validated when the host starts. A missing `BucketName` or an out-of-range value (for example `InMemoryBufferLimitMB` outside 0-2048) stops startup with an `OptionsValidationException` that names the failing setting.

### Optional S3 object prefixes

`Umbraco:Storage:AWSS3:Media:MediaBucketPrefix` controls the internal S3 object key prefix used for original media files. It defaults to `media`.

`Umbraco:Storage:AWSS3:Media:CacheBucketPrefix` controls the internal S3 object key prefix used for mirrored media cache and ImageSharp transformed cache files. It defaults to `cache`.

`Umbraco:Storage:AWSS3:Media:DeleteLegacyCachePrefixes` (default `true`) makes media deletes also clean the fixed `cache/` and `cache/cache/` prefixes written by earlier versions, even when `CacheBucketPrefix` is customized. Set it to `false` when the bucket is shared with other content under `cache/`, or once no legacy cache entries remain: deletes then touch only the configured cache prefix and use one S3 list request instead of up to five. The default is planned to become `false` in a future major version.

`Umbraco:Storage:AWSS3:Media:InMemoryBufferLimitMB` (default `16`, range `0`-`2048`) is the largest object size buffered in memory when a media file is opened or uploaded. Larger objects, and uploads of unknown length, are buffered in a temporary file under the system temp folder that is deleted when the stream is closed; `0` always uses a temporary file. Make sure the temp folder has room for the largest media file you serve through Umbraco.

`Umbraco:Storage:AWSS3:Media:FailOnStartupCheck` (default `true`) decides whether a failed `HeadBucket` connectivity check at startup blocks the application. With `false`, the failure is logged as an error and the site starts.

Both values are normalized by trimming leading/trailing slashes, converting backslashes to forward slashes, removing empty path segments, and lowercasing the prefix. Empty values fall back to their defaults.

These settings do not change the public Umbraco media URL path. Public URLs continue to use `Umbraco:CMS:Global:UmbracoMediaPath` (normally `/media`) unless `BucketHostName` is configured for CDN/S3-hosted public URLs.

## Operational recommendations

- Use least-privilege IAM policies for the target bucket.
- Keep production credentials out of source control.
- Validate read/write/list permissions for media and cache keys.
- For standard AWS S3, configure `AWS:Region` and credentials only. Do not configure `AWS:ServiceURL` with a placeholder because it overrides the regional endpoint and can cause slow DNS failures during the startup connectivity check.
- Configure `AWS:ServiceURL` and `AWS:ForcePathStyle` only for S3-compatible endpoints such as MinIO. Keep these local endpoint settings in git-ignored `appsettings.Local.json`.

### Umbraco 18 ImageSharp HMAC secret

Umbraco 18 uses `Umbraco:CMS:Imaging:HMACSecretKey` to protect ImageSharp URLs. In the repository compatibility host, the tracked `appsettings.json` contains an empty placeholder and `appsettings.Development.json` does not override it. Configure the real secret only in git-ignored `appsettings.Local.json`:

```json
{
  "Umbraco": {
    "CMS": {
      "Imaging": {
        "HMACSecretKey": "YOUR_LOCAL_SECRET"
      }
    }
  }
}
```

Use a unique, high-entropy value for each environment and never commit it.

## Smoke endpoints (opt-in)

Enable smoke endpoints for local validation and CI by setting:

```bash
AF_SMOKE_TESTS=1
```

Endpoints:

- `GET /smoke/health`
- `POST /smoke/media-upload`

These endpoints are disabled by default. They are served only when `AF_SMOKE_TESTS=1` is set **and** the host runs in the `Development` environment; in any other environment the requests continue through the pipeline as if the endpoints did not exist. Never enable them on a public site.
