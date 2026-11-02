using Microsoft.EntityFrameworkCore;

namespace EnviroWatch.Alert.Worker.Data;

public class AlertDbContext : DbContext
{
    public AlertDbContext(DbContextOptions<AlertDbContext> options) : base(options) { }

    public DbSet<SchemaMarker> SchemaMarkers => Set<SchemaMarker>();
}

public class SchemaMarker
{
    public int Id { get; set; }
    public string Name { get; set; } = "alert";
}
