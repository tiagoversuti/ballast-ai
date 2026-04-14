using Microsoft.EntityFrameworkCore;
using TaskManagement.Api.Data;
using TaskManagement.Api.Models;

namespace TaskManagement.Api.Repositories;

/// <summary>
/// EF Core implementation of ITaskRepository.
/// All queries are scoped to the owning userId to prevent cross-user data access.
/// </summary>
public sealed class TaskRepository(ApplicationDbContext db) : ITaskRepository
{
    public async Task<IReadOnlyList<TaskItem>> GetByUserIdAsync(int userId, CancellationToken ct = default)
        => await db.Tasks
                   .AsNoTracking()
                   .Where(t => t.UserId == userId)
                   .OrderByDescending(t => t.CreatedAt)
                   .ToListAsync(ct);

    public async Task<TaskItem?> GetByIdAsync(int id, int userId, CancellationToken ct = default)
        => await db.Tasks
                   .AsNoTracking()
                   .FirstOrDefaultAsync(t => t.Id == id && t.UserId == userId, ct);

    public async Task<TaskItem> CreateAsync(TaskItem task, CancellationToken ct = default)
    {
        task.CreatedAt = DateTime.UtcNow;
        task.UpdatedAt = DateTime.UtcNow;
        db.Tasks.Add(task);
        await db.SaveChangesAsync(ct);
        return task;
    }

    public async Task<TaskItem?> UpdateAsync(TaskItem task, CancellationToken ct = default)
    {
        // Re-fetch the tracked entity to avoid unintended field overwrites
        var existing = await db.Tasks
                                .FirstOrDefaultAsync(t => t.Id == task.Id && t.UserId == task.UserId, ct);
        if (existing is null) return null;

        existing.Title       = task.Title;
        existing.Description = task.Description;
        existing.Status      = task.Status;
        existing.DueDate     = task.DueDate;
        existing.UpdatedAt   = DateTime.UtcNow;

        await db.SaveChangesAsync(ct);
        return existing;
    }

    public async Task<bool> DeleteAsync(int id, int userId, CancellationToken ct = default)
    {
        // EF Core 7+ bulk delete — no round-trip load required
        var rows = await db.Tasks
                           .Where(t => t.Id == id && t.UserId == userId)
                           .ExecuteDeleteAsync(ct);
        return rows > 0;
    }

    public async Task<bool> ExistsAsync(int id, int userId, CancellationToken ct = default)
        => await db.Tasks.AnyAsync(t => t.Id == id && t.UserId == userId, ct);
}
