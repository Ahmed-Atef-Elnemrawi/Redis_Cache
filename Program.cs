
using System;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Polly;
using Polly.CircuitBreaker;
using RedisCache.Application.Services;
using RedisCache.Data;
using RedisCache.Data.Abstractions;
using RedisCache.Data.Repositories;
using RedisCache.Monitoring;
using Scalar.AspNetCore;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddControllers();

// Redis Configuration
var redisConnectionString =
    builder.Configuration["Redis:ConnectionString"]
    ?? throw new InvalidOperationException(
        "Redis connection string is missing.");

builder.Services.AddSingleton<IConnectionMultiplexer>(_ =>
    ConnectionMultiplexer.Connect(
        redisConnectionString,
        options =>
        {
            // Allow the application to start even if Redis is unavailable.
            options.AbortOnConnectFail = false;

            // Fail immediately instead of queueing commands while disconnected.
            options.BacklogPolicy = BacklogPolicy.FailFast;
        }));

// Redis Circuit Breaker
builder.Services.AddResiliencePipeline(
    "Redis-Resilience-Pipeline",
    (pipelineBuilder, context) =>
    {
        var logger = context.ServiceProvider
            .GetRequiredService<ILoggerFactory>()
            .CreateLogger("Redis.Resilience");

        pipelineBuilder.AddCircuitBreaker(
            new CircuitBreakerStrategyOptions
            {
                FailureRatio = 1.0,
                MinimumThroughput = 3,
                SamplingDuration = TimeSpan.FromSeconds(10),
                BreakDuration = TimeSpan.FromSeconds(15),

                ShouldHandle = new PredicateBuilder()
                    .Handle<RedisException>(),

                OnOpened = args =>
                {
                    logger.LogWarning(
                        "Redis circuit OPENED for {BreakSeconds}s. Last error: {Error}",
                        args.BreakDuration.TotalSeconds,
                        args.Outcome.Exception?.GetType().Name);

                    return default;
                },

                OnHalfOpened = _ =>
                {
                    logger.LogInformation(
                        "Redis circuit HALF-OPEN, testing Redis recovery.");

                    return default;
                },

                OnClosed = _ =>
                {
                    logger.LogInformation(
                        "Redis circuit CLOSED, Redis operations are allowed again.");

                    return default;
                }
            });
    });

// OpenTelemetry Metrics
builder.Services
    .AddOpenTelemetry()
    .ConfigureResource(resource =>
        resource.AddService(serviceName: "RedisCache"))
    .WithMetrics(metrics =>
    {
        metrics
            .AddMeter("RedisCache")
            .AddPrometheusExporter();
    })
    .WithTracing(tracing =>
    {
        tracing.AddAspNetCoreInstrumentation();
        tracing.AddSqlClientInstrumentation();
        tracing.AddHttpClientInstrumentation();
        tracing.AddConsoleExporter();
    });

// Database and Repositories
builder.Services.AddSingleton<SqlConnectionFactory>();

builder.Services.AddScoped<SqlUnitOfWork>();
builder.Services.AddScoped<IUnitOfWork>(
    sp => sp.GetRequiredService<SqlUnitOfWork>());

builder.Services.AddScoped<ProductRepository>();
builder.Services.AddScoped<OutboxMessagesRepository>();

// Application Services
builder.Services.AddScoped<ProductService>();
builder.Services.AddScoped<OutboxProcessor>();
builder.Services.AddScoped<RateLimiterService>();

// Background Services
builder.Services.AddHostedService<OutboxBackgroundService>();

// Health Checks
builder.Services.AddHealthChecks()
    .AddCheck(
        "self",
        () => HealthCheckResult.Healthy(),
        tags: ["live"])
    .AddSqlServer(
        name: "Sql Server",
        connectionString:
            builder.Configuration["ConnectionStrings:DefaultConnection"]!,
        tags: ["ready"]);

var app = builder.Build();

// Prometheus Metrics Endpoint
app.MapPrometheusScrapingEndpoint();

// Liveness: checks whether the application is running.
app.MapHealthChecks(
    "/health/live",
    new HealthCheckOptions
    {
        Predicate = check => check.Tags.Contains("live")
    });

// Readiness: checks whether required dependencies are available.
app.MapHealthChecks(
    "/health/ready",
    new HealthCheckOptions
    {
        Predicate = check => check.Tags.Contains("ready")
    });

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.UseHttpsRedirection();

app.MapControllers();

app.Run();
