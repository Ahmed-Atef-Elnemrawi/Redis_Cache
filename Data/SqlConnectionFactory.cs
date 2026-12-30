using System;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

namespace RedisCache.Data;

public sealed class SqlConnectionFactory(IConfiguration configuration)
{
  public SqlConnection CreateConnection()
  {
    var connectionString = configuration.GetConnectionString("DefaultConnection")
                           ?? throw new InvalidOperationException("SQL connection string is missing.");
    
    return new SqlConnection(connectionString);
  }
}