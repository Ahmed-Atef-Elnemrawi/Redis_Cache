
using System;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using RedisCache.Data.Abstractions;

namespace RedisCache.Data;

public sealed class SqlUnitOfWork(
    SqlConnectionFactory connectionFactory)
    : IUnitOfWork, IAsyncDisposable
{
    public SqlConnection? Connection { get; private set; }

    public SqlTransaction? Transaction { get; private set; }

    public async Task<TResult> ExecuteTransactionAsync<TResult>(
        Func<Task<TResult>> operation)
    {
        ArgumentNullException.ThrowIfNull(operation);

        await BeginTransactionAsync();

        try
        {
            TResult result;

            try
            {
                result = await operation();
            }
            catch
            {
                // Roll back when an operation fails.
                try
                {
                    await RollbackAsync();
                }
                catch (Exception rollbackException)
                {
                    // TODO: Log rollback failure without hiding the original exception.
                }

                throw;
            }

            await CommitAsync();

            return result;
        }
        finally
        {
            // Release transaction and connection resources in all cases.
            await DisposeTransactionResourcesAsync();
        }
    }

    private async Task BeginTransactionAsync()
    {
        if (Connection is not null || Transaction is not null)
        {
            throw new InvalidOperationException(
                "A transaction is already active.");
        }

        var connection = connectionFactory.CreateConnection();

        try
        {
            await connection.OpenAsync();

            var transaction =
                (SqlTransaction)await connection.BeginTransactionAsync();

            Connection = connection;
            Transaction = transaction;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private async Task CommitAsync()
    {
        var activeTransaction = GetActiveTransaction();
        await activeTransaction.CommitAsync();
    }

    private async Task RollbackAsync()
    {
        var activeTransaction = GetActiveTransaction();
        await activeTransaction.RollbackAsync();
    }

    private SqlTransaction GetActiveTransaction()
    {
        if (Transaction is null)
        {
            throw new InvalidOperationException(
                "No active transaction.");
        }

        if (Transaction.Connection is null)
        {
            throw new InvalidOperationException(
                "The transaction has already completed.");
        }

        return Transaction;
    }

    private async Task DisposeTransactionResourcesAsync()
    {
        try
        {
            if (Transaction is not null)
            {
                await Transaction.DisposeAsync();
            }
        }
        finally
        {
            Transaction = null;

            if (Connection is not null)
            {
                await Connection.DisposeAsync();
                Connection = null;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await DisposeTransactionResourcesAsync();
    }
}
