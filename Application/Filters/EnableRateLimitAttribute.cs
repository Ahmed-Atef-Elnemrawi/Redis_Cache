using Microsoft.AspNetCore.Mvc;

namespace RedisCache.Application.Filters;

public sealed class EnableRateLimitAttribute : TypeFilterAttribute
{
    public EnableRateLimitAttribute(int limit, int windowSeconds, RateLimitFailurePolicy failurePolicy = RateLimitFailurePolicy.FailOpen)
        : base(typeof(RateLimitFilter))
    {
        Arguments = [limit, windowSeconds, failurePolicy];
    }
}
