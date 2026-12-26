using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.SignalR.Client;
using Shared.Contracts.DTOs;
using Shared.Contracts.Events;

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

var apiBaseUrl = LoadSetting("TRACKING_API_URL", "TrackingApiUrl", "http://localhost:5001").TrimEnd('/');
var hubUrl = LoadSetting("NOTIFICATION_HUB_URL", "NotificationHubUrl", "http://localhost:5002/hubs/tracking");

var jsonOptions = new JsonSerializerOptions
{
    PropertyNameCaseInsensitive = true
};
jsonOptions.Converters.Add(new JsonStringEnumConverter());

using var httpClient = new HttpClient
{
    Timeout = TimeSpan.FromSeconds(15)
};

Console.WriteLine("================================================");
Console.WriteLine("   CUSTOMER CLIENT - THEO DÕI BƯU GỬI REAL-TIME ");
Console.WriteLine($"   Tracking API     : {apiBaseUrl}");
Console.WriteLine($"   Notification Hub : {hubUrl}");
Console.WriteLine("================================================");

while (true)
{
    Console.WriteLine();
    Console.WriteLine("--- MENU KHÁCH HÀNG ---");
    Console.WriteLine("1. Theo dõi real-time một mã bưu gửi");
    Console.WriteLine("2. Theo dõi real-time TẤT CẢ bưu gửi (Demo)");
    Console.WriteLine("3. Tra cứu trạng thái hiện tại");
    Console.WriteLine("4. Tra cứu toàn bộ lịch sử hành trình");
    Console.WriteLine("0. Thoát");
    Console.Write("Chọn chức năng: ");

    var choice = Console.ReadLine()?.Trim();

    try
    {
        switch (choice)
        {
            case "1":
                await WatchSingleShipmentAsync(httpClient, apiBaseUrl, hubUrl, jsonOptions);
                break;
            case "2":
                await WatchAllShipmentsAsync(hubUrl);
                break;
            case "3":
                await QueryCurrentStatusAsync(httpClient, apiBaseUrl, jsonOptions);
                break;
            case "4":
                await QueryHistoryAsync(httpClient, apiBaseUrl, jsonOptions);
                break;
            case "0":
                Console.WriteLine("Đã thoát Customer Client.");
                return;
            default:
                Console.WriteLine("Lựa chọn không hợp lệ, vui lòng thử lại.");
                break;
        }
    }
    catch (HttpRequestException ex)
    {
        Console.WriteLine($"[LỖI KẾT NỐI] Không thể gọi Tracking API ({apiBaseUrl}): {ex.Message}");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[LỖI] {ex.Message}");
    }
}

static async Task WatchSingleShipmentAsync(
    HttpClient client,
    string apiBaseUrl,
    string hubUrl,
    JsonSerializerOptions options)
{
    Console.Write("Nhập mã bưu gửi muốn theo dõi: ");
    var trackingCode = (Console.ReadLine() ?? string.Empty).Trim().ToUpperInvariant();
    if (string.IsNullOrWhiteSpace(trackingCode))
    {
        Console.WriteLine("Mã bưu gửi không được để trống.");
        return;
    }

    // Tải lịch sử hiện có trước khi bật kênh real-time
    await PrintHistoryFromApiAsync(client, apiBaseUrl, trackingCode, options);

    await using var connection = CreateHubConnection(hubUrl, async () =>
    {
        return;
    });

    connection.On<ShipmentStatusChangedEvent>("ReceiveShipmentUpdate", PrintRealtimeNotification);

    // Tự động đăng ký lại group sau khi SignalR khôi phục kết nối
    connection.Reconnected += async _ =>
    {
        try
        {
            await connection.InvokeAsync("SubscribeToShipment", trackingCode);
            Console.WriteLine($"[SIGNALR] Đã kết nối lại và đăng ký lại mã {trackingCode}.");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[SIGNALR] Không thể đăng ký lại sau khi reconnect: {ex.Message}");
        }
    };

    try
    {
        await connection.StartAsync();
        await connection.InvokeAsync("SubscribeToShipment", trackingCode);
        Console.WriteLine($"\n>> Đang lắng nghe thông báo real-time cho mã '{trackingCode}'. Nhấn Enter để quay lại menu...");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[LỖI SIGNALR] Không thể kết nối Notification Service ({hubUrl}): {ex.Message}");
        return;
    }

    Console.ReadLine();
}

static async Task WatchAllShipmentsAsync(string hubUrl)
{
    await using var connection = CreateHubConnection(hubUrl, () => Task.CompletedTask);

    connection.On<ShipmentStatusChangedEvent>("ReceiveShipmentUpdate", PrintRealtimeNotification);

    connection.Reconnected += async _ =>
    {
        try
        {
            await connection.InvokeAsync("SubscribeAll");
            Console.WriteLine("[SIGNALR] Đã kết nối lại và đăng ký lại kênh TẤT CẢ bưu gửi.");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[SIGNALR] Không thể đăng ký lại: {ex.Message}");
        }
    };

    try
    {
        await connection.StartAsync();
        await connection.InvokeAsync("SubscribeAll");
        Console.WriteLine("\n>> Đang lắng nghe thông báo real-time của TẤT CẢ bưu gửi. Nhấn Enter để quay lại menu...");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[LỖI SIGNALR] Không thể kết nối Notification Service ({hubUrl}): {ex.Message}");
        return;
    }

    Console.ReadLine();
}

