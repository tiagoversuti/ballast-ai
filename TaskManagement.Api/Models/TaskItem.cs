using System.ComponentModel.DataAnnotations;

namespace TaskManagement.Api.Models;

/// <summary>
/// Core domain entity representing a task owned by a user.
/// Named TaskItem to avoid collision with System.Threading.Tasks.Task.
/// </summary>
public sealed class TaskItem
{
    public int Id { get; set; }

    [Required, MaxLength(200)]
    public string Title { get; set; } = string.Empty;

    [MaxLength(2000)]
    public string? Description { get; set; }

    public TaskStatus Status { get; set; } = TaskStatus.Todo;

    public DateTime? DueDate { get; set; }

    // Foreign key — enforces user ownership at the data layer
    [Required]
    public int UserId { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
