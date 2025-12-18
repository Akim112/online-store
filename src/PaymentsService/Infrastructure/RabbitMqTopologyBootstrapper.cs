using RabbitMQ.Client;
using Shared.Messaging;

namespace PaymentsService.Infrastructure;

public sealed class RabbitMqTopologyBootstrapper
{
    public void EnsureDeclared(IModel ch)
    {
        ch.QueueDeclare(queue: Topology.PaymentRequestsQueue, durable: true, exclusive: false, autoDelete: false, arguments: null);
        ch.QueueDeclare(queue: Topology.PaymentResultsQueue, durable: true, exclusive: false, autoDelete: false, arguments: null);
    }
}


