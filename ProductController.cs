
using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Polly;
using Polly.CircuitBreaker;
using Polly.Registry;
using RedisCache.Application.Filters;
using RedisCache.Application.Services;
using RedisCache.Data.Repositories;
using RedisCache.Models;
using RedisCache.Monitoring;
using StackExchange.Redis;

namespace RedisCache;

[Route("api/[controller]")]
[ApiController]
public class ProductController : ControllerBase
{
    private readonly IConnectionMultiplexer _redis;
    private readonly ProductRepository _repository;
    private readonly ResiliencePipeline _resiliencePipeline;
    private readonly ILogger<ProductController> _logger;
    private readonly ProductService _productService;

    public ProductController(
        IConnectionMultiplexer connectionMultiplexer,
        ResiliencePipelineProvider<string> resiliencePipelineProvider,
        ILogger<ProductController> logger,
        ProductRepository repository,
        ProductService productService)
    {
        _redis = connectionMultiplexer;
        _resiliencePipeline =
            resiliencePipelineProvider.GetPipeline("Redis-Resilience-Pipeline");
        _logger = logger;
        _repository = repository;
        _productService = productService;
    }

    [EnableRateLimit(2, 60, RateLimitFailurePolicy.FailClosed)]
    [HttpGet("products/{productId:int}")]
    public async Task<IActionResult> GetProduct(
        int productId,
        CancellationToken cancellationToken)
    {
        var cacheDb = _redis.GetDatabase();
        var cacheKey = $"product:{productId}";

        // Tracks the outcome of the Redis GET operation.
        var cache = "Unavailable"; // Hit | Miss | Unavailable | Corrupted

        RedisValue cachedValue = default;

        // 1. Try reading from Redis.
        try
        {
            cachedValue = await _resiliencePipeline.ExecuteAsync(
                async _ => await cacheDb.StringGetAsync(cacheKey),
                cancellationToken);

            cache = cachedValue.HasValue ? "Hit" : "Miss";

            // A miss is counted when Redis successfully reports a missing key.
            if (cache == "Miss")
            {
                CacheMetrics.CacheMissCounter.Add(1);
            }
        }
        catch (BrokenCircuitException)
        {
            _logger.LogWarning(
                "Redis circuit is open, bypassing cache.");
        }
        catch (RedisException ex)
        {
            _logger.LogWarning(ex, "Redis GET failed.");
        }

        // 2. Return a valid cached product.
        if (cache == "Hit")
        {
            try
            {
                var cachedProduct =
                    JsonSerializer.Deserialize<Product>(cachedValue.ToString());

                if (cachedProduct is not null)
                {
                    CacheMetrics.CacheHitCounter.Add(1);
                    return Ok(cachedProduct);
                }

                // The key exists, but its value is not a valid Product.
                cache = "Corrupted";
            }
            catch (JsonException ex)
            {
                cache = "Corrupted";

                _logger.LogWarning(
                    ex,
                    "Cached value could not be deserialized.");
            }
        }

        // 3. Fall back to SQL Server.
        var product = await _repository.GetProductAsync(productId);

        if (product is null)
        {
            return NotFound();
        }

        // 4. Populate or repair Redis after a miss or corrupted value.
        if (cache is "Miss" or "Corrupted")
        {
            try
            {
                await _resiliencePipeline.ExecuteAsync(
                    async _ => await cacheDb.StringSetAsync(
                        cacheKey,
                        JsonSerializer.Serialize(product),
                        TimeSpan.FromMinutes(1)),
                    cancellationToken);
            }
            catch (BrokenCircuitException)
            {
                _logger.LogWarning(
                    "Redis circuit is open, skipping cache SET.");
            }
            catch (RedisException ex)
            {
                _logger.LogWarning(ex, "Redis SET failed.");
            }
        }

        return Ok(product);
    }

    [HttpPut("products/{productId:int}")]
    public async Task<IActionResult> UpdateProduct(
        int productId,
        [FromBody] Product updatedProduct)
    {
        if (productId != updatedProduct.Id)
        {
            return BadRequest("Product id mismatch");
        }

        var updated =
            await _productService.UpdateProductAsync(updatedProduct);

        if (!updated)
        {
            return NotFound("Product not found");
        }

        return NoContent();
    }
}
