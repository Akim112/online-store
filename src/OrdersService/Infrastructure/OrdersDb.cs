using Npgsql;

namespace OrdersService.Infrastructure;

public sealed class OrdersDb
{
    private readonly string _connectionString;

    public OrdersDb(IConfiguration configuration)
    {
        _connectionString =
            configuration.GetConnectionString("OrdersDb")
            ?? configuration["ORDERS_DB_CONNECTION"]
            ?? throw new InvalidOperationException("Orders DB connection string is not configured (ConnectionStrings:OrdersDb or ORDERS_DB_CONNECTION).");
    }

    public async Task<NpgsqlConnection> OpenConnection(CancellationToken ct)
    {
        var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync(ct);
        return conn;
    }
}


