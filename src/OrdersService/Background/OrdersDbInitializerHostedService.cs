using Dapper;
using OrdersService.Infrastructure;

namespace OrdersService.Background;

public sealed class OrdersDbInitializerHostedService : BackgroundService
{
    private readonly OrdersDb _db;
    private readonly ILogger<OrdersDbInitializerHostedService> _logger;

    public OrdersDbInitializerHostedService(OrdersDb db, ILogger<OrdersDbInitializerHostedService> logger)
    {
        _db = db;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        for (var attempt = 1; attempt <= 30 && !stoppingToken.IsCancellationRequested; attempt++)
        {
            try
            {
                await using var conn = await _db.OpenConnection(stoppingToken);
                await conn.ExecuteAsync(
                    """
                    CREATE TABLE IF NOT EXISTS orders (
                        id uuid PRIMARY KEY,
                        user_id text NOT NULL,
                        amount_cents bigint NOT NULL,
                        description text NULL,
                        status text NOT NULL,
                        created_at timestamptz NOT NULL
                    );

                    CREATE INDEX IF NOT EXISTS ix_orders_user_created ON orders(user_id, created_at DESC);

                    CREATE TABLE IF NOT EXISTS outbox_messages (
                        id uuid PRIMARY KEY,
                        message_type text NOT NULL,
                        payload jsonb NOT NULL,
                        created_at timestamptz NOT NULL,
                        published_at timestamptz NULL,
                        attempts int NOT NULL DEFAULT 0,
                        last_error text NULL
                    );

                    CREATE INDEX IF NOT EXISTS ix_outbox_unpublished ON outbox_messages(created_at)
                        WHERE published_at IS NULL;
                    """);

                _logger.LogInformation("Orders DB schema ensured.");
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Orders DB init attempt {Attempt} failed. Retrying...", attempt);
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
        }

        _logger.LogError("Orders DB init failed after multiple attempts.");
    }
}


