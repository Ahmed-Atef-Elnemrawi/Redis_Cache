using System;
using System.Threading.Tasks;

namespace RedisCache.Data.Abstractions;

public interface IUnitOfWork
{
    Task<TResult> ExecuteTransactionAsync<TResult>(
        Func<Task<TResult>> operation);
}