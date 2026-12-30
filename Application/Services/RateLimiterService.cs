using System.Threading.Tasks;
using StackExchange.Redis;

namespace RedisCache.Application.Services;

public class RateLimiterService(IConnectionMultiplexer redis)
{
    private const string script = """
        local current = redis.call("INCR", KEYS[1]);
        
        if current == 1 then 
            redis.call('EXPIRE', KEYS[1], ARGV[2])
            end;
            
        if current > tonumber(ARGV[1]) then 
            return 0
            end;
            
        return 1;
    """;


    public async Task<bool> IsAllowedAsync(string key, int limit, int windowSeconds)
    {
        var cache = redis.GetDatabase();

        var result = await cache.ScriptEvaluateAsync(script, [key], [limit.ToString(), windowSeconds.ToString()]);

        return (int)result == 1;
    }
}
