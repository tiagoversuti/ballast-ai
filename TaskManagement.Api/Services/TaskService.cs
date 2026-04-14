using TaskManagement.Api.DTOs;
using TaskManagement.Api.Models;
using TaskManagement.Api.Repositories;

namespace TaskManagement.Api.Services;

/// <summary>
/// Owns all business rules for tasks:
/// - Status transition validation
/// - Due-date sanity checks
/// - Mapping between DTOs and domain entities
/// </summary>
public sealed class TaskService(ITaskRepository repository, ILogger<TaskService> logger)
    : ITaskService
{
    // ─── Read ──────────────────────────────────────────────────────────────────

    public async Task<ServiceResult<IReadOnlyList<TaskDto>>> GetTasksAsync(
        int userId, CancellationToken ct = default)
    {
        var tasks = await repository.GetByUserIdAsync(userId, ct);
        return ServiceResult<IReadOnlyList<TaskDto>>.Ok(tasks.Select(t => t.ToDto()).ToList());
    }

    public async Task<ServiceResult<TaskDto>> GetTaskAsync(
        int id, int userId, CancellationToken ct = default)
    {
        var task = await repository.GetByIdAsync(id, userId, ct);
        return task is null
            ? ServiceResult<TaskDto>.NotFound($"Task {id}")
            : ServiceResult<TaskDto>.Ok(task.ToDto());
    }

    // ─── Write ─────────────────────────────────────────────────────────────────

    public async Task<ServiceResult<TaskDto>> CreateTaskAsync(
        CreateTaskRequest request, int userId, CancellationToken ct = default)
    {
        if (request.DueDate.HasValue && request.DueDate.Value.ToUniversalTime() < DateTime.UtcNow)
            return ServiceResult<TaskDto>.Fail("Due date cannot be in the past.");

        var status = ParseStatus(request.Status) ?? Models.TaskStatus.Todo;

        var task = new TaskItem
        {
            Title       = request.Title.Trim(),
            Description = request.Description?.Trim(),
            Status      = status,
            DueDate     = request.DueDate?.ToUniversalTime(),
            UserId      = userId
        };

        var created = await repository.CreateAsync(task, ct);
        logger.LogInformation("Task {TaskId} created for user {UserId}", created.Id, userId);
        return ServiceResult<TaskDto>.Ok(created.ToDto());
    }

    public async Task<ServiceResult<TaskDto>> UpdateTaskAsync(
        int id, UpdateTaskRequest request, int userId, CancellationToken ct = default)
    {
        var existing = await repository.GetByIdAsync(id, userId, ct);
        if (existing is null)
            return ServiceResult<TaskDto>.NotFound($"Task {id}");

        if (request.DueDate.HasValue && request.DueDate.Value.ToUniversalTime() < DateTime.UtcNow)
            return ServiceResult<TaskDto>.Fail("Due date cannot be in the past.");

        if (request.Status is not null)
        {
            var newStatus = ParseStatus(request.Status);
            if (newStatus is null)
                return ServiceResult<TaskDto>.Fail(
                    $"Invalid status '{request.Status}'. Valid values: Todo, InProgress, Done, Cancelled.");

            if (!IsValidTransition(existing.Status, newStatus.Value))
                return ServiceResult<TaskDto>.Fail(
                    $"Cannot transition from '{existing.Status}' to '{newStatus.Value}'.");

            existing.Status = newStatus.Value;
        }

        // Apply partial updates — only override fields that were explicitly provided
        if (request.Title       is not null) existing.Title       = request.Title.Trim();
        if (request.Description is not null) existing.Description = request.Description.Trim();
        if (request.DueDate     is not null) existing.DueDate     = request.DueDate.Value.ToUniversalTime();

        var updated = await repository.UpdateAsync(existing, ct);
        logger.LogInformation("Task {TaskId} updated by user {UserId}", id, userId);
        return ServiceResult<TaskDto>.Ok(updated!.ToDto());
    }

    public async Task<ServiceResult<bool>> DeleteTaskAsync(
        int id, int userId, CancellationToken ct = default)
    {
        var deleted = await repository.DeleteAsync(id, userId, ct);
        if (!deleted)
            return ServiceResult<bool>.NotFound($"Task {id}");

        logger.LogInformation("Task {TaskId} deleted by user {UserId}", id, userId);
        return ServiceResult<bool>.Ok(true);
    }

    // ─── Helpers ───────────────────────────────────────────────────────────────

    private static Models.TaskStatus? ParseStatus(string? raw) =>
        Enum.TryParse<Models.TaskStatus>(raw, ignoreCase: true, out var parsed) ? parsed : null;

    /// <summary>
    /// Business rule: completed or cancelled tasks cannot be re-opened.
    /// Adjust to match your domain requirements.
    /// </summary>
    private static bool IsValidTransition(Models.TaskStatus from, Models.TaskStatus to) =>
        (from, to) switch
        {
            _ when from == to                                         => true,
            (Models.TaskStatus.Cancelled, _)                         => false,
            (Models.TaskStatus.Done, Models.TaskStatus.Cancelled)    => true,
            (Models.TaskStatus.Done, _)                              => false,
            _                                                        => true
        };
}
