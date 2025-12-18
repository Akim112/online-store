using System.Text;
using Dapper;
using OrdersService.Infrastructure;
using RabbitMQ.Client;
using Shared.Messaging;

namespace OrdersService.Background;

public sealed class OrdersOutboxPublisherHostedService : BackgroundService
{
    private readonly OrdersDb _db;
    private readonly RabbitMqConnection _mq;
    private readonly RabbitMqTopologyBootstrapper _topology;
    private readonly ILogger<OrdersOutboxPublisherHostedService> _logger;

    public OrdersOutboxPublisherHostedService(
        OrdersDb db,
        RabbitMqConnection mq,
        RabbitMqTopologyBootstrapper topology,
        ILogger<OrdersOutboxPublisherHostedService> logger)
    {
        _db = db;
        _mq = mq;
        _topology = topology;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);

        var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await PublishBatch(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Outbox publisher loop error.");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task PublishBatch(CancellationToken ct)
    {
        await using var conn = await _db.OpenConnection(ct);

        var batch = (await conn.QueryAsync<OutboxRow>(
            """
            SELECT id AS Id, message_type AS MessageType, payload::text AS PayloadJson, attempts AS Attempts
            FROM outbox_messages
            WHERE published_at IS NULL AND attempts < 50
            ORDER BY created_at
            LIMIT 50
            """)).ToList();

        if (batch.Count == 0) return;

        using var ch = _mq.CreateChannel();
        _topology.EnsureDeclared(ch);

        foreach (var msg in batch)
        {
            try
            {
                var props = ch.CreateBasicProperties();
                props.Persistent = true;
                props.ContentType = "application/json";
                props.Type = msg.MessageType;
                props.MessageId = msg.Id.ToString();

                var body = Encoding.UTF8.GetBytes(msg.PayloadJson);
                ch.BasicPublish(exchange: "", routingKey: Topology.PaymentRequestsQueue, basicProperties: props, body: body);
                ch.WaitForConfirmsOrDie(TimeSpan.FromSeconds(5));

                await conn.ExecuteAsync(
                    """
                    UPDATE outbox_messages
                    SET published_at = @Now
                    WHERE id = @Id AND published_at IS NULL
                    """,
                    new { Now = DateTimeOffset.UtcNow, Id = msg.Id });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to publish outbox message {MessageId}", msg.Id);
                await conn.ExecuteAsync(
                    """
                    UPDATE outbox_messages
                    SET attempts = attempts + 1,
                        last_error = @Err
                    WHERE id = @Id
                    """,
                    new { Id = msg.Id, Err = ex.Message });
            }
        }
    }

    private sealed record OutboxRow(Guid Id, string MessageType, string PayloadJson, int Attempts);
}


