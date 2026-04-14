using Microsoft.EntityFrameworkCore;
using TaskManagement.Api.Models;

namespace TaskManagement.Api.Data;

public sealed class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : DbContext(options)
{
    public DbSet<TaskItem> Tasks => Set<TaskItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<TaskItem>(entity =>
        {
            entity.HasKey(t => t.Id);

            entity.Property(t => t.Title)
                  .IsRequired()
                  .HasMaxLength(200);

            entity.Property(t => t.Description)
                  .HasMaxLength(2000);

            // Store the enum as a human-readable string, not an integer
            entity.Property(t => t.Status)
                  .HasConversion<string>()
                  .HasDefaultValue(Models.TaskStatus.Todo);

            entity.Property(t => t.CreatedAt)
                  .HasDefaultValueSql("GETUTCDATE()");

            entity.Property(t => t.UpdatedAt)
                  .HasDefaultValueSql("GETUTCDATE()");

            // Index covers the common "list tasks for user" query
            entity.HasIndex(t => t.UserId);

            // Composite index covers filtered listing by user + status
            entity.HasIndex(t => new { t.UserId, t.Status });
        });
    }
}
