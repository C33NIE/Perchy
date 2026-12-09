using DesktopDisplayBoard.Server.Models;
using Microsoft.EntityFrameworkCore;

namespace DesktopDisplayBoard.Server.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<TaskRecord> Tasks => Set<TaskRecord>();
    public DbSet<UserPresence> Presences => Set<UserPresence>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TaskRecord>(e =>
        {
            e.HasKey(t => t.Id);
            e.HasIndex(t => t.OwnerId);
            e.HasIndex(t => t.AssignedToId);
            e.Property(t => t.AssignmentState).HasConversion<string>();
        });

        modelBuilder.Entity<UserPresence>(e =>
        {
            e.HasKey(p => p.UserId);
        });
    }
}
