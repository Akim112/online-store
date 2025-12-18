namespace Shared.Messaging;

public sealed record MessageEnvelope<T>(
    Guid MessageId,
    string MessageType,
    DateTimeOffset CreatedAt,
    T Payload,
    string? CorrelationId = null
);


