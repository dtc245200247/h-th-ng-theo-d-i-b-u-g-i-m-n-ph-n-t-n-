using Shared.Contracts.Enums;

namespace Shared.Contracts.DTOs;

// Request cho POST /shipments
public record CreateShipmentRequest(
    string SenderName,
    string SenderAddress,
    string ReceiverName,
    string ReceiverAddress,
    string InitialLocation,
    string? Note
);

// Request cho POST /shipments/{trackingCode}/events
public record AddShipmentEventRequest(
    ShipmentStatus Status,
    string Location,
    string? Description
);

// Response cho GET /shipments/{trackingCode} và sau khi tạo/cập nhật
public record ShipmentResponse(
    string TrackingCode,
    string SenderName,
    string SenderAddress,
    string ReceiverName,
    string ReceiverAddress,
    string CurrentLocation,
    ShipmentStatus CurrentStatus,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt
);

// Từng mốc lịch sử hành trình
public record ShipmentHistoryItemResponse(
    Guid Id,
    string TrackingCode,
    ShipmentStatus Status,
    string Location,
    string Description,
    DateTimeOffset Timestamp
);

// Response cho GET /shipments/{trackingCode}/history
public record ShipmentHistoryResponse(
    string TrackingCode,
    string SenderName,
    string ReceiverName,
    ShipmentStatus CurrentStatus,
    string CurrentLocation,
    List<ShipmentHistoryItemResponse> History
);