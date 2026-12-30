using System;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using RedisCache.Data.Repositories;
using RedisCache.Models;
using StackExchange.Redis;

namespace RedisCache.Application.Services;

public sealed class OutboxProcessor(
    OutboxMessagesRepository outboxRepository,
    IConnectionMultiplexer redis,
    ILogger<OutboxProcessor> logger)
{
    public async Task ProcessPendingMessagesAsync(CancellationToken cancellationToken)
    {
        var messages = await outboxRepository.GetPendingMessagesAsync(10);
        foreach (var message in messages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await ProcessMessageAsync(message);
        }
    }

    private async Task ProcessMessageAsync(OutboxMessage message)
    {
        switch (message.EventType)
        {
            case "ProductCacheInvalidation":
                await ProcessProductCacheInvalidation(message);
                break;

            default:
                logger.LogWarning(
                    "Unknown Outbox event type: {EventType}",
                    message.EventType);
                break;
        }
    }

    private async Task ProcessProductCacheInvalidation(OutboxMessage message)
    {
        ProductCacheInvalidationEvent? cacheInvalidationEvent = default;
        
        try
        {
            cacheInvalidationEvent =
            JsonSerializer.Deserialize<ProductCacheInvalidationEvent>(message.Payload);
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("Cannot Deserialize to ProductCacheInvalidation Event");
        }
        

        if (cacheInvalidationEvent is null)
        {
            logger.LogWarning(
                "Failed to deserialize Outbox message {MessageId}.",
                message.Id
            );

            return;
        }

        try
        {
            var cache = redis.GetDatabase();

            await cache.KeyDeleteAsync(
                $"product:{cacheInvalidationEvent.ProductId}");
        }
        catch (RedisException redisException)
        {
            logger.LogWarning(
                redisException, "Failed to Invalidate cache for Product : {productId}",
                cacheInvalidationEvent.ProductId
            );

            await outboxRepository.IncrementRetryCountAsync((long)message.Id!);

            return;
        }


        var markedAsProcessed =
            await outboxRepository.MarkAsProcessedAsync((long)message.Id!);

        if (!markedAsProcessed)
        {
            logger.LogWarning(
                "Outbox message {MessageId} was not marked as processed.",
                message.Id);
        }
    }
}