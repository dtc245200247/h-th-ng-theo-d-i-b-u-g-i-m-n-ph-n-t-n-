using Microsoft.EntityFrameworkCore;
using Shared.Contracts.DTOs;
using Shared.Contracts.Enums;
using Shared.Contracts.Events;
using Tracking.Api.Data;
using Tracking.Api.Entities;
using Tracking.Api.Messaging;

namespace Tracking.Api.Endpoints;

public static class ShipmentEndpoints
{
    public static IEndpointRouteBuilder MapShipmentEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/shipments").WithTags("Shipments");

        // 1. POST /shipments - Tạo bưu gửi mới và sinh mã theo dõi
        group.MapPost("/", async (
            CreateShipmentRequest request,
            TrackingDbContext db,
            IRabbitMqEventPublisher publisher,
            ILoggerFactory loggerFactory,
            CancellationToken ct) =>
        {
            var logger = loggerFactory.CreateLogger("ShipmentEndpoints");

            if (string.IsNullOrWhiteSpace(request.SenderName) ||
                string.IsNullOrWhiteSpace(request.ReceiverName) ||
                string.IsNullOrWhiteSpace(request.InitialLocation))
            {
                return Results.BadRequest(new { error = "SenderName, ReceiverName và InitialLocation là bắt buộc." });
            }

            var now = DateTimeOffset.UtcNow;
            var trackingCode = GenerateTrackingCode();

            var shipment = new Shipment
            {
                Id = Guid.NewGuid(),
                TrackingCode = trackingCode,
                SenderName = request.SenderName.Trim(),
                SenderAddress = request.SenderAddress?.Trim() ?? string.Empty,
                ReceiverName = request.ReceiverName.Trim(),
                ReceiverAddress = request.ReceiverAddress?.Trim() ?? string.Empty,
                CurrentLocation = request.InitialLocation.Trim(),
                CurrentStatus = ShipmentStatus.Created,
                CreatedAt = now,
                UpdatedAt = now
            };

            var initialHistory = new ShipmentHistory
            {
                Id = Guid.NewGuid(),
                ShipmentId = shipment.Id,
                TrackingCode = trackingCode,
                PreviousStatus = null,
                Status = ShipmentStatus.Created,
                Location = shipment.CurrentLocation,
                Description = string.IsNullOrWhiteSpace(request.Note)
                    ? "Bưu gửi đã được tạo và tiếp nhận."
                    : request.Note.Trim(),
                Timestamp = now,
                IsPublished = false
            };

            db.Shipments.Add(shipment);
            db.ShipmentHistories.Add(initialHistory);
            await db.SaveChangesAsync(ct);

            logger.LogInformation("Created shipment {TrackingCode} at {Location}", trackingCode, shipment.CurrentLocation);

            await TryPublishEventAsync(initialHistory, db, publisher, logger, ct);

            return Results.Created($"/shipments/{trackingCode}", MapToResponse(shipment));
        });

