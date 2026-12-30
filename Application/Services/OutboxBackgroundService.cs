using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace RedisCache.Application.Services;

public sealed class OutboxBackgroundService(
    ILogger<OutboxBackgroundService> logger,
    IServiceScopeFactory factory
    ) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Outbox Background Service is starting.");

        while (!stoppingToken.IsCancellationRequested)
        {
         
            await using var scope = factory.CreateAsyncScope();
            var outboxProcessor = scope.ServiceProvider.GetRequiredService<OutboxProcessor>();
            await outboxProcessor.ProcessPendingMessagesAsync(stoppingToken);
            
            await Task.Delay(
                TimeSpan.FromSeconds(5),
                stoppingToken);
        }
    }
}