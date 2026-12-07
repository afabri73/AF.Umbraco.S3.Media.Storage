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

`Umbraco:Storage:AWSS3:Media:BrowserCacheMaxAgeDays` (default `7`, range `0`-`365`) is the `Cache-Control: max-age` sent with media served directly from S3. Responses also carry `must-revalidate`, an `ETag`, and `Last-Modified`, so once the lifetime expires browsers revalidate with a conditional request and get `304 Not Modified` when the object is unchanged. `0` makes browsers revalidate on every request. It does not affect ImageSharp-processed images, whose browser cache lifetime is set by Umbraco's ImageSharp settings (`Umbraco:CMS:Imaging:Cache:BrowserMaxAge`).

`Umbraco:Storage:AWSS3:Media:UseListObjectsV2` (default `false`) makes every S3 listing (directory listings, deletes, cache cleanup, and the retention sweep) use the `ListObjectsV2` API instead of `ListObjects` (V1). The two APIs return the same object keys, so media uploaded by earlier versions of the package are found in both modes and nothing needs to be migrated. V2 is the API recommended by AWS; keep the default for S3-compatible storage that does not support V2.

`Umbraco:Storage:AWSS3:Media:CacheRetention:SweepIntervalHours` (default `12`, range `1`-`720`) is the interval between two retention sweeps outside test mode. Each sweep lists every object under the cache prefix, so a shorter interval removes expired objects sooner at the cost of more S3 list requests. The first sweep starts one minute after startup, so it does not compete with application startup. A failed sweep is retried after 1 minute, then 2, 4, 8 minutes and so on, never longer than `SweepIntervalHours`; the next successful sweep restores the normal interval. A persistent error, such as a missing permission, therefore no longer logs a warning every minute.

Both values are normalized by trimming leading/trailing slashes, converting backslashes to forward slashes, removing empty path segments, and lowercasing the prefix. Empty values fall back to their defaults.

These settings do not change the public Umbraco media URL path. Public URLs continue to use `Umbraco:CMS:Global:UmbracoMediaPath` (normally `/media`) unless `BucketHostName` is configured for CDN/S3-hosted public URLs.

## Operational recommendations

- Use least-privilege IAM policies for the target bucket (see [Minimal IAM policy](#minimal-iam-policy)).
- Never leave `CacheRetention:TestModeEnable` on outside a test environment (see [Cache retention test mode](#cache-retention-test-mode)).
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

## Minimal IAM policy

The package needs these S3 permissions on the media bucket. Replace `YOUR_BUCKET`:

```json
{
  "Version": "2012-10-17",
  "Statement": [
    {
      "Sid": "BucketLevel",
      "Effect": "Allow",
      "Action": "s3:ListBucket",
      "Resource": "arn:aws:s3:::YOUR_BUCKET"
    },
    {
      "Sid": "ObjectLevel",
      "Effect": "Allow",
      "Action": [
        "s3:GetObject",
        "s3:PutObject",
        "s3:DeleteObject"
      ],
      "Resource": "arn:aws:s3:::YOUR_BUCKET/*"
    }
  ]
}
```

What each permission is used for:

| Permission | Operations |
|---|---|
| `s3:ListBucket` | Startup check (`HeadBucket`), directory listings, cache cleanup on delete, retention sweep (`ListObjects`, or `ListObjectsV2` with `UseListObjectsV2`; both need the same permission), and the `404` returned for missing objects (without it S3 answers `403`). |
| `s3:GetObject` | Media delivery, metadata reads (`HeadObject`), ImageSharp source and cache reads. |
| `s3:PutObject` | Media uploads and ImageSharp cache writes. |
| `s3:DeleteObject` | Media deletes, cache cleanup, and the retention sweep (`DeleteObjects` is authorized per object by this permission). |

Add these only when you use the matching feature:

- `s3:PutObjectAcl` when `CannedACL` is configured (any value, `private` included, sends an ACL with each upload).
- `kms:GenerateDataKey` and `kms:Decrypt` on the key when the bucket or `ServerSideEncryptionMethod` uses SSE-KMS.

To narrow the object statement, list only the prefixes the package writes, for example `arn:aws:s3:::YOUR_BUCKET/media/*` and `arn:aws:s3:::YOUR_BUCKET/cache/*` with the default `MediaBucketPrefix` and `CacheBucketPrefix`. Keep `DeleteLegacyCachePrefixes` in mind: with the default `true`, deletes also touch `cache/` and `cache/cache/`.

## Cache retention test mode

`Umbraco:Storage:AWSS3:Media:CacheRetention:TestModeEnable` is meant only for local tests of the retention sweep. When it is `true`:

- it overrides `Enabled`, so the sweep runs even if retention is disabled;
- the sweep runs every `TestModeSweepSeconds` (default 30 seconds) instead of every `SweepIntervalHours` (default 12 hours), listing the whole cache prefix each time;
- every cached object older than `TestModeMaxAgeMinutes` (default 10 minutes) is deleted, so ImageSharp has to regenerate most transformed images.

On a production site this multiplies S3 list and delete requests and empties the image cache continuously. Keep it `false` outside test environments.

## Smoke endpoints (opt-in)

Enable smoke endpoints for local validation and CI by setting:

```bash
AF_SMOKE_TESTS=1
```

Endpoints:

- `GET /smoke/health`
- `POST /smoke/media-upload`

These endpoints are disabled by default. They are served only when `AF_SMOKE_TESTS=1` is set **and** the host runs in the `Development` environment; in any other environment the requests continue through the pipeline as if the endpoints did not exist. Never enable them on a public site.