static HubConnection CreateHubConnection(string hubUrl, Func<Task> onUnused)
{
    var connection = new HubConnectionBuilder()
        .WithUrl(hubUrl)
        .WithAutomaticReconnect()
        .Build();

    connection.Reconnecting += error =>
    {
        Console.WriteLine($"[SIGNALR] Mất kết nối tạm thời ({error?.Message}). Đang thử kết nối lại...");
        return Task.CompletedTask;
    };

    connection.Closed += error =>
    {
        if (error is not null)
        {
            Console.WriteLine($"[SIGNALR] Kết nối đã đóng: {error.Message}");
        }
        return Task.CompletedTask;
    };

    return connection;
}

static void PrintRealtimeNotification(ShipmentStatusChangedEvent ev)
{
    Console.WriteLine();
    Console.WriteLine($"*** [THÔNG BÁO REAL-TIME] {ev.Timestamp.ToLocalTime():dd/MM/yyyy HH:mm:ss} ***");
    Console.WriteLine($"    Mã bưu gửi : {ev.TrackingCode}");
    Console.WriteLine($"    Trạng thái : {(ev.PreviousStatus?.ToString() ?? "Mới")} -> {ev.NewStatus}");
    Console.WriteLine($"    Vị trí     : {ev.Location}");
    Console.WriteLine($"    Nội dung   : {ev.Description}");
}

static async Task QueryCurrentStatusAsync(HttpClient client, string apiBaseUrl, JsonSerializerOptions options)
{
    Console.Write("Nhập mã bưu gửi: ");
    var trackingCode = (Console.ReadLine() ?? string.Empty).Trim().ToUpperInvariant();
    if (string.IsNullOrWhiteSpace(trackingCode))
    {
        return;
    }

    var response = await client.GetAsync($"{apiBaseUrl}/shipments/{Uri.EscapeDataString(trackingCode)}");
    if (response.StatusCode == HttpStatusCode.NotFound)
    {
        Console.WriteLine($"Không tìm thấy bưu gửi '{trackingCode}'.");
        return;
    }

    if (!response.IsSuccessStatusCode)
    {
        Console.WriteLine($"[THẤT BẠI - {(int)response.StatusCode}] {await response.Content.ReadAsStringAsync()}");
        return;
    }

    var shipment = await response.Content.ReadFromJsonAsync<ShipmentResponse>(options);
    if (shipment is not null)
    {
        Console.WriteLine($"\n  Mã theo dõi  : {shipment.TrackingCode}");
        Console.WriteLine($"  Người gửi    : {shipment.SenderName} ({shipment.SenderAddress})");
        Console.WriteLine($"  Người nhận   : {shipment.ReceiverName} ({shipment.ReceiverAddress})");
        Console.WriteLine($"  Vị trí       : {shipment.CurrentLocation}");
        Console.WriteLine($"  Trạng thái   : {shipment.CurrentStatus}");
        Console.WriteLine($"  Cập nhật lúc : {shipment.UpdatedAt.ToLocalTime():dd/MM/yyyy HH:mm:ss}");
    }
}

static async Task QueryHistoryAsync(HttpClient client, string apiBaseUrl, JsonSerializerOptions options)
{
    Console.Write("Nhập mã bưu gửi: ");
    var trackingCode = (Console.ReadLine() ?? string.Empty).Trim().ToUpperInvariant();
    if (string.IsNullOrWhiteSpace(trackingCode))
    {
        return;
    }

    await PrintHistoryFromApiAsync(client, apiBaseUrl, trackingCode, options);
}

static async Task PrintHistoryFromApiAsync(
    HttpClient client,
    string apiBaseUrl,
    string trackingCode,
    JsonSerializerOptions options)
{
    try
    {
        var response = await client.GetAsync($"{apiBaseUrl}/shipments/{Uri.EscapeDataString(trackingCode)}/history");
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            Console.WriteLine($"Chưa tìm thấy bưu gửi '{trackingCode}' trong hệ thống (vẫn có thể chờ thông báo mới).");
            return;
        }

        if (!response.IsSuccessStatusCode)
        {
            Console.WriteLine($"[THẤT BẠI - {(int)response.StatusCode}] {await response.Content.ReadAsStringAsync()}");
            return;
        }

        var history = await response.Content.ReadFromJsonAsync<ShipmentHistoryResponse>(options);
        if (history is null)
        {
            return;
        }

        Console.WriteLine($"\n=== HÀNH TRÌNH BƯU GỬI: {history.TrackingCode} ===");
        Console.WriteLine($"Người gửi: {history.SenderName} -> Người nhận: {history.ReceiverName}");
        Console.WriteLine($"Trạng thái hiện tại: {history.CurrentStatus} | Vị trí: {history.CurrentLocation}");
        Console.WriteLine("------------------------------------------------");
        foreach (var item in history.History)
        {
            Console.WriteLine($"[{item.Timestamp.ToLocalTime():dd/MM/yyyy HH:mm:ss}] {item.Status,-10} | {item.Location} | {item.Description}");
        }
    }
    catch (HttpRequestException ex)
    {
        Console.WriteLine($"[CẢNH BÁO] Không thể tải lịch sử từ Tracking API ({apiBaseUrl}): {ex.Message}");
    }
}

static string LoadSetting(string envKey, string jsonKey, string fallback)
{
    var envVal = Environment.GetEnvironmentVariable(envKey);
    if (!string.IsNullOrWhiteSpace(envVal))
    {
        return envVal;
    }

    var configPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
    if (File.Exists(configPath))
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(configPath));
        if (doc.RootElement.TryGetProperty(jsonKey, out var prop) && !string.IsNullOrWhiteSpace(prop.GetString()))
        {
            return prop.GetString()!;
        }
    }

    return fallback;
}
