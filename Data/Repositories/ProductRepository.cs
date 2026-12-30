using System;
using System.Threading.Tasks;
using Dapper;
using RedisCache.Models;

namespace RedisCache.Data.Repositories;

public sealed class ProductRepository(SqlUnitOfWork unitOfWork, SqlConnectionFactory sqlConnectionFactory)
{
    public async Task<Product?> GetProductAsync(int productId)
    {
        const string sql = """
                           SELECT Id, Name, Price
                           FROM Products
                           WHERE Id = @productId
                           """;

        await using var connection = sqlConnectionFactory.CreateConnection();

        await connection.OpenAsync();
        
        return await connection.QuerySingleOrDefaultAsync<Product>(
            sql,
            new { productId },
            transaction: unitOfWork.Transaction
        );
    }

    public async Task<bool> UpdateProductAsync(Product product)
    {
        const string sql = """
                           UPDATE Products
                           SET Name = @Name,
                               Price = @Price
                           WHERE Id = @Id
                           """;

        var connection = unitOfWork.Connection
                         ?? throw new InvalidOperationException(
                             "No active database connection.");

        var affectedRows = await connection.ExecuteAsync(
            sql,
            product,
            transaction: unitOfWork.Transaction
        );

        return affectedRows > 0;
    }
}