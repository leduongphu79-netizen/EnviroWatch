using Microsoft.EntityFrameworkCore;

namespace EnviroWatch.Environmental.Api.Data;

public class EnvironmentalDbContext : DbContext
{
    public EnvironmentalDbContext(DbContextOptions<EnvironmentalDbContext> options) : base(options) { }

    public DbSet<SchemaMarker> SchemaMarkers => Set<SchemaMarker>();
}

public class SchemaMarker
{
    public int Id { get; set; }
    public string Name { get; set; } = "environmental";
}
