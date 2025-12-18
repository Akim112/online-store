using System.Text;
using System.Text.Json;
using Dapper;
using PaymentsService.Infrastructure;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Shared.Messaging;

namespace PaymentsService.Background;

public sealed class PaymentRequestsConsumerHostedService : BackgroundService
{
    private readonly PaymentsDb _db;
    private readonly RabbitMqConnection _mq;
    private readonly RabbitMqTopologyBootstrapper _topology;
    private readonly ILogger<PaymentRequestsConsumerHostedService> _logger;

    public PaymentRequestsConsumerHostedService(
        PaymentsDb db,
        RabbitMqConnection mq,
        RabbitMqTopologyBootstrapper topology,
        ILogger<PaymentRequestsConsumerHostedService> logger)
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
                var envelope = JsonSerializer.Deserialize<MessageEnvelope<PaymentRequestedV1>>(json, MessagingJson.Options);
                if (envelope is null)
                {
                    ch.BasicAck(ea.DeliveryTag, multiple: false);
                    return;
                }

                await HandlePaymentRequested(envelope, stoppingToken);
                ch.BasicAck(ea.DeliveryTag, multiple: false);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to handle payment request message. Will requeue.");
                ch.BasicNack(ea.DeliveryTag, multiple: false, requeue: true);
            }
        };

        ch.BasicConsume(queue: Topology.PaymentRequestsQueue, autoAck: false, consumer: consumer);

        stoppingToken.Register(() =>
        {
            try { ch.Close(); }
            catch { /* ignore */ }
            ch.Dispose();
        });

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    private async Task HandlePaymentRequested(MessageEnvelope<PaymentRequestedV1> envelope, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var req = envelope.Payload;

        await using var conn = await _db.OpenConnection(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        var insertedInbox = await conn.ExecuteAsync(
            """
            INSERT INTO inbox_messages(message_id, received_at)
            VALUES (@Id, @Now)
            ON CONFLICT (message_id) DO NOTHING
            """,
            new { Id = envelope.MessageId, Now = now },
            transaction: tx);

        if (insertedInbox == 0)
        {
            await tx.CommitAsync(ct);
            return;
        }

        var insertedOrder = await conn.ExecuteAsync(
            """
            INSERT INTO processed_orders(order_id, processed_at)
            VALUES (@OrderId, @Now)
            ON CONFLICT (order_id) DO NOTHING
            """,
            new { OrderId = req.OrderId, Now = now },
            transaction: tx);

        if (insertedOrder == 0)
        {
            await tx.CommitAsync(ct);
            return;
        }

        var newBalance = await conn.ExecuteScalarAsync<long?>(
            """
            UPDATE accounts
            SET balance_cents = balance_cents - @Amount
            WHERE user_id = @UserId AND balance_cents >= @Amount
            RETURNING balance_cents
            """,
            new { Amount = req.AmountCents, UserId = req.UserId },
            transaction: tx);

        var status = PaymentStatusV1.Succeeded;
        string? reason = null;

        if (newBalance is null)
        {
            var balanceOrNull = await conn.ExecuteScalarAsync<long?>(
                "SELECT balance_cents FROM accounts WHERE user_id = @UserId",
                new { UserId = req.UserId },
                transaction: tx);

            status = PaymentStatusV1.Failed;
            reason = balanceOrNull is null ? "AccountNotFound" : "InsufficientFunds";
        }

        var statusStr = status == PaymentStatusV1.Succeeded ? "SUCCEEDED" : "FAILED";

        await conn.ExecuteAsync(
            """
            INSERT INTO payment_results(order_id, user_id, amount_cents, status, reason, created_at)
            VALUES (@OrderId, @UserId, @Amount, @Status, @Reason, @Now)
            ON CONFLICT (order_id) DO NOTHING
            """,
            new
            {
                OrderId = req.OrderId,
                UserId = req.UserId,
                Amount = req.AmountCents,
                Status = statusStr,
                Reason = reason,
                Now = now
            },
            transaction: tx);

        var resultEnvelope = new MessageEnvelope<PaymentResultV1>(
            MessageId: Guid.NewGuid(),
            MessageType: MessageTypes.PaymentResult,
            CreatedAt: now,
            Payload: new PaymentResultV1(req.OrderId, req.UserId, req.AmountCents, status, reason),
            CorrelationId: req.OrderId.ToString()
        );

        var payloadJson = JsonSerializer.Serialize(resultEnvelope, MessagingJson.Options);
        var outboxId = resultEnvelope.MessageId;
        var dedupKey = $"payment-result:{req.OrderId}";

        await conn.ExecuteAsync(
            """
            INSERT INTO outbox_messages(id, dedup_key, message_type, payload, created_at)
            VALUES (@Id, @Dedup, @Type, @Payload::jsonb, @Now)
            ON CONFLICT (dedup_key) DO NOTHING
            """,
            new { Id = outboxId, Dedup = dedupKey, Type = MessageTypes.PaymentResult, Payload = payloadJson, Now = now },
            transaction: tx);

        await tx.CommitAsync(ct);
    }
}


