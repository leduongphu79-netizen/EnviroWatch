using Microsoft.EntityFrameworkCore;

namespace EnviroWatch.Alert.Worker.Data;

public class AlertDbContext : DbContext
{
    public AlertDbContext(DbContextOptions<AlertDbContext> options) : base(options) { }

    /// <summary>Bảng giữ chỗ từ Phase 0, giữ lại để không phá dữ liệu đã có.</summary>
    public DbSet<SchemaMarker> SchemaMarkers => Set<SchemaMarker>();

    public DbSet<ActiveAlertEntity> ActiveAlerts => Set<ActiveAlertEntity>();

    public DbSet<AlertEventEntity> AlertEvents => Set<AlertEventEntity>();

    public DbSet<RegionReadingEntity> RegionReadings => Set<RegionReadingEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<ActiveAlertEntity>(e =>
        {
            e.ToTable("active_alerts");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.RegionId).HasColumnName("region_id");
            e.Property(x => x.RuleId).HasColumnName("rule_id");
            e.Property(x => x.RuleCode).HasColumnName("rule_code");
            e.Property(x => x.RuleName).HasColumnName("rule_name");
            e.Property(x => x.Severity).HasColumnName("severity");
            e.Property(x => x.IsComposite).HasColumnName("is_composite");
            e.Property(x => x.Advice).HasColumnName("advice");
            e.Property(x => x.ConditionsJson).HasColumnName("conditions").HasColumnType("jsonb");
            e.Property(x => x.Since).HasColumnName("since");
            e.Property(x => x.LastSeen).HasColumnName("last_seen");

            // Cơ chế chống báo trùng ở mức database.
            e.HasIndex(x => new { x.RegionId, x.RuleCode })
                .HasDatabaseName("ux_active_alerts_region_rule")
                .IsUnique();
        });

        modelBuilder.Entity<AlertEventEntity>(e =>
        {
            e.ToTable("alert_events");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
            e.Property(x => x.RegionId).HasColumnName("region_id");
            e.Property(x => x.RuleId).HasColumnName("rule_id");
            e.Property(x => x.RuleCode).HasColumnName("rule_code");
            e.Property(x => x.Type).HasColumnName("type");
            e.Property(x => x.Severity).HasColumnName("severity");
            e.Property(x => x.IsComposite).HasColumnName("is_composite");
            e.Property(x => x.Advice).HasColumnName("advice");
            e.Property(x => x.ConditionsJson).HasColumnName("conditions").HasColumnType("jsonb");
            e.Property(x => x.Since).HasColumnName("since");
            e.Property(x => x.OccurredAt).HasColumnName("occurred_at");

            e.HasIndex(x => new { x.RegionId, x.OccurredAt })
                .HasDatabaseName("ix_alert_events_region_time");
        });

        modelBuilder.Entity<RegionReadingEntity>(e =>
        {
            e.ToTable("region_readings");
            e.HasKey(x => new { x.RegionId, x.Metric });
            e.Property(x => x.RegionId).HasColumnName("region_id");
            e.Property(x => x.Metric).HasColumnName("metric");
            e.Property(x => x.Value).HasColumnName("value");
            e.Property(x => x.RecordedAt).HasColumnName("recorded_at");
        });
    }
}

public class SchemaMarker
{
    public int Id { get; set; }
    public string Name { get; set; } = "alert";
}
