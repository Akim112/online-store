using Dapper;
using Microsoft.OpenApi.Models;
using OrdersService.Background;
using OrdersService.Infrastructure;
using OrdersService.OpenApi;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "Orders Service", Version = "v1" });
    c.OperationFilter<UserIdHeaderOperationFilter>();
});

builder.Services.AddSingleton<OrdersDb>();
builder.Services.AddSingleton<RabbitMqConnection>();
builder.Services.AddSingleton<RabbitMqTopologyBootstrapper>();

builder.Services.AddHostedService<OrdersDbInitializerHostedService>();
builder.Services.AddHostedService<RabbitMqBootstrapHostedService>();
builder.Services.AddHostedService<OrdersOutboxPublisherHostedService>();
builder.Services.AddHostedService<PaymentResultsConsumerHostedService>();

var app = builder.Build();

app.UseSwagger();
app.UseSwaggerUI();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.MapPost("/api/orders", async (CreateOrderRequest req, HttpContext ctx, OrdersDb db) =>
{
    var userId = UserId.From(ctx);
    if (userId is null) return Results.BadRequest(new { error = "Missing X-User-Id header." });

    if (req.AmountRub <= 0) return Results.BadRequest(new { error = "AmountRub must be > 0." });

    var amountCents = Shared.Money.RubToCents(req.AmountRub);
    var orderId = Guid.NewGuid();
    var now = DateTimeOffset.UtcNow;

    await using var conn = await db.OpenConnection(default);
    await using var tx = await conn.BeginTransactionAsync();

    await conn.ExecuteAsync(
        """
        INSERT INTO orders(id, user_id, amount_cents, description, status, created_at)
        VALUES (@Id, @UserId, @AmountCents, @Description, @Status, @CreatedAt)
        """,
        new
        {
            Id = orderId,
            UserId = userId,
            AmountCents = amountCents,
            Description = req.Description,
            Status = OrderStatuses.New,
            CreatedAt = now
        },
        transaction: tx);

    var messageId = Guid.NewGuid();
    var envelope = new Shared.Messaging.MessageEnvelope<Shared.Messaging.PaymentRequestedV1>(
        MessageId: messageId,
        MessageType: Shared.Messaging.MessageTypes.PaymentRequested,
        CreatedAt: now,
        Payload: new Shared.Messaging.PaymentRequestedV1(orderId, userId, amountCents),
        CorrelationId: orderId.ToString()
    );

    var payloadJson = System.Text.Json.JsonSerializer.Serialize(envelope, Shared.Messaging.MessagingJson.Options);

    await conn.ExecuteAsync(
        """
        INSERT INTO outbox_messages(id, message_type, payload, created_at)
        VALUES (@Id, @MessageType, @Payload::jsonb, @CreatedAt)
        """,
        new { Id = messageId, MessageType = Shared.Messaging.MessageTypes.PaymentRequested, Payload = payloadJson, CreatedAt = now },
        transaction: tx);

    await tx.CommitAsync();

    return Results.Created($"/api/orders/{orderId}", new OrderResponse(orderId, Shared.Money.CentsToRub(amountCents), req.Description, OrderStatuses.New, now));
})
.WithName("CreateOrder")
;

app.MapGet("/api/orders", async (HttpContext ctx, OrdersDb db) =>
{
    var userId = UserId.From(ctx);
    if (userId is null) return Results.BadRequest(new { error = "Missing X-User-Id header." });

    await using var conn = await db.OpenConnection(default);
    var rows = await conn.QueryAsync(
        """
        SELECT id, amount_cents, description, status, created_at
        FROM orders
        WHERE user_id = @UserId
        ORDER BY created_at DESC
        """,
        new { UserId = userId });

    var result = rows.Select(r => new OrderResponse(
        (Guid)r.id,
        Shared.Money.CentsToRub((long)r.amount_cents),
        (string?)r.description,
        (string)r.status,
        (DateTimeOffset)r.created_at));
    return Results.Ok(result);
})
.WithName("ListOrders")
;

app.MapGet("/api/orders/{id:guid}", async (Guid id, HttpContext ctx, OrdersDb db) =>
{
    var userId = UserId.From(ctx);
    if (userId is null) return Results.BadRequest(new { error = "Missing X-User-Id header." });

    await using var conn = await db.OpenConnection(default);
    var row = await conn.QuerySingleOrDefaultAsync(
        """
        SELECT id, amount_cents, description, status, created_at
        FROM orders
        WHERE id = @Id AND user_id = @UserId
        """,
        new { Id = id, UserId = userId });

    if (row is null) return Results.NotFound(new { error = "Order not found." });

    return Results.Ok(new OrderResponse(
        (Guid)row.id,
        Shared.Money.CentsToRub((long)row.amount_cents),
        (string?)row.description,
        (string)row.status,
        (DateTimeOffset)row.created_at));
})
.WithName("GetOrder")
;

app.Run();

internal sealed record CreateOrderRequest(decimal AmountRub, string? Description);
internal sealed record OrderResponse(Guid Id, decimal AmountRub, string? Description, string Status, DateTimeOffset CreatedAt);
