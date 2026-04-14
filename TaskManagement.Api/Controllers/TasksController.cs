using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using TaskManagement.Api.DTOs;
using TaskManagement.Api.Services;

namespace TaskManagement.Api.Controllers;

/// <summary>
/// Exposes CRUD operations on tasks scoped to the authenticated user.
/// All endpoints require a valid JWT bearer token.
/// </summary>
[ApiController]
[Authorize]
[Route("api/[controller]")]
[Produces("application/json")]
public sealed class TasksController(ITaskService taskService) : ControllerBase
{
    // ─── Helpers ───────────────────────────────────────────────────────────────

    /// <summary>Extracts the user ID from the JWT "sub" / NameIdentifier claim.</summary>
    private IActionResult? TryGetUserId(out int userId)
    {
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier)
               ?? User.FindFirstValue("sub");

        if (raw is null || !int.TryParse(raw, out userId))
        {
            userId = 0;
            return Unauthorized(new ProblemDetails
            {
                Title  = "Authentication required.",
                Status = StatusCodes.Status401Unauthorized
            });
        }
        return null;
    }

    // ─── GET /api/tasks ────────────────────────────────────────────────────────

    /// <summary>Returns all tasks belonging to the authenticated user.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<TaskDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetAll(CancellationToken ct)
    {
        if (TryGetUserId(out var userId) is { } err) return err;

        var result = await taskService.GetTasksAsync(userId, ct);
        return Ok(result.Value);
    }

    // ─── GET /api/tasks/{id} ───────────────────────────────────────────────────

    /// <summary>Returns a single task by ID. Returns 404 if not found or not owned by the caller.</summary>
    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(TaskDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetById(int id, CancellationToken ct)
    {
        if (TryGetUserId(out var userId) is { } err) return err;

        var result = await taskService.GetTaskAsync(id, userId, ct);
        return result.IsSuccess
            ? Ok(result.Value)
            : NotFound(new ProblemDetails { Title = result.Error, Status = 404 });
    }

    // ─── POST /api/tasks ───────────────────────────────────────────────────────

    /// <summary>Creates a new task for the authenticated user. Returns 201 with the created resource.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(TaskDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Create([FromBody] CreateTaskRequest request, CancellationToken ct)
    {
        if (TryGetUserId(out var userId) is { } err) return err;

        var result = await taskService.CreateTaskAsync(request, userId, ct);
        if (!result.IsSuccess)
            return BadRequest(new ProblemDetails { Title = result.Error, Status = 400 });

        // 201 Created with a Location header pointing to the new resource
        return CreatedAtAction(nameof(GetById), new { id = result.Value!.Id }, result.Value);
    }

    // ─── PUT /api/tasks/{id} ───────────────────────────────────────────────────

    /// <summary>
    /// Updates an existing task (partial update — omit fields to leave them unchanged).
    /// Returns 200 with the updated resource, 400 for validation failures, 404 if not found.
    /// </summary>
    [HttpPut("{id:int}")]
    [ProducesResponseType(typeof(TaskDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Update(int id, [FromBody] UpdateTaskRequest request, CancellationToken ct)
    {
        if (TryGetUserId(out var userId) is { } err) return err;

        var result = await taskService.UpdateTaskAsync(id, request, userId, ct);

        return result.IsSuccess
            ? Ok(result.Value)
            : result.Error!.Contains("not found", StringComparison.OrdinalIgnoreCase)
                ? NotFound(new ProblemDetails { Title = result.Error, Status = 404 })
                : BadRequest(new ProblemDetails { Title = result.Error, Status = 400 });
    }

    // ─── DELETE /api/tasks/{id} ────────────────────────────────────────────────

    /// <summary>Permanently deletes a task. Returns 204 No Content on success, 404 if not found.</summary>
    [HttpDelete("{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        if (TryGetUserId(out var userId) is { } err) return err;

        var result = await taskService.DeleteTaskAsync(id, userId, ct);
        return result.IsSuccess
            ? NoContent()
            : NotFound(new ProblemDetails { Title = result.Error, Status = 404 });
    }
}
