using Shared.Contracts.Enums;

namespace Tracking.Api.Entities;

public class ShipmentHistory
{
    public Guid Id { get; set; }
    public Guid ShipmentId { get; set; }
    public Shipment Shipment { get; set; } = null!;

    public string TrackingCode { get; set; } = string.Empty;
    public ShipmentStatus? PreviousStatus { get; set; }
    public ShipmentStatus Status { get; set; }
    public string Location { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public DateTimeOffset Timestamp { get; set; }

    // Dùng để đánh dấu sự kiện đã gửi thành công sang RabbitMQ hay chưa (phục vụ tự động gửi lại khi RabbitMQ phục hồi)
    public bool IsPublished { get; set; }
}