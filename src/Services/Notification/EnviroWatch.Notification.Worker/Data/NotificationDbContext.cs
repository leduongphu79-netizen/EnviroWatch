using Microsoft.EntityFrameworkCore;

namespace EnviroWatch.Notification.Worker.Data;

public class NotificationDbContext : DbContext
{
    public NotificationDbContext(DbContextOptions<NotificationDbContext> options) : base(options) { }

    public DbSet<SchemaMarker> SchemaMarkers => Set<SchemaMarker>();
}

public class SchemaMarker
{
    public int Id { get; set; }
    public string Name { get; set; } = "notification";
}
