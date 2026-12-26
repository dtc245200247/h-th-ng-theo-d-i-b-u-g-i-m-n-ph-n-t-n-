using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Shared.Contracts.DTOs;
using Shared.Contracts.Enums;

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

var apiBaseUrl = LoadSetting("TRACKING_API_URL", "TrackingApiUrl", "http://localhost:5001").TrimEnd('/');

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
Console.WriteLine("   OPERATOR CLIENT - QUẢN LÝ HÀNH TRÌNH BƯU GỬI ");
Console.WriteLine($"   Tracking API: {apiBaseUrl}");
Console.WriteLine("================================================");

while (true)
{
    Console.WriteLine();
    Console.WriteLine("--- MENU NHÂN VIÊN ---");
    Console.WriteLine("1. Tạo bưu gửi mới");
    Console.WriteLine("2. Cập nhật trạng thái / vị trí bưu gửi");
    Console.WriteLine("3. Tra cứu trạng thái hiện tại");
    Console.WriteLine("4. Tra cứu lịch sử hành trình");
    Console.WriteLine("0. Thoát");
    Console.Write("Chọn chức năng: ");

    var choice = Console.ReadLine()?.Trim();

    try
    {
        switch (choice)
        {
            case "1":
                await CreateShipmentAsync(httpClient, apiBaseUrl, jsonOptions);
                break;
            case "2":
                await UpdateShipmentStatusAsync(httpClient, apiBaseUrl, jsonOptions);
                break;
            case "3":
                await GetCurrentStatusAsync(httpClient, apiBaseUrl, jsonOptions);
                break;
            case "4":
                await GetHistoryAsync(httpClient, apiBaseUrl, jsonOptions);
                break;
            case "0":
                Console.WriteLine("Đã thoát Operator Client.");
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
    catch (TaskCanceledException)
    {
        Console.WriteLine("[LỖI TIMEOUT] Tracking API phản hồi quá lâu, vui lòng thử lại.");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[LỖI] {ex.Message}");
    }
}

static async Task CreateShipmentAsync(HttpClient client, string baseUrl, JsonSerializerOptions options)
{
    Console.Write("Tên người gửi: ");
    var senderName = Console.ReadLine() ?? string.Empty;
    Console.Write("Địa chỉ người gửi: ");
    var senderAddress = Console.ReadLine() ?? string.Empty;
    Console.Write("Tên người nhận: ");
    var receiverName = Console.ReadLine() ?? string.Empty;
    Console.Write("Địa chỉ người nhận: ");
    var receiverAddress = Console.ReadLine() ?? string.Empty;
    Console.Write("Vị trí tiếp nhận ban đầu (bưu cục): ");
    var initialLocation = Console.ReadLine() ?? string.Empty;
    Console.Write("Ghi chú (có thể bỏ trống): ");
    var note = Console.ReadLine();

    var request = new CreateShipmentRequest(senderName, senderAddress, receiverName, receiverAddress, initialLocation, note);
    var response = await client.PostAsJsonAsync($"{baseUrl}/shipments", request, options);

    if (!response.IsSuccessStatusCode)
    {
        Console.WriteLine($"[THẤT BẠI - {(int)response.StatusCode}] {await response.Content.ReadAsStringAsync()}");
        return;
    }

    var created = await response.Content.ReadFromJsonAsync<ShipmentResponse>(options);
    if (created is not null)
    {
        Console.WriteLine("\n>> TẠO BƯU GỬI THÀNH CÔNG!");
        PrintShipment(created);
    }
}

static async Task UpdateShipmentStatusAsync(HttpClient client, string baseUrl, JsonSerializerOptions options)
{
    Console.Write("Nhập mã bưu gửi: ");
    var trackingCode = (Console.ReadLine() ?? string.Empty).Trim().ToUpperInvariant();
    if (string.IsNullOrWhiteSpace(trackingCode))
    {
        Console.WriteLine("Mã bưu gửi không được để trống.");
        return;
    }

    Console.WriteLine("Chọn trạng thái mới:");
    Console.WriteLine("  1. Created   (Đã tạo)");
    Console.WriteLine("  2. InTransit (Đang vận chuyển)");
    Console.WriteLine("  3. AtHub     (Đã tới bưu cục trung chuyển)");
    Console.WriteLine("  4. Delivered (Đã giao thành công)");
    Console.WriteLine("  5. Failed    (Giao thất bại)");
    Console.Write("Nhập số (1-5): ");

    ShipmentStatus? status = Console.ReadLine()?.Trim() switch
    {
        "1" => ShipmentStatus.Created,
        "2" => ShipmentStatus.InTransit,
        "3" => ShipmentStatus.AtHub,
        "4" => ShipmentStatus.Delivered,
        "5" => ShipmentStatus.Failed,
        _ => null
    };

    if (status is null)
    {
        Console.WriteLine("Trạng thái không hợp lệ.");
        return;
    }

    Console.Write("Vị trí / điểm xử lý hiện tại: ");
    var location = Console.ReadLine() ?? string.Empty;
    Console.Write("Mô tả chi tiết (có thể bỏ trống): ");
    var description = Console.ReadLine();

    var request = new AddShipmentEventRequest(status.Value, location, description);
    var url = $"{baseUrl}/shipments/{Uri.EscapeDataString(trackingCode)}/events";
    var response = await client.PostAsJsonAsync(url, request, options);

    if (!response.IsSuccessStatusCode)
    {
        Console.WriteLine($"[THẤT BẠI - {(int)response.StatusCode}] {await response.Content.ReadAsStringAsync()}");
        return;
    }

    var updated = await response.Content.ReadFromJsonAsync<ShipmentResponse>(options);
    if (updated is not null)
    {
        Console.WriteLine("\n>> CẬP NHẬT TRẠNG THÁI THÀNH CÔNG! (Sự kiện đã được ghi nhận & phát sang RabbitMQ)");
        PrintShipment(updated);
    }
}

static async Task GetCurrentStatusAsync(HttpClient client, string baseUrl, JsonSerializerOptions options)
{
    Console.Write("Nhập mã bưu gửi: ");
    var trackingCode = (Console.ReadLine() ?? string.Empty).Trim().ToUpperInvariant();
    if (string.IsNullOrWhiteSpace(trackingCode))
    {
        return;
    }

    var response = await client.GetAsync($"{baseUrl}/shipments/{Uri.EscapeDataString(trackingCode)}");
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
        PrintShipment(shipment);
    }
}

static async Task GetHistoryAsync(HttpClient client, string baseUrl, JsonSerializerOptions options)
{
    Console.Write("Nhập mã bưu gửi: ");
    var trackingCode = (Console.ReadLine() ?? string.Empty).Trim().ToUpperInvariant();
    if (string.IsNullOrWhiteSpace(trackingCode))
    {
        return;
    }

    var response = await client.GetAsync($"{baseUrl}/shipments/{Uri.EscapeDataString(trackingCode)}/history");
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

static void PrintShipment(ShipmentResponse s)
{
    Console.WriteLine($"  Mã theo dõi  : {s.TrackingCode}");
    Console.WriteLine($"  Người gửi    : {s.SenderName} ({s.SenderAddress})");
    Console.WriteLine($"  Người nhận   : {s.ReceiverName} ({s.ReceiverAddress})");
    Console.WriteLine($"  Vị trí       : {s.CurrentLocation}");
    Console.WriteLine($"  Trạng thái   : {s.CurrentStatus}");
    Console.WriteLine($"  Cập nhật lúc : {s.UpdatedAt.ToLocalTime():dd/MM/yyyy HH:mm:ss}");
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
