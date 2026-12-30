using System;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using RedisCache.Data.Abstractions;
using RedisCache.Data.Repositories;
using RedisCache.Models;
using StackExchange.Redis;

namespace RedisCache.Application.Services;

public sealed class ProductService(
    IUnitOfWork unitOfWork,
    ProductRepository productRepository,
    OutboxMessagesRepository outboxRepository,
    IConnectionMultiplexer redis,
    ILogger<ProductService> logger)
{
    public async Task<bool> UpdateProductAsync(Product product)
    {
        var result = await unitOfWork.ExecuteTransactionAsync(async () =>
        {
            var updated = await productRepository.UpdateProductAsync(product);

            if (!updated)
                return (Updated: false, MessageId: 0L);

            var payload = JsonSerializer.Serialize(
                new ProductCacheInvalidationEvent(product.Id));

            var insertedId = await outboxRepository.InsertAsync(
                new CreateOutboxMessage("ProductCacheInvalidation", payload));

            return (Updated: true, MessageId: insertedId);
        });

        if (!result.Updated)
            return false;

        try
        {
            var cache = redis.GetDatabase();
            var transaction = cache.CreateTransaction();
        
            _ = transaction.ScriptEvaluateAsync("""
                local stock = tonumber(redis.call('GET', KEYS[1]));
                
                if stock == nil then return -1 end;
                if stock <= 0 then return 0 end;
                
                redis.call('DECR', KEYS[1]);
                return stock
            """, ["stock:1001"], flags: CommandFlags.CommandRetryAlways);
            
            var transSuccess = await transaction.ExecuteAsync();
            
            logger.LogInformation("transaction Executed success: {success}", transSuccess);
      
            
            await cache.KeyDeleteAsync("product:" + product.Id);
            await outboxRepository.MarkAsProcessedAsync(result.MessageId);
        }
        catch (RedisException redisEx)
        {
            //info: The outbox message remains pending for background processing
            logger.LogWarning(
                redisEx,
                "Redis Invalidation Failed For Product: {product.Id}",
                product.Id
            );
            
        }

        return true;
    }
}