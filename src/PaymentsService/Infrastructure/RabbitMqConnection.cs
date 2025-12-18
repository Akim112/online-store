using RabbitMQ.Client;

namespace PaymentsService.Infrastructure;

public sealed class RabbitMqConnection : IDisposable
{
    private readonly ILogger<RabbitMqConnection> _logger;
    private readonly ConnectionFactory _factory;
    private IConnection? _connection;
    private readonly object _lock = new();

    public RabbitMqConnection(IConfiguration configuration, ILogger<RabbitMqConnection> logger)
    {
        _logger = logger;

        var section = configuration.GetSection("RabbitMq");
        var host = section["Host"] ?? configuration["RABBITMQ_HOST"] ?? "rabbitmq";
        var port = int.TryParse(section["Port"] ?? configuration["RABBITMQ_PORT"], out var p) ? p : 5672;
        var user = section["Username"] ?? configuration["RABBITMQ_USERNAME"] ?? "guest";
        var pass = section["Password"] ?? configuration["RABBITMQ_PASSWORD"] ?? "guest";
        var vhost = section["VirtualHost"] ?? configuration["RABBITMQ_VHOST"] ?? "/";

        _factory = new ConnectionFactory
        {
            HostName = host,
            Port = port,
            UserName = user,
            Password = pass,
            VirtualHost = vhost,
            DispatchConsumersAsync = true,
            AutomaticRecoveryEnabled = true,
            TopologyRecoveryEnabled = true,
            NetworkRecoveryInterval = TimeSpan.FromSeconds(5)
        };
    }

    public IConnection GetConnection()
    {
        lock (_lock)
        {
            if (_connection is { IsOpen: true }) return _connection;

            _connection?.Dispose();
            _connection = _factory.CreateConnection("payments-service");
            _logger.LogInformation("RabbitMQ connection established.");
            return _connection;
        }
    }

    public IModel CreateChannel()
    {
        var conn = GetConnection();
        var ch = conn.CreateModel();
        ch.ConfirmSelect();
        return ch;
    }

    public void Dispose()
    {
        try { _connection?.Dispose(); }
        catch { /* ignore */ }
    }
}


