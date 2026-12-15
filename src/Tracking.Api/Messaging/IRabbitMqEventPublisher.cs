using Shared.Contracts.Events;

namespace Tracking.Api.Messaging;

public interface IRabbitMqEventPublisher
{
    Task PublishStatusChangedAsync(ShipmentStatusChangedEvent @event, CancellationToken cancellationToken = default);
}