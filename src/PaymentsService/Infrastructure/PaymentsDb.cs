using Npgsql;

namespace PaymentsService.Infrastructure;

public sealed class PaymentsDb
{
    private readonly string _connectionString;

    public PaymentsDb(IConfiguration configuration)
    {
        _connectionString =
            configuration.GetConnectionString("PaymentsDb")
            ?? configuration["PAYMENTS_DB_CONNECTION"]
            ?? throw new InvalidOperationException("Payments DB connection string is not configured (ConnectionStrings:PaymentsDb or PAYMENTS_DB_CONNECTION).");
    }

    public async Task<NpgsqlConnection> OpenConnection(CancellationToken ct)
    {
        var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync(ct);
        return conn;
    }
}