        // 2. GET /shipments/{trackingCode} - Tra cứu trạng thái hiện tại theo mã bưu gửi
        group.MapGet("/{trackingCode}", async (
            string trackingCode,
            TrackingDbContext db,
            CancellationToken ct) =>
        {
            var normalizedCode = trackingCode.Trim().ToUpperInvariant();
            var shipment = await db.Shipments
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.TrackingCode == normalizedCode, ct);

            return shipment is null
                ? Results.NotFound(new { error = $"Không tìm thấy bưu gửi với mã '{normalizedCode}'." })
                : Results.Ok(MapToResponse(shipment));
        });

        // 3. POST /shipments/{trackingCode}/events - Cập nhật vị trí hoặc trạng thái tại điểm xử lý
        group.MapPost("/{trackingCode}/events", async (
            string trackingCode,
            AddShipmentEventRequest request,
            TrackingDbContext db,
            IRabbitMqEventPublisher publisher,
            ILoggerFactory loggerFactory,
            CancellationToken ct) =>
        {
            var logger = loggerFactory.CreateLogger("ShipmentEndpoints");
            var normalizedCode = trackingCode.Trim().ToUpperInvariant();

            if (string.IsNullOrWhiteSpace(request.Location))
            {
                return Results.BadRequest(new { error = "Location là bắt buộc." });
            }

            var shipment = await db.Shipments
                .FirstOrDefaultAsync(s => s.TrackingCode == normalizedCode, ct);

            if (shipment is null)
            {
                return Results.NotFound(new { error = $"Không tìm thấy bưu gửi với mã '{normalizedCode}'." });
            }

            var now = DateTimeOffset.UtcNow;
            var previousStatus = shipment.CurrentStatus;

            shipment.CurrentStatus = request.Status;
            shipment.CurrentLocation = request.Location.Trim();
            shipment.UpdatedAt = now;

            var historyItem = new ShipmentHistory
            {
                Id = Guid.NewGuid(),
                ShipmentId = shipment.Id,
                TrackingCode = shipment.TrackingCode,
                PreviousStatus = previousStatus,
                Status = request.Status,
                Location = shipment.CurrentLocation,
                Description = string.IsNullOrWhiteSpace(request.Description)
                    ? $"Cập nhật trạng thái sang {request.Status} tại {shipment.CurrentLocation}."
                    : request.Description.Trim(),
                Timestamp = now,
                IsPublished = false
            };

            db.ShipmentHistories.Add(historyItem);
            await db.SaveChangesAsync(ct);

            logger.LogInformation(
                "Updated shipment {TrackingCode}: {OldStatus} -> {NewStatus} at {Location}",
                shipment.TrackingCode, previousStatus, request.Status, shipment.CurrentLocation);

            await TryPublishEventAsync(historyItem, db, publisher, logger, ct);

            return Results.Ok(MapToResponse(shipment));
        });

        // 4. GET /shipments/{trackingCode}/history - Tra cứu toàn bộ lịch sử hành trình
        group.MapGet("/{trackingCode}/history", async (
            string trackingCode,
            TrackingDbContext db,
            CancellationToken ct) =>
        {
            var normalizedCode = trackingCode.Trim().ToUpperInvariant();
            var shipment = await db.Shipments
                .AsNoTracking()
                .Include(s => s.History)
                .FirstOrDefaultAsync(s => s.TrackingCode == normalizedCode, ct);

            if (shipment is null)
            {
                return Results.NotFound(new { error = $"Không tìm thấy bưu gửi với mã '{normalizedCode}'." });
            }

            var historyItems = shipment.History
                .OrderBy(h => h.Timestamp)
                .Select(h => new ShipmentHistoryItemResponse(
                    h.Id,
                    h.TrackingCode,
                    h.Status,
                    h.Location,
                    h.Description,
                    h.Timestamp))
                .ToList();

            var response = new ShipmentHistoryResponse(
                shipment.TrackingCode,
                shipment.SenderName,
                shipment.ReceiverName,
                shipment.CurrentStatus,
                shipment.CurrentLocation,
                historyItems);

            return Results.Ok(response);
        });

        return app;
    }

    private static async Task TryPublishEventAsync(
        ShipmentHistory history,
        TrackingDbContext db,
        IRabbitMqEventPublisher publisher,
        ILogger logger,
        CancellationToken ct)
    {
        var integrationEvent = new ShipmentStatusChangedEvent(
            EventId: history.Id,
            TrackingCode: history.TrackingCode,
            PreviousStatus: history.PreviousStatus,
            NewStatus: history.Status,
            Location: history.Location,
            Description: history.Description,
            Timestamp: history.Timestamp);

        try
        {
            await publisher.PublishStatusChangedAsync(integrationEvent, ct);
            history.IsPublished = true;
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "RabbitMQ is temporarily unavailable. Event {EventId} for {TrackingCode} saved in DB and queued for background retry.",
                history.Id,
                history.TrackingCode);
        }
    }

    private static string GenerateTrackingCode()
    {
        var datePart = DateTime.UtcNow.ToString("yyyyMMdd");
        var randomPart = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        return $"VN{datePart}-{randomPart}";
    }

    private static ShipmentResponse MapToResponse(Shipment s) => new(
        s.TrackingCode,
        s.SenderName,
        s.SenderAddress,
        s.ReceiverName,
        s.ReceiverAddress,
        s.CurrentLocation,
        s.CurrentStatus,
        s.CreatedAt,
        s.UpdatedAt);
}