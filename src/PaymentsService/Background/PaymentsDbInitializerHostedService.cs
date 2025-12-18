using Dapper;
using PaymentsService.Infrastructure;

namespace PaymentsService.Background;

public sealed class PaymentsDbInitializerHostedService : BackgroundService
{
    private readonly PaymentsDb _db;
    private readonly ILogger<PaymentsDbInitializerHostedService> _logger;

    public PaymentsDbInitializerHostedService(PaymentsDb db, ILogger<PaymentsDbInitializerHostedService> logger)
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
                    CREATE TABLE IF NOT EXISTS accounts (
                        user_id text PRIMARY KEY,
                        balance_cents bigint NOT NULL
                    );

                    CREATE TABLE IF NOT EXISTS inbox_messages (
                        message_id uuid PRIMARY KEY,
                        received_at timestamptz NOT NULL
                    );

                    CREATE TABLE IF NOT EXISTS processed_orders (
                        order_id uuid PRIMARY KEY,
                        processed_at timestamptz NOT NULL
                    );

                    CREATE TABLE IF NOT EXISTS payment_results (
                        order_id uuid PRIMARY KEY,
                        user_id text NOT NULL,
                        amount_cents bigint NOT NULL,
                        status text NOT NULL,
                        reason text NULL,
                        created_at timestamptz NOT NULL
                    );

                    CREATE TABLE IF NOT EXISTS outbox_messages (
                        id uuid PRIMARY KEY,
                        dedup_key text UNIQUE NOT NULL,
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

                _logger.LogInformation("Payments DB schema ensured.");
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Payments DB init attempt {Attempt} failed. Retrying...", attempt);
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
        }

        _logger.LogError("Payments DB init failed after multiple attempts.");
    }
}


