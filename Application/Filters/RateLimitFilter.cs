
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Logging;
using RedisCache.Application.Services;
using StackExchange.Redis;

namespace RedisCache.Application.Filters;

public sealed class RateLimitFilter(
    int limit,
    int windowSeconds,
    RateLimitFailurePolicy failurePolicy,
    RateLimiterService rateLimiterService,
    ILogger<RateLimitFilter> logger)
    : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var ipAddress =
            context.HttpContext.Connection.RemoteIpAddress?.ToString()
            ?? "unknown";

        var endpoint = context.ActionDescriptor.AttributeRouteInfo?.Template
            ?? context.HttpContext.Request.Path.ToString()
            ?? "unkown";

        var key = $"rate-limit:{endpoint}:{ipAddress}";

        logger.LogInformation("key is a key of: {key}", key);

        try
        {
            var isAllowed = await rateLimiterService.IsAllowedAsync(
                key,
                limit,
                windowSeconds);

            if (!isAllowed)
            {
                context.Result = new ObjectResult(new
                {
                    Message = "Too many requests."
                })
                {
                    StatusCode = StatusCodes.Status429TooManyRequests
                };

                return;
            }
        }
        catch (RedisException ex)
        {
            logger.LogError(
                ex,
                "Redis Rate Limiter failed for endpoint {Endpoint}.",
                endpoint);

            if (failurePolicy == RateLimitFailurePolicy.FailOpen)
            {
                await next();
                return;
            }

            context.Result = new ObjectResult(new
            {
                Message = "Rate limiting service is temporarily unavailable."
            })
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable
            };

            return;
        }

        await next();
    }
}
