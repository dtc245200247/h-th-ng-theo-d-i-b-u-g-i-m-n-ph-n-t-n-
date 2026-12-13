using Shared.Contracts.Enums;

namespace Shared.Contracts.Events;

public record ShipmentStatusChangedEvent(
    Guid EventId,
    string TrackingCode,
    ShipmentStatus? PreviousStatus,
    ShipmentStatus NewStatus,
    string Location,
    string Description,
    DateTimeOffset Timestamp
);