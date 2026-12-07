using AF.Umbraco.S3.Media.Storage.Options;
using AF.Umbraco.S3.Media.Storage.Services;
using Amazon.S3.Model;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AF.Umbraco.S3.Media.Storage.Tests;

/// <summary>
/// Verifies the background S3 cache retention sweep.
/// </summary>
public sealed class AWSS3CacheRetentionHostedServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Verifies that only expired objects under the cache prefix are deleted, across paginated listings.
    /// </summary>
    [Fact]
    public async Task SweepAsync_DeletesExpiredObjectsAcrossPages()
    {
        var listRequests = new List<ListObjectsV2Request>();
        var deletedKeys = new List<string>();
        using var client = new TestAmazonS3Client
        {
            ListV2Handler = (request, _) =>
            {
                listRequests.Add(new ListObjectsV2Request { Prefix = request.Prefix, ContinuationToken = request.ContinuationToken });
                return Task.FromResult(request.ContinuationToken is null
                    ? Page("next", ("cache/old-1.webp", 100), ("cache/new-1.webp", 1))
                    : Page(null, ("cache/cache/old-2.webp", 91), ("cache/new-2.webp", 89)));
            },
            DeleteObjectsHandler = (request, _) =>
            {
                deletedKeys.AddRange(request.Objects.Select(o => o.Key));
                return Task.FromResult(new DeleteObjectsResponse());
            }
        };

        int deleted = await CreateService(client, new AWSS3CacheRetentionOptions()).SweepAsync(CancellationToken.None);

        Assert.Equal(2, deleted);
        Assert.Equal(["cache/old-1.webp", "cache/cache/old-2.webp"], deletedKeys);
        Assert.Equal(2, listRequests.Count);
        Assert.All(listRequests, r => Assert.Equal("cache/", r.Prefix));
        Assert.Equal("next", listRequests[1].ContinuationToken);
        Assert.Equal(1, client.DeleteRequestCount);
    }

    /// <summary>
    /// Verifies that more than 1,000 expired objects are deleted in batches of at most 1,000 keys.
    /// </summary>
    [Fact]
    public async Task SweepAsync_DeletesInBatchesOfOneThousand()
    {
        var batchSizes = new List<int>();
        var objects = Enumerable.Range(0, 2500).Select(i => ($"cache/{i}.webp", 120)).ToArray();
        using var client = new TestAmazonS3Client
        {
            ListV2Handler = (_, _) => Task.FromResult(Page(null, objects)),
            DeleteObjectsHandler = (request, _) =>
            {
                batchSizes.Add(request.Objects.Count);
                return Task.FromResult(new DeleteObjectsResponse());
            }
        };

        int deleted = await CreateService(client, new AWSS3CacheRetentionOptions()).SweepAsync(CancellationToken.None);

        Assert.Equal(2500, deleted);
        Assert.Equal([1000, 1000, 500], batchSizes);
    }

    /// <summary>
    /// Verifies that a custom cache prefix is listed instead of the default one.
    /// </summary>
    [Fact]
    public async Task SweepAsync_CustomCachePrefix_ListsConfiguredPrefix()
    {
        string? prefix = null;
        using var client = new TestAmazonS3Client
        {
            ListV2Handler = (request, _) =>
            {
                prefix = request.Prefix;
                return Task.FromResult(new ListObjectsV2Response());
            }
        };
        AWSS3FileSystemOptions options = S3TestInfrastructure.CreateOptions();
        options.CacheBucketPrefix = "tenant-a/cache";
        options.UseListObjectsV2 = true;

        await CreateService(client, options).SweepAsync(CancellationToken.None);

        Assert.Equal("tenant-a/cache/", prefix);
    }

    /// <summary>
    /// Verifies that a disabled retention, or an instance excluded from sweeping, does not contact S3.
    /// </summary>
    /// <param name="enabled">The Enabled option.</param>
    /// <param name="sweepOnThisInstance">The SweepOnThisInstance option.</param>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task SweepAsync_Disabled_DoesNotListCache(bool enabled, bool sweepOnThisInstance)
    {
        using var client = new TestAmazonS3Client();

        int deleted = await CreateService(client, new AWSS3CacheRetentionOptions { Enabled = enabled, SweepOnThisInstance = sweepOnThisInstance })
            .SweepAsync(CancellationToken.None);

        Assert.Equal(0, deleted);
        Assert.Equal(0, client.ListRequestCount);
    }

    /// <summary>
    /// Verifies that test mode overrides Enabled and uses minute-based ages and second-based intervals.
    /// </summary>
    [Fact]
    public void GetSettings_TestMode_OverridesNormalSettings()
    {
        AWSS3FileSystemOptions options = S3TestInfrastructure.CreateOptions();
        options.CacheRetention = new AWSS3CacheRetentionOptions { Enabled = false, TestModeEnable = true, TestModeMaxAgeMinutes = 5, TestModeSweepSeconds = 15 };

        var settings = AWSS3CacheRetentionHostedService.GetSettings(options);

        Assert.True(settings.Enabled);
        Assert.Equal(TimeSpan.FromMinutes(5), settings.MaxAge);
        Assert.Equal(TimeSpan.FromSeconds(15), settings.Interval);
    }

    /// <summary>
    /// Verifies that the normal-mode sweep interval defaults to 12 hours and follows <see cref="AWSS3CacheRetentionOptions.SweepIntervalHours" />.
    /// </summary>
    [Fact]
    public void GetSettings_NormalMode_UsesConfiguredSweepInterval()
    {
        AWSS3FileSystemOptions options = S3TestInfrastructure.CreateOptions();
        Assert.Equal(TimeSpan.FromHours(12), AWSS3CacheRetentionHostedService.GetSettings(options).Interval);

        options.CacheRetention = new AWSS3CacheRetentionOptions { SweepIntervalHours = 3 };

        Assert.Equal(TimeSpan.FromHours(3), AWSS3CacheRetentionHostedService.GetSettings(options).Interval);
    }

    /// <summary>
    /// Verifies that the default V1 listing pages with the last key as marker when S3 returns no <c>NextMarker</c>.
    /// </summary>
    [Fact]
    public async Task SweepAsync_DefaultV1Listing_PagesWithLastKeyMarker()
    {
        var markers = new List<string?>();
        var deletedKeys = new List<string>();
        using var client = new TestAmazonS3Client
        {
            ListHandler = (request, _) =>
            {
                markers.Add(request.Marker);
                return Task.FromResult(request.Marker is null
                    ? V1Page(true, ("cache/a-old.webp", 100), ("cache/b-new.webp", 1))
                    : V1Page(false, ("cache/c-old.webp", 95)));
            },
            ListV2Handler = (_, _) => throw new InvalidOperationException("V2 must not be used by default."),
            DeleteObjectsHandler = (request, _) =>
            {
                deletedKeys.AddRange(request.Objects.Select(o => o.Key));
                return Task.FromResult(new DeleteObjectsResponse());
            }
        };
        AWSS3FileSystemOptions options = S3TestInfrastructure.CreateOptions();

        int deleted = await CreateService(client, options).SweepAsync(CancellationToken.None);

        Assert.Equal(2, deleted);
        Assert.Equal(["cache/a-old.webp", "cache/c-old.webp"], deletedKeys);
        Assert.Equal([null, "cache/b-new.webp"], markers);
    }

    /// <summary>
    /// Verifies that the retry delay starts at one minute, doubles after each consecutive failure, and is capped at the
    /// sweep interval.
    /// </summary>
    [Fact]
    public void GetRetryDelay_DoublesAndIsCappedAtInterval()
    {
        TimeSpan interval = TimeSpan.FromHours(12);

        Assert.Equal(TimeSpan.FromMinutes(1), AWSS3CacheRetentionHostedService.GetRetryDelay(1, interval));
        Assert.Equal(TimeSpan.FromMinutes(2), AWSS3CacheRetentionHostedService.GetRetryDelay(2, interval));
        Assert.Equal(TimeSpan.FromMinutes(8), AWSS3CacheRetentionHostedService.GetRetryDelay(4, interval));
        Assert.Equal(TimeSpan.FromMinutes(512), AWSS3CacheRetentionHostedService.GetRetryDelay(10, interval));
        Assert.Equal(interval, AWSS3CacheRetentionHostedService.GetRetryDelay(11, interval));
        Assert.Equal(interval, AWSS3CacheRetentionHostedService.GetRetryDelay(int.MaxValue, interval));
        Assert.Equal(TimeSpan.FromSeconds(30), AWSS3CacheRetentionHostedService.GetRetryDelay(1, TimeSpan.FromSeconds(30)));
    }

    private static ListObjectsResponse V1Page(bool truncated, params (string Key, int AgeDays)[] objects) =>
        new()
        {
            IsTruncated = truncated,
            S3Objects = [.. objects.Select(o => new S3Object { Key = o.Key, LastModified = Now.UtcDateTime.AddDays(-o.AgeDays) })]
        };

    private static AWSS3CacheRetentionHostedService CreateService(TestAmazonS3Client client, AWSS3CacheRetentionOptions retention)
    {
        AWSS3FileSystemOptions options = S3TestInfrastructure.CreateOptions();
        options.CacheRetention = retention;
        options.UseListObjectsV2 = true;
        return CreateService(client, options);
    }

    private static AWSS3CacheRetentionHostedService CreateService(TestAmazonS3Client client, AWSS3FileSystemOptions options) =>
        new(new StaticOptionsMonitor(options), client, NullLogger<AWSS3CacheRetentionHostedService>.Instance, new FixedTimeProvider(Now));

    private static ListObjectsV2Response Page(string? nextToken, params (string Key, int AgeDays)[] objects) =>
        new()
        {
            IsTruncated = nextToken != null,
            NextContinuationToken = nextToken,
            S3Objects = [.. objects.Select(o => new S3Object { Key = o.Key, LastModified = Now.UtcDateTime.AddDays(-o.AgeDays) })]
        };

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow() => now;
    }
}
