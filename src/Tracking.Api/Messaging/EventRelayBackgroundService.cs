using Microsoft.EntityFrameworkCore;
using Shared.Contracts.Events;
using Tracking.Api.Data;

namespace Tracking.Api.Messaging;

public class EventRelayBackgroundService(
    IServiceScopeFactory scopeFactory,
    IRabbitMqEventPublisher publisher,
    ILogger<EventRelayBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("EventRelayBackgroundService started.");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RelayPendingEventsAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not relay pending events to RabbitMQ. Retrying in 5 seconds...");
            }

            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        }
    }

    private async Task RelayPendingEventsAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TrackingDbContext>();

        var pendingItems = await db.ShipmentHistories
            .Where(h => !h.IsPublished)
            .OrderBy(h => h.Timestamp)
            .Take(20)
            .ToListAsync(cancellationToken);

        if (pendingItems.Count == 0)
        {
            return;
        }

        foreach (var item in pendingItems)
        {
            var integrationEvent = new ShipmentStatusChangedEvent(
                EventId: item.Id,
                TrackingCode: item.TrackingCode,
                PreviousStatus: item.PreviousStatus,
                NewStatus: item.Status,
                Location: item.Location,
                Description: item.Description,
                Timestamp: item.Timestamp);

            await publisher.PublishStatusChangedAsync(integrationEvent, cancellationToken);
            item.IsPublished = true;
            await db.SaveChangesAsync(cancellationToken);
        }

        logger.LogInformation("Relayed {Count} pending shipment events to RabbitMQ.", pendingItems.Count);
    }
}