using Microsoft.AspNetCore.SignalR;

namespace Notification.Service.Hubs;

public class TrackingHub(ILogger<TrackingHub> logger) : Hub
{
    public override async Task OnConnectedAsync()
    {
        logger.LogInformation("Client connected: {ConnectionId}", Context.ConnectionId);
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        logger.LogInformation(
            exception,
            "Client disconnected: {ConnectionId}",
            Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }

    // Khách hàng đăng ký theo dõi một mã bưu gửi cụ thể
    public async Task SubscribeToShipment(string trackingCode)
    {
        if (string.IsNullOrWhiteSpace(trackingCode))
        {
            return;
        }

        var normalizedCode = trackingCode.Trim().ToUpperInvariant();
        var groupName = GetShipmentGroupName(normalizedCode);
        await Groups.AddToGroupAsync(Context.ConnectionId, groupName);

        logger.LogInformation(
            "Client {ConnectionId} subscribed to shipment {TrackingCode}",
            Context.ConnectionId,
            normalizedCode);
    }

    public async Task UnsubscribeFromShipment(string trackingCode)
    {
        if (string.IsNullOrWhiteSpace(trackingCode))
        {
            return;
        }

        var normalizedCode = trackingCode.Trim().ToUpperInvariant();
        var groupName = GetShipmentGroupName(normalizedCode);
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, groupName);

        logger.LogInformation(
            "Client {ConnectionId} unsubscribed from shipment {TrackingCode}",
            Context.ConnectionId,
            normalizedCode);
    }

    // Chế độ theo dõi toàn bộ sự kiện bưu gửi (thuận tiện khi trình bày demo)
    public async Task SubscribeAll()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, AllShipmentsGroup);
        logger.LogInformation("Client {ConnectionId} subscribed to ALL shipments", Context.ConnectionId);
    }

    public async Task UnsubscribeAll()
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, AllShipmentsGroup);
        logger.LogInformation("Client {ConnectionId} unsubscribed from ALL shipments", Context.ConnectionId);
    }

    public const string AllShipmentsGroup = "all-shipments";

    public static string GetShipmentGroupName(string trackingCode) =>
        $"tracking:{trackingCode.Trim().ToUpperInvariant()}";
}