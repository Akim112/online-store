using System.Text;
using System.Text.Json;
using Dapper;
using OrdersService.Infrastructure;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Shared.Messaging;

namespace OrdersService.Background;

public sealed class PaymentResultsConsumerHostedService : BackgroundService
{
    private readonly OrdersDb _db;
    private readonly RabbitMqConnection _mq;
    private readonly RabbitMqTopologyBootstrapper _topology;
    private readonly ILogger<PaymentResultsConsumerHostedService> _logger;

    public PaymentResultsConsumerHostedService(
        OrdersDb db,
        RabbitMqConnection mq,
        RabbitMqTopologyBootstrapper topology,
        ILogger<PaymentResultsConsumerHostedService> logger)
    {
        _db = db;
        _mq = mq;
        _topology = topology;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        IModel? ch = null;
        for (int i = 0; i < 30; i++)
        {
            try
            {
                ch = _mq.CreateChannel();
                _topology.EnsureDeclared(ch);
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to connect to RabbitMQ, retry {Attempt}/30", i + 1);
                ch?.Dispose();
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
        }

        if (ch is null)
        {
            _logger.LogError("Failed to connect to RabbitMQ after 30 attempts");
            return;
        }

        ch.BasicQos(prefetchSize: 0, prefetchCount: 20, global: false);

        var consumer = new AsyncEventingBasicConsumer(ch);
        consumer.Received += async (_, ea) =>
        {
            try
            {
                var json = Encoding.UTF8.GetString(ea.Body.ToArray());
                var envelope = JsonSerializer.Deserialize<MessageEnvelope<PaymentResultV1>>(json, MessagingJson.Options);
                if (envelope is null)
                {
                    ch.BasicAck(ea.DeliveryTag, multiple: false);
                    return;
                }

                var status = envelope.Payload.Status == PaymentStatusV1.Succeeded
                    ? OrderStatuses.Finished
                    : OrderStatuses.Cancelled;

                await using var conn = await _db.OpenConnection(stoppingToken);
                await conn.ExecuteAsync(
                    """
                    UPDATE orders
                    SET status = @Status
                    WHERE id = @OrderId AND status = @NewStatus
                    """,
                    new { Status = status, OrderId = envelope.Payload.OrderId, NewStatus = OrderStatuses.New });

                ch.BasicAck(ea.DeliveryTag, multiple: false);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to handle payment result message. Will requeue.");
                ch.BasicNack(ea.DeliveryTag, multiple: false, requeue: true);
            }
        };

        ch.BasicConsume(queue: Topology.PaymentResultsQueue, autoAck: false, consumer: consumer);

        stoppingToken.Register(() =>
        {
            try { ch.Close(); }
            catch { /* ignore */ }
            ch.Dispose();
        });

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }
}


