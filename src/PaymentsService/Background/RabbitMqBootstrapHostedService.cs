using PaymentsService.Infrastructure;

namespace PaymentsService.Background;

public sealed class RabbitMqBootstrapHostedService : BackgroundService
{
    private readonly RabbitMqConnection _mq;
    private readonly RabbitMqTopologyBootstrapper _topology;
    private readonly ILogger<RabbitMqBootstrapHostedService> _logger;

    public RabbitMqBootstrapHostedService(
        RabbitMqConnection mq,
        RabbitMqTopologyBootstrapper topology,
        ILogger<RabbitMqBootstrapHostedService> logger)
    {
        _mq = mq;
        _topology = topology;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        for (var attempt = 1; attempt <= 30 && !stoppingToken.IsCancellationRequested; attempt++)
        {
            try
            {
                using var ch = _mq.CreateChannel();
                _topology.EnsureDeclared(ch);
                _logger.LogInformation("RabbitMQ topology ensured.");
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "RabbitMQ init attempt {Attempt} failed. Retrying...", attempt);
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
        }

        _logger.LogError("RabbitMQ init failed after multiple attempts.");
    }
}


