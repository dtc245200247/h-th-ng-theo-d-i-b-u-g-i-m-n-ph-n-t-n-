# Đề tài 08 – Hệ thống theo dõi bưu gửi (Shipment Tracking System)
## Thông tin sinh viên

- **Họ và tên:** Tạ Văn Ánh
- **Mã sinh viên:** DTC245200247
- **Lớp:** CNTT K23A
- **Học phần:** Phát triển ứng dụng phân tán
- **Trường:** Đại học Công nghệ thông tin và Truyền thông - Đại học Thái Nguyên

Hệ thống phân tán quản lý và theo dõi hành trình bưu gửi qua nhiều điểm xử lý, xây dựng trên nền tảng **.NET 10 (C#)** theo mô hình hướng sự kiện (Event-Driven Architecture) kết hợp **ASP.NET Core Minimal API**, **PostgreSQL**, **RabbitMQ** và **SignalR**.

Mỗi khi bưu gửi được tạo mới hoặc cập nhật trạng thái/vị trí, hệ thống lưu lịch sử hành trình vào PostgreSQL, phát sự kiện qua RabbitMQ và gửi thông báo thời gian thực (real-time) đến khách hàng đang theo dõi qua SignalR.

---

## 1. Kiến trúc hệ thống

### Sơ đồ luồng tổng thể

```text
Operator Client (Console)
        │  REST (HTTP/JSON)
        ▼
  Tracking.Api (Minimal API) ────► PostgreSQL (tracking_db)
        │  Publish Event (Topic Exchange: shipment.events)
        ▼
     RabbitMQ (Queue: notification.shipment.events)
        │  Consume Event (Manual Ack/Nack)
        ▼
Notification.Service (SignalR Hub: /hubs/tracking)
        │  Push Real-time (ReceiveShipmentUpdate)
        ▼
Customer Client (Console) ◄──── REST (Tra cứu trạng thái / lịch sử) ──── Tracking.Api
```

### Sơ đồ hiển thị trực quan (Mermaid – tự động render trên GitHub)

```mermaid
flowchart LR
    OP[Operator Client<br/>Console App] -->|REST HTTP| API[Tracking.Api<br/>.NET 10 Minimal API]
    API -->|EF Core / Npgsql| DB[(PostgreSQL<br/>tracking_db)]
    API -->|Publish Event<br/>shipment.events| MQ[[RabbitMQ<br/>Topic Exchange]]
    MQ -->|Consume<br/>notification.shipment.events| NOTI[Notification.Service<br/>Worker + SignalR Hub]
    NOTI -->|SignalR Real-time<br/>/hubs/tracking| CUS[Customer Client<br/>Console App]
    CUS -.->|REST GET<br/>Tra cứu hành trình| API
```

### Các thành phần trong Solution (`ShipmentTracking.slnx`)

| Project | Vai trò | Công nghệ chính | Cổng mặc định |
| :--- | :--- | :--- | :--- |
| `Shared.Contracts` | Chứa Enum trạng thái, DTO cho REST API và Event dùng chung | .NET 10 Class Library | — |
| `Tracking.Api` | Tiếp nhận tạo/cập nhật/tra cứu bưu gửi, lưu DB, phát sự kiện (kèm Background Relay retry) | ASP.NET Core Minimal API, EF Core, Npgsql, RabbitMQ.Client | `5001` (host) / `8080` (Docker) |
| `Notification.Service` | Tiêu thụ sự kiện từ RabbitMQ và đẩy thông báo real-time tới client theo mã bưu gửi | ASP.NET Core, BackgroundService, RabbitMQ.Client, SignalR | `5002` (host) / `8080` (Docker) |
| `Operator.Client` | Ứng dụng Console cho nhân viên bưu cục (tạo đơn, cập nhật trạng thái/vị trí, tra cứu) | .NET 10 Console App, HttpClient | — |
| `Customer.Client` | Ứng dụng Console cho khách hàng (theo dõi real-time qua SignalR, tra cứu hành trình) | .NET 10 Console App, SignalR Client, HttpClient | — |

---

## 2. Chức năng chính & API tối thiểu

### Chức năng đáp ứng
1. Tạo bưu gửi mới và tự động sinh mã theo dõi dạng `VNyyyyMMdd-XXXXXX`.
2. Cập nhật vị trí và trạng thái tại từng điểm xử lý.
3. Lưu toàn bộ lịch sử hành trình vào bảng `shipment_histories` trong PostgreSQL.
4. Phát sự kiện `ShipmentStatusChangedEvent` sang RabbitMQ mỗi khi trạng thái thay đổi.
5. `Notification.Service` nhận sự kiện từ RabbitMQ và gửi thông báo real-time đến đúng nhóm khách hàng đang theo dõi qua SignalR.
6. Tra cứu trạng thái hiện tại theo mã bưu gửi.
7. Tra cứu toàn bộ lịch sử hành trình theo thứ tự thời gian.
8. Hỗ trợ đầy đủ 5 trạng thái: `Created`, `InTransit`, `AtHub`, `Delivered`, `Failed`.

### Danh sách REST API (`Tracking.Api`)

| Phương thức | Endpoint | Mô tả |
| :--- | :--- | :--- |
| `POST` | `/shipments` | Tạo bưu gửi mới và sinh mã theo dõi |
| `GET` | `/shipments/{trackingCode}` | Tra cứu trạng thái và vị trí hiện tại |
| `POST` | `/shipments/{trackingCode}/events` | Cập nhật trạng thái/vị trí và phát sự kiện |
| `GET` | `/shipments/{trackingCode}/history` | Tra cứu toàn bộ lịch sử hành trình |
| `GET` | `/health` | Kiểm tra tình trạng hoạt động của service |

### Ví dụ payload JSON

**Tạo bưu gửi (`POST /shipments`):**
```json
{
  "senderName": "Nguyễn Văn A",
  "senderAddress": "Cầu Giấy, Hà Nội",
  "receiverName": "Trần Thị B",
  "receiverAddress": "Quận 1, TP.HCM",
  "initialLocation": "Bưu cục Cầu Giấy",
  "note": "Hàng dễ vỡ"
}
```

**Cập nhật hành trình (`POST /shipments/{trackingCode}/events`):**
```json
{
  "status": "InTransit",
  "location": "Kho trung chuyển Hà Nội",
  "description": "Đã rời bưu cục gốc, đang vận chuyển vào miền Nam"
}
```

### SignalR Hub (`Notification.Service` – `/hubs/tracking`)
* **Method phía Server (client gọi):**
  * `SubscribeToShipment(string trackingCode)` – theo dõi một mã bưu gửi cụ thể.
  * `UnsubscribeFromShipment(string trackingCode)` – hủy theo dõi mã bưu gửi.
  * `SubscribeAll()` / `UnsubscribeAll()` – theo dõi toàn bộ sự kiện (phục vụ demo).
* **Sự kiện đẩy xuống Client:** `ReceiveShipmentUpdate(ShipmentStatusChangedEvent)`

---

## 3. Cấu trúc thư mục

```text
.
├── .dockerignore
├── .env.example
├── .gitignore
├── docker-compose.yml
├── README.md
├── ShipmentTracking.slnx
└── src/
    ├── Shared.Contracts/
    │   ├── DTOs/
    │   ├── Enums/
    │   └── Events/
    ├── Tracking.Api/
    │   ├── Data/
    │   ├── Endpoints/
    │   ├── Entities/
    │   ├── Messaging/
    │   ├── Migrations/
    │   ├── appsettings.json
    │   ├── Dockerfile
    │   └── Program.cs
    ├── Notification.Service/
    │   ├── Hubs/
    │   ├── Messaging/
    │   ├── appsettings.json
    │   ├── Dockerfile
    │   └── Program.cs
    ├── Operator.Client/
    │   ├── appsettings.json
    │   ├── Dockerfile
    │   └── Program.cs
    └── Customer.Client/
        ├── appsettings.json
        ├── Dockerfile
        └── Program.cs
```

---

## 4. Cấu hình biến môi trường

Toàn bộ cấu hình phụ thuộc môi trường (chuỗi kết nối DB, thông tin RabbitMQ, URL service và port) được tách khỏi mã nguồn thông qua `appsettings.json` và biến môi trường trong `docker-compose.yml`.

Để tùy chỉnh cấu hình, sao chép file `.env.example` thành `.env`:
```powershell
Copy-Item .env.example .env
```
*(Nếu không tạo `.env`, `docker-compose.yml` sẽ tự động dùng các giá trị mặc định).*

| Biến môi trường | Giá trị mặc định | Ý nghĩa |
| :--- | :--- | :--- |
| `POSTGRES_DB` | `tracking_db` | Tên database PostgreSQL |
| `POSTGRES_USER` / `POSTGRES_PASSWORD` | `postgres` / `postgres` | Tài khoản PostgreSQL |
| `RABBITMQ_USER` / `RABBITMQ_PASS` | `guest` / `guest` | Tài khoản RabbitMQ |
| `RABBITMQ_EXCHANGE` | `shipment.events` | Tên Topic Exchange |
| `RABBITMQ_QUEUE` | `notification.shipment.events` | Tên Queue của Notification Service |
| `TRACKING_API_PORT` | `5001` | Cổng publish của Tracking API ra máy host |
| `NOTIFICATION_SERVICE_PORT` | `5002` | Cổng publish của Notification Service ra máy host |

Trong mạng Docker nội bộ (`shipment-net`), các container giao tiếp qua tên service:
* `postgres:5432`
* `rabbitmq:5672`
* `http://tracking-api:8080`
* `http://notification-service:8080/hubs/tracking`

---

## 5. Hướng dẫn cài đặt, build và chạy hệ thống

### Cách 1: Chạy toàn bộ bằng Docker Compose (Khuyến nghị)

**Yêu cầu:** Đã cài đặt **Docker Desktop** và đang mở.

1. Clone repository về máy:
   ```powershell
   git clone <URL-REPO-GITHUB-CUA-BAN>
   cd <TEN-THU-MUC-REPO>
   ```

2. Build và khởi chạy hạ tầng + các service nền (`postgres`, `rabbitmq`, `tracking-api`, `notification-service`):
   ```powershell
   docker compose up -d --build
   docker compose ps
   ```
   `Tracking.Api` sẽ tự động chạy EF Core Migration để tạo bảng trong PostgreSQL (có cơ chế thử lại khi DB đang khởi động).

3. Kiểm tra trạng thái hoạt động:
   * Tracking API: `http://localhost:5001/health`
   * Notification Service: `http://localhost:5002/health`
   * RabbitMQ Management UI: `http://localhost:15672` (đăng nhập `guest` / `guest`)

4. Mở 2 cửa sổ Terminal riêng để chạy 2 ứng dụng Console (tương tác qua Docker network):
   * **Terminal Customer Client** (chọn mục `2` để xem real-time tất cả đơn, hoặc `1` để theo dõi 1 mã):
     ```powershell
     docker compose run --rm --build customer-client
     ```
   * **Terminal Operator Client** (chọn mục `1` để tạo bưu gửi, mục `2` để cập nhật trạng thái):
     ```powershell
     docker compose run --rm --build operator-client
     ```

5. Xem log theo luồng xử lý qua các service:
   ```powershell
   docker compose logs -f tracking-api notification-service
   ```

6. Dừng hệ thống:
   ```powershell
   docker compose down
   ```
   *(Thêm `-v` nếu muốn xóa toàn bộ dữ liệu PostgreSQL/RabbitMQ volume).*

---

### Cách 2: Chạy trực tiếp bằng .NET 10 SDK (Phát triển local)

**Yêu cầu:** Đã cài **.NET 10 SDK** và **Docker Desktop** (để chạy PostgreSQL & RabbitMQ).

1. Khởi chạy PostgreSQL và RabbitMQ:
   ```powershell
   docker compose up -d postgres rabbitmq
   ```
2. Build solution:
   ```powershell
   dotnet build ShipmentTracking.slnx
   ```
3. Mở 4 Terminal riêng tại thư mục gốc và chạy lần lượt:
   ```powershell
   dotnet run --project src/Tracking.Api
   dotnet run --project src/Notification.Service
   dotnet run --project src/Customer.Client
   dotnet run --project src/Operator.Client
   ```

---

## 6. Kiểm thử nhanh API bằng PowerShell

```powershell
# 1. Tạo bưu gửi mới
$body = @{
    senderName      = "Nguyễn Văn A"
    senderAddress   = "Hà Nội"
    receiverName    = "Trần Thị B"
    receiverAddress = "TP.HCM"
    initialLocation = "Bưu cục Cầu Giấy"
    note            = "Tài liệu quan trọng"
} | ConvertTo-Json

$created = Invoke-RestMethod -Method Post -Uri "http://localhost:5001/shipments" -ContentType "application/json; charset=utf-8" -Body $body
$code = $created.trackingCode
$created

# 2. Cập nhật trạng thái InTransit
$eventBody = @{
    status      = "InTransit"
    location    = "Trung tâm khai thác Nội Bài"
    description = "Đã xuất kho"
} | ConvertTo-Json

Invoke-RestMethod -Method Post -Uri "http://localhost:5001/shipments/$code/events" -ContentType "application/json; charset=utf-8" -Body $eventBody

# 3. Tra cứu trạng thái hiện tại
Invoke-RestMethod -Method Get -Uri "http://localhost:5001/shipments/$code"

# 4. Tra cứu toàn bộ lịch sử hành trình
Invoke-RestMethod -Method Get -Uri "http://localhost:5001/shipments/$code/history"
```

---

## 7. Kịch bản kiểm thử khả năng chịu lỗi và phục hồi

### Kịch bản A: RabbitMQ tạm dừng khi đang vận hành
1. Đảm bảo toàn bộ hệ thống và cả 2 client đang chạy (`customer-client` đang lắng nghe real-time).
2. Tạm dừng RabbitMQ:
   ```powershell
   docker compose stop rabbitmq
   ```
3. Trên `operator-client`, tạo bưu gửi mới hoặc cập nhật trạng thái (`AtHub`, `InTransit`...):
   * **Kết quả mong đợi:** `Tracking.Api` **không bị crash**, vẫn lưu thành công dữ liệu vào PostgreSQL với `IsPublished = false` và trả về kết quả cho `Operator Client`. Log của `tracking-api` ghi cảnh báo không kết nối được RabbitMQ và đã lưu sự kiện chờ gửi lại; log của `notification-service` liên tục thử kết nối lại mỗi 5 giây.
4. Khởi động lại RabbitMQ:
   ```powershell
   docker compose start rabbitmq
   ```
5. Chờ khoảng 5–10 giây:
   * **Kết quả mong đợi:** `EventRelayBackgroundService` trong `Tracking.Api` tự động quét các bản ghi `IsPublished = false`, gửi lại sang RabbitMQ và cập nhật `IsPublished = true`. `Notification.Service` tự kết nối lại và đẩy thông báo real-time tới `Customer.Client`.

### Kịch bản B: `Notification.Service` tạm dừng khi có sự kiện mới
1. Tạm dừng `notification-service`:
   ```powershell
   docker compose stop notification-service
   ```
2. Dùng `operator-client` cập nhật thêm 1–2 mốc trạng thái cho bưu gửi:
   * **Kết quả mong đợi:** `Tracking.Api` vẫn lưu DB và đẩy sự kiện vào RabbitMQ bình thường. Mở `http://localhost:15672` $\rightarrow$ tab **Queues** sẽ thấy queue bền vững `notification.shipment.events` đang giữ message chờ (`Ready > 0`).
3. Khởi động lại `notification-service` (trong vòng ~20–30 giây để SignalR phía client vẫn nằm trong chu kỳ `WithAutomaticReconnect()`):
   ```powershell
   docker compose start notification-service
   ```
   * **Kết quả mong đợi:** `Notification.Service` tiêu thụ hết message tồn đọng trên queue và đẩy thông báo real-time. Nếu khách hàng ngắt kết nối dài hơn thời gian tự động reconnect, khách hàng có thể mở lại chức năng theo dõi hoặc tra cứu qua `GET /shipments/{trackingCode}/history` để đảm bảo không bỏ sót lịch sử hành trình.

---

## 8. Tiến độ xây dựng (Lịch sử Git Commit)

1. `chore: initialize solution structure, gitignore, and project scaffolding`
2. `feat(contracts): define shipment domain enums, DTOs, and integration events`
3. `feat(tracking-api): configure PostgreSQL database, EF Core entities, and migrations`
4. `feat(tracking-api): implement minimal API endpoints and RabbitMQ event publisher`
5. `feat(notification): implement RabbitMQ consumer and SignalR hub for real-time alerts`
6. `feat(clients): build Operator and Customer console applications`
7. `chore(docker): add Dockerfiles and docker-compose orchestration`
8. `docs: add comprehensive README, architecture overview, and resilience testing guide`

---

## 9. Hướng mở rộng (Tham khảo)
* Bổ sung **Dead-Letter Queue (DLQ)** và cơ chế retry có backoff cho các message lỗi định dạng hoặc xử lý thất bại nhiều lần.
* Cài đặt **Idempotent Consumer** (kiểm tra trùng lặp theo `EventId`).
* Gắn **Correlation ID** xuyên suốt từ REST API $\rightarrow$ RabbitMQ Header $\rightarrow$ SignalR để truy vết distributed tracing.
* Chuẩn hóa **Structured Logging** (Serilog/OpenTelemetry) và thêm **Readiness/Liveness Health Check** kiểm tra kết nối PostgreSQL, RabbitMQ.
* Bổ sung **Authentication/Authorization** (JWT) phân quyền cho `Operator` và `Customer`.
