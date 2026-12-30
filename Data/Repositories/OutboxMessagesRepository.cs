using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Dapper;
using RedisCache.Models;

namespace RedisCache.Data.Repositories;

public sealed class OutboxMessagesRepository(
    SqlUnitOfWork unitOfWork,
    SqlConnectionFactory sqlConnectionFactory)
{
    public async Task<long> InsertAsync(CreateOutboxMessage message)
    {
        const string sql = """
                           INSERT INTO OutboxMessages (EventType, Payload)
                           OUTPUT INSERTED.ID
                           VALUES (@EventType, @Payload)
                           """;

        var connection = unitOfWork.Connection
                         ?? throw new InvalidOperationException(
                             "An active database connection is required.");

        return await connection.QuerySingleAsync<long>(
            sql,
            message,
            transaction: unitOfWork.Transaction
        );
    }

    public async Task<bool> MarkAsProcessedAsync(long messageId)
    {
        const string sql = """
                            UPDATE OutboxMessages 
                            SET ProcessedAtUtc = SYSUTCDATETIME() 
                            WHERE ID = @MessageId 
                            AND ProcessedAtUtc IS NULL
                           """;

        await using var connection = sqlConnectionFactory.CreateConnection();

        await connection.OpenAsync();

        var affectedRows = await connection.ExecuteAsync(
            sql,
            new { MessageId = messageId },
            transaction: unitOfWork.Transaction);

        return affectedRows > 0;
    }

    public async Task IncrementRetryCountAsync(long messageId)
    {
        const string sql = """
                           UPDATE OutboxMessages 
                           SET RetryCount = RetryCount + 1
                           WHERE ID = @MessageId 
                           AND ProcessedAtUtc IS NULL
                           """;
        await using var connection = sqlConnectionFactory.CreateConnection();
        await connection.OpenAsync();

        await connection.ExecuteAsync(
            sql,
            new { MessageId = messageId }
        );
    }

    public async Task<IEnumerable<OutboxMessage>> GetPendingMessagesAsync(int batchSize)
    {
        const string sql = """
                           SELECT TOP (@BatchSize)
                               Id,
                               EventType,
                               Payload
                           FROM OutboxMessages
                           WHERE ProcessedAtUtc IS NULL
                           ORDER BY Id;
                           """;

        await using var connection = sqlConnectionFactory.CreateConnection();
        await connection.OpenAsync();

        return await connection.QueryAsync<OutboxMessage>(
            sql,
            new { BatchSize = batchSize }
        );
    }
}