using TaskManagement.Api.Models;

namespace TaskManagement.Api.DTOs;

/// <summary>Keeps mapping logic out of controllers and services.</summary>
public static class MappingExtensions
{
    public static TaskDto ToDto(this TaskItem task) => new(
        task.Id,
        task.Title,
        task.Description,
        task.Status.ToString(),
        task.DueDate,
        task.UserId,
        task.CreatedAt,
        task.UpdatedAt
    );
}
