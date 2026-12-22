using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using Notification.Service.Hubs;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Shared.Contracts.Events;

namespace Notification.Service.Messaging;

public class RabbitMqConsumerService(
    IOptions<RabbitMqOptions> options,
    IHubContext<TrackingHub> hubContext,
    ILogger<RabbitMqConsumerService> logger) : BackgroundService
{
    private readonly RabbitMqOptions _options = options.Value;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("RabbitMqConsumerService started.");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ConsumeLoopAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(
                    ex,
                    "Cannot connect to RabbitMQ at {Host}:{Port}. Retrying in 5 seconds...",
                    _options.HostName,
                    _options.Port);

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        logger.LogInformation("RabbitMqConsumerService stopped.");
    }

    private async Task ConsumeLoopAsync(CancellationToken stoppingToken)
    {
        var factory = new ConnectionFactory
        {
            HostName = _options.HostName,
            Port = _options.Port,
            UserName = _options.UserName,
            Password = _options.Password,
            RequestedConnectionTimeout = TimeSpan.FromSeconds(5)
        };

        await using var connection = await factory.CreateConnectionAsync(stoppingToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

        await channel.ExchangeDeclareAsync(
            exchange: _options.ExchangeName,
            type: ExchangeType.Topic,
            durable: true,
            autoDelete: false,
            cancellationToken: stoppingToken);

        await channel.QueueDeclareAsync(
            queue: _options.QueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: stoppingToken);

        await channel.QueueBindAsync(
            queue: _options.QueueName,
            exchange: _options.ExchangeName,
            routingKey: _options.RoutingKey,
            cancellationToken: stoppingToken);

        await channel.BasicQosAsync(
            prefetchSize: 0,
            prefetchCount: 10,
            global: false,
            cancellationToken: stoppingToken);

        logger.LogInformation(
            "Connected to RabbitMQ ({Host}:{Port}). Listening on queue '{Queue}' bound to '{Exchange}' ({RoutingKey}).",
            _options.HostName,
            _options.Port,
            _options.QueueName,
            _options.ExchangeName,
            _options.RoutingKey);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, ea) =>
        {
            var payload = Encoding.UTF8.GetString(ea.Body.ToArray());

            try
            {
                var shipmentEvent = JsonSerializer.Deserialize<ShipmentStatusChangedEvent>(payload, JsonOptions);
                if (shipmentEvent is null)
                {
                    logger.LogWarning("Received null/empty event payload. Skipping message.");
                    await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, CancellationToken.None);
                    return;
                }

                logger.LogInformation(
                    "Received event {EventId} for shipment {TrackingCode}: {PreviousStatus} -> {NewStatus} at {Location}",
                    shipmentEvent.EventId,
                    shipmentEvent.TrackingCode,
                    shipmentEvent.PreviousStatus,
                    shipmentEvent.NewStatus,
                    shipmentEvent.Location);

                var groupName = TrackingHub.GetShipmentGroupName(shipmentEvent.TrackingCode);

                await hubContext.Clients.Group(groupName)
                    .SendAsync("ReceiveShipmentUpdate", shipmentEvent, CancellationToken.None);

                await hubContext.Clients.Group(TrackingHub.AllShipmentsGroup)
                    .SendAsync("ReceiveShipmentUpdate", shipmentEvent, CancellationToken.None);

                await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, CancellationToken.None);

                logger.LogInformation(
                    "Forwarded event {EventId} ({TrackingCode}) to SignalR groups '{Group}' and '{AllGroup}'.",
                    shipmentEvent.EventId,
                    shipmentEvent.TrackingCode,
                    groupName,
                    TrackingHub.AllShipmentsGroup);
            }
            catch (JsonException ex)
            {
                logger.LogError(ex, "Invalid JSON payload received. Discarding message: {Payload}", payload);
                await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: false, CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error processing event. Requeuing message.");
                await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: true, CancellationToken.None);
            }
        };

        await channel.BasicConsumeAsync(
            queue: _options.QueueName,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        // Giữ kết nối mở; nếu RabbitMQ ngắt đột ngột thì thoát vòng lặp để tự kết nối lại
        while (!stoppingToken.IsCancellationRequested && connection.IsOpen && channel.IsOpen)
        {
            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
        }
    }
}