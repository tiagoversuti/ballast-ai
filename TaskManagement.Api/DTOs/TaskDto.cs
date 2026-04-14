using System.ComponentModel.DataAnnotations;

namespace TaskManagement.Api.DTOs;

/// <summary>Response DTO — the shape returned to API consumers.</summary>
public sealed record TaskDto(
    int Id,
    string Title,
    string? Description,
    string Status,
    DateTime? DueDate,
    int UserId,
    DateTime CreatedAt,
    DateTime UpdatedAt
);

/// <summary>Request DTO for creating a task. Title is the only required field.</summary>
public sealed record CreateTaskRequest(
    [property: Required]
    [property: MaxLength(200)]
    string Title,

    [property: MaxLength(2000)]
    string? Description,

    string? Status,      // defaults to "Todo" when omitted
    DateTime? DueDate
);

/// <summary>Request DTO for updating a task. All fields are optional (PATCH semantics via PUT).</summary>
public sealed record UpdateTaskRequest(
    [property: MaxLength(200)]
    string? Title,

    [property: MaxLength(2000)]
    string? Description,

    string? Status,
    DateTime? DueDate
);
