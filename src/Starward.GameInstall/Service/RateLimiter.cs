using System.Threading.RateLimiting;

namespace Starward.GameInstall.Service;

internal static class RateLimiter
{

    /// <summary>
    /// 令牌桶的最小粒度，同时也是限速时的单次申请上限
    /// </summary>
    private const int MINIMUM_UNIT = 1 << 12;

    private static TokenBucketRateLimiter _limiter;

    public static bool EnableLimit { get; set; }

    public static int BytesPerSecond { get; private set; }


    static RateLimiter()
    {
        SetLimit(int.MaxValue);
    }


    public static int SetLimit(int bytesPerSec)
    {
        var oldLimiter = _limiter;
        int limit = Math.Clamp(bytesPerSec / 10, MINIMUM_UNIT, int.MaxValue);
        _limiter = new TokenBucketRateLimiter(new TokenBucketRateLimiterOptions
        {
            AutoReplenishment = true,
            QueueLimit = int.MaxValue,
            TokenLimit = limit,
            ReplenishmentPeriod = TimeSpan.FromMilliseconds(100),
            TokensPerPeriod = limit,
        });
        BytesPerSecond = Math.Clamp(limit, 0, int.MaxValue / 10) * 10;
        oldLimiter?.Dispose();
        return BytesPerSecond;
    }


    public static async ValueTask AcquireAsync(int bytes, CancellationToken cancellation = default)
    {
        if (!EnableLimit)
        {
            return;
        }
        // 单次读取的字节数可能大于令牌桶容量，按最小粒度拆分申请
        TokenBucketRateLimiter limiter = _limiter;
        while (bytes > 0)
        {
            int size = Math.Min(bytes, MINIMUM_UNIT);
            using RateLimitLease lease = await limiter.AcquireAsync(size, cancellation).ConfigureAwait(false);
            if (!lease.IsAcquired)
            {
                throw new InvalidOperationException("Rate limit acquire failed.");
            }
            bytes -= size;
        }
    }

}

