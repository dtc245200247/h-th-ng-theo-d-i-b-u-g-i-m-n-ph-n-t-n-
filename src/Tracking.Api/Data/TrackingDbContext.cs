using Microsoft.EntityFrameworkCore;
using Tracking.Api.Entities;

namespace Tracking.Api.Data;

public class TrackingDbContext(DbContextOptions<TrackingDbContext> options) : DbContext(options)
{
    public DbSet<Shipment> Shipments => Set<Shipment>();
    public DbSet<ShipmentHistory> ShipmentHistories => Set<ShipmentHistory>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Shipment>(entity =>
        {
            entity.ToTable("shipments");
            entity.HasKey(s => s.Id);
            entity.HasIndex(s => s.TrackingCode).IsUnique();

            entity.Property(s => s.TrackingCode).HasMaxLength(32).IsRequired();
            entity.Property(s => s.SenderName).HasMaxLength(150).IsRequired();
            entity.Property(s => s.SenderAddress).HasMaxLength(300).IsRequired();
            entity.Property(s => s.ReceiverName).HasMaxLength(150).IsRequired();
            entity.Property(s => s.ReceiverAddress).HasMaxLength(300).IsRequired();
            entity.Property(s => s.CurrentLocation).HasMaxLength(200).IsRequired();
            entity.Property(s => s.CurrentStatus).HasConversion<string>().HasMaxLength(32).IsRequired();

            entity.HasMany(s => s.History)
                .WithOne(h => h.Shipment)
                .HasForeignKey(h => h.ShipmentId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ShipmentHistory>(entity =>
        {
            entity.ToTable("shipment_histories");
            entity.HasKey(h => h.Id);
            entity.HasIndex(h => h.TrackingCode);
            entity.HasIndex(h => h.IsPublished);

            entity.Property(h => h.TrackingCode).HasMaxLength(32).IsRequired();
            entity.Property(h => h.PreviousStatus).HasConversion<string>().HasMaxLength(32);
            entity.Property(h => h.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
            entity.Property(h => h.Location).HasMaxLength(200).IsRequired();
            entity.Property(h => h.Description).HasMaxLength(500).IsRequired();
        });
    }
}