using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Tracking.Api.Data;
using Tracking.Api.Endpoints;
using Tracking.Api.Messaging;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");

builder.Services.AddDbContext<TrackingDbContext>(options =>
    options.UseNpgsql(connectionString));

builder.Services.Configure<RabbitMqOptions>(
    builder.Configuration.GetSection(RabbitMqOptions.SectionName));

builder.Services.AddSingleton<IRabbitMqEventPublisher, RabbitMqEventPublisher>();
builder.Services.AddHostedService<EventRelayBackgroundService>();

var app = builder.Build();

// Tự động chạy EF Core Migration khi khởi động (có thử lại để chờ PostgreSQL sẵn sàng trong Docker)
await ApplyMigrationsWithRetryAsync(app);

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapGet("/health", () => Results.Ok(new { status = "Healthy", service = "Tracking.Api" }));
app.MapShipmentEndpoints();

app.Run();

static async Task ApplyMigrationsWithRetryAsync(WebApplication app)
{
    using var scope = app.Services.CreateScope();
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    var db = scope.ServiceProvider.GetRequiredService<TrackingDbContext>();

    const int maxRetries = 5;
    for (var attempt = 1; attempt <= maxRetries; attempt++)
    {
        try
        {
            await db.Database.MigrateAsync();
            logger.LogInformation("Database migrations applied successfully.");
            return;
        }
        catch (Exception ex) when (attempt < maxRetries)
        {
            logger.LogWarning(ex, "Database not ready yet (attempt {Attempt}/{MaxRetries}). Retrying in 3s...", attempt, maxRetries);
            await Task.Delay(TimeSpan.FromSeconds(3));
        }
    }
}