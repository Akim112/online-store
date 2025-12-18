using Dapper;
using Microsoft.OpenApi.Models;
using PaymentsService.Background;
using PaymentsService.Infrastructure;
using PaymentsService.OpenApi;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "Payments Service", Version = "v1" });
    c.OperationFilter<UserIdHeaderOperationFilter>();
});

builder.Services.AddSingleton<PaymentsDb>();
builder.Services.AddSingleton<RabbitMqConnection>();
builder.Services.AddSingleton<RabbitMqTopologyBootstrapper>();

builder.Services.AddHostedService<PaymentsDbInitializerHostedService>();
builder.Services.AddHostedService<RabbitMqBootstrapHostedService>();
builder.Services.AddHostedService<PaymentRequestsConsumerHostedService>();
builder.Services.AddHostedService<PaymentsOutboxPublisherHostedService>();

var app = builder.Build();

app.UseSwagger();
app.UseSwaggerUI();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.MapPost("/api/payments/account", async (HttpContext ctx, PaymentsDb db) =>
{
    var userId = UserId.From(ctx);
    if (userId is null) return Results.BadRequest(new { error = "Missing X-User-Id header." });

    await using var conn = await db.OpenConnection(default);
    await conn.ExecuteAsync(
        """
        INSERT INTO accounts(user_id, balance_cents)
        VALUES (@UserId, 0)
        ON CONFLICT (user_id) DO NOTHING
        """,
        new { UserId = userId });

    var balanceCents = await conn.ExecuteScalarAsync<long>(
        "SELECT balance_cents FROM accounts WHERE user_id = @UserId",
        new { UserId = userId });

    return Results.Ok(new BalanceResponse(Shared.Money.CentsToRub(balanceCents)));
})
.WithName("CreateAccount")
;

app.MapPost("/api/payments/account/topup", async (TopUpRequest req, HttpContext ctx, PaymentsDb db) =>
{
    var userId = UserId.From(ctx);
    if (userId is null) return Results.BadRequest(new { error = "Missing X-User-Id header." });
    if (req.AmountRub <= 0) return Results.BadRequest(new { error = "AmountRub must be > 0." });

    var amountCents = Shared.Money.RubToCents(req.AmountRub);

    await using var conn = await db.OpenConnection(default);
    var newBalance = await conn.ExecuteScalarAsync<long?>(
        """
        UPDATE accounts
        SET balance_cents = balance_cents + @Delta
        WHERE user_id = @UserId
        RETURNING balance_cents
        """,
        new { Delta = amountCents, UserId = userId });

    if (newBalance is null) return Results.NotFound(new { error = "Account not found. Create account first." });

    return Results.Ok(new BalanceResponse(Shared.Money.CentsToRub(newBalance.Value)));
})
.WithName("TopUp")
;

app.MapGet("/api/payments/account/balance", async (HttpContext ctx, PaymentsDb db) =>
{
    var userId = UserId.From(ctx);
    if (userId is null) return Results.BadRequest(new { error = "Missing X-User-Id header." });

    await using var conn = await db.OpenConnection(default);
    var balanceCents = await conn.ExecuteScalarAsync<long?>(
        "SELECT balance_cents FROM accounts WHERE user_id = @UserId",
        new { UserId = userId });

    if (balanceCents is null) return Results.NotFound(new { error = "Account not found. Create account first." });

    return Results.Ok(new BalanceResponse(Shared.Money.CentsToRub(balanceCents.Value)));
})
.WithName("GetBalance")
;

app.Run();

internal sealed record TopUpRequest(decimal AmountRub);
internal sealed record BalanceResponse(decimal BalanceRub);
