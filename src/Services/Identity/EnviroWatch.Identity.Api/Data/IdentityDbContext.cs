using Microsoft.EntityFrameworkCore;

namespace EnviroWatch.Identity.Api.Data;

public class IdentityDbContext : DbContext
{
    public IdentityDbContext(DbContextOptions<IdentityDbContext> options) : base(options) { }

    // Placeholder marker so EF Core creates the database on EnsureCreated.
    public DbSet<SchemaMarker> SchemaMarkers => Set<SchemaMarker>();
}

public class SchemaMarker
{
    public int Id { get; set; }
    public string Name { get; set; } = "identity";
}
