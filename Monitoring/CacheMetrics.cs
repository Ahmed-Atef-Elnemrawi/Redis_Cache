using System.Diagnostics.Metrics;

namespace RedisCache.Monitoring;

public static class CacheMetrics
{
    private static readonly Meter Meter = new("RedisCache");

    public static readonly Counter<long> CacheHitCounter =
        Meter.CreateCounter<long>("cache.hit");

    public static readonly Counter<long> CacheMissCounter = 
        Meter.CreateCounter<long>("cache.miss");


}

