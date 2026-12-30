namespace RedisCache.Models;

public record OutboxMessage(long Id, string EventType, string Payload);

public record CreateOutboxMessage(string EventType, string Payload);