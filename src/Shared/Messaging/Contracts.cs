namespace Shared.Messaging;

public static class MessageTypes
{
    public const string PaymentRequested = "payment.requested.v1";
    public const string PaymentResult = "payment.result.v1";
}

public sealed record PaymentRequestedV1(
    Guid OrderId,
    string UserId,
    long AmountCents
);

public enum PaymentStatusV1
{
    Succeeded = 1,
    Failed = 2
}

public sealed record PaymentResultV1(
    Guid OrderId,
    string UserId,
    long AmountCents,
    PaymentStatusV1 Status,
    string? Reason = null
);


