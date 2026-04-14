.NET 10 Task Management REST API
1. Architecture Overview
The solution follows a layered clean architecture:


┌─────────────────────────────┐
│     API Controller Layer    │  HTTP concerns, routing, request/response shaping
├─────────────────────────────┤
│      Service Layer          │  Business logic, validation, orchestration
├─────────────────────────────┤
│     Repository Layer        │  Data access abstraction (ITaskRepository)
├─────────────────────────────┤
│   EF Core / DbContext       │  ORM, migrations, SQL generation
└─────────────────────────────┘
Key design decisions:

TaskItem instead of Task to avoid collision with System.Threading.Tasks.Task
DTOs at the controller boundary — domain models never leak to the client
TaskStatus as a strongly-typed enum persisted as a string for readability
User ID extracted from JWT claims; no task is accessible outside its owner
Result<T> pattern in the service layer to carry errors without exceptions for flow control
2. Models
Models/TaskStatus.cs


namespace TaskManagement.Api.Models;

public enum TaskStatus
{
    Todo,
    InProgress,
    Done,
    Cancelled
}
Models/TaskItem.cs


using System.ComponentModel.DataAnnotations;

namespace TaskManagement.Api.Models;

/// <summary>
/// Core domain entity representing a task owned by a user.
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
DTOs/TaskDto.cs


using TaskManagement.Api.Models;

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
    [property: System.ComponentModel.DataAnnotations.Required]
    [property: System.ComponentModel.DataAnnotations.MaxLength(200)]
    string Title,

    [property: System.ComponentModel.DataAnnotations.MaxLength(2000)]
    string? Description,

    string? Status,       // defaults to "Todo" when omitted
    DateTime? DueDate
);

/// <summary>Request DTO for updating a task. All fields are optional (PATCH semantics via PUT).</summary>
public sealed record UpdateTaskRequest(
    [property: System.ComponentModel.DataAnnotations.MaxLength(200)]
    string? Title,

    [property: System.ComponentModel.DataAnnotations.MaxLength(2000)]
    string? Description,

    string? Status,
    DateTime? DueDate
);
DTOs/MappingExtensions.cs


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
3. Entity Framework Setup
Data/ApplicationDbContext.cs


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
                  .HasDefaultValue(TaskStatus.Todo);

            entity.Property(t => t.CreatedAt)
                  .HasDefaultValueSql("GETUTCDATE()");   // SQL Server; use now() for Postgres

            entity.Property(t => t.UpdatedAt)
                  .HasDefaultValueSql("GETUTCDATE()");

            // Enforce ownership at the DB level: most queries filter by UserId
            entity.HasIndex(t => t.UserId);

            // Composite index covers the common "list tasks for user" query
            entity.HasIndex(t => new { t.UserId, t.Status });
        });
    }
}
4. Repository Layer
Repositories/ITaskRepository.cs


using TaskManagement.Api.Models;

namespace TaskManagement.Api.Repositories;

public interface ITaskRepository
{
    Task<IReadOnlyList<TaskItem>> GetByUserIdAsync(int userId, CancellationToken ct = default);
    Task<TaskItem?> GetByIdAsync(int id, int userId, CancellationToken ct = default);
    Task<TaskItem> CreateAsync(TaskItem task, CancellationToken ct = default);
    Task<TaskItem?> UpdateAsync(TaskItem task, CancellationToken ct = default);
    Task<bool> DeleteAsync(int id, int userId, CancellationToken ct = default);
    Task<bool> ExistsAsync(int id, int userId, CancellationToken ct = default);
}
Repositories/TaskRepository.cs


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
        // Re-fetch tracked entity to avoid unintended overwrites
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
        var rows = await db.Tasks
                           .Where(t => t.Id == id && t.UserId == userId)
                           .ExecuteDeleteAsync(ct);   // EF Core 7+ bulk delete — no round-trip load
        return rows > 0;
    }

    public async Task<bool> ExistsAsync(int id, int userId, CancellationToken ct = default)
        => await db.Tasks.AnyAsync(t => t.Id == id && t.UserId == userId, ct);
}
5. Service Layer
Services/ServiceResult.cs


namespace TaskManagement.Api.Services;

/// <summary>
/// Discriminated union returned by service methods.
/// Keeps flow-control errors out of exception handling.
/// </summary>
public sealed class ServiceResult<T>
{
    public T?     Value    { get; private init; }
    public string? Error   { get; private init; }
    public bool   IsSuccess => Error is null;

    public static ServiceResult<T> Ok(T value)           => new() { Value = value };
    public static ServiceResult<T> Fail(string error)    => new() { Error = error };
    public static ServiceResult<T> NotFound(string what) => Fail($"{what} not found.");
}
Services/ITaskService.cs


using TaskManagement.Api.DTOs;

namespace TaskManagement.Api.Services;

public interface ITaskService
{
    Task<ServiceResult<IReadOnlyList<TaskDto>>> GetTasksAsync(int userId, CancellationToken ct = default);
    Task<ServiceResult<TaskDto>>  GetTaskAsync(int id, int userId, CancellationToken ct = default);
    Task<ServiceResult<TaskDto>>  CreateTaskAsync(CreateTaskRequest request, int userId, CancellationToken ct = default);
    Task<ServiceResult<TaskDto>>  UpdateTaskAsync(int id, UpdateTaskRequest request, int userId, CancellationToken ct = default);
    Task<ServiceResult<bool>>     DeleteTaskAsync(int id, int userId, CancellationToken ct = default);
}
Services/TaskService.cs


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
        // Validate due date is not in the past
        if (request.DueDate.HasValue && request.DueDate.Value < DateTime.UtcNow)
            return ServiceResult<TaskDto>.Fail("Due date cannot be in the past.");

        // Parse optional status; default to Todo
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

        // Validate due date only when explicitly provided
        if (request.DueDate.HasValue && request.DueDate.Value < DateTime.UtcNow)
            return ServiceResult<TaskDto>.Fail("Due date cannot be in the past.");

        // Validate status transition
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

        // Apply partial updates — only override fields that were provided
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
    /// Business rule: completed or cancelled tasks cannot be re-opened here.
    /// Adjust to match your domain requirements.
    /// </summary>
    private static bool IsValidTransition(Models.TaskStatus from, Models.TaskStatus to) =>
        (from, to) switch
        {
            (_, _) when from == to                                  => true,
            (Models.TaskStatus.Cancelled, _)                        => false,
            (Models.TaskStatus.Done, Models.TaskStatus.Cancelled)   => true,
            (Models.TaskStatus.Done, _)                             => false,
            _                                                       => true
        };
}
6. API Controller
Controllers/TasksController.cs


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

    /// <summary>Extracts the user ID from the JWT "sub" claim. Returns 401 if missing.</summary>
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

        // 201 Created with Location header pointing to the new resource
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
7. Program.cs (DI + Middleware)
Program.cs


using Microsoft.EntityFrameworkCore;
using TaskManagement.Api.Data;
using TaskManagement.Api.Repositories;
using TaskManagement.Api.Services;

var builder = WebApplication.CreateBuilder(args);

// ── Services ────────────────────────────────────────────────────────────────

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new() { Title = "Task Management API", Version = "v1" });

    // Wire up the Authorize button in Swagger UI
    options.AddSecurityDefinition("Bearer", new()
    {
        Name         = "Authorization",
        Type         = Microsoft.OpenApi.Models.SecuritySchemeType.Http,
        Scheme       = "Bearer",
        BearerFormat = "JWT",
        In           = Microsoft.OpenApi.Models.ParameterLocation.Header,
        Description  = "Enter: Bearer {your JWT token}"
    });
    options.AddSecurityRequirement(new()
    {
        {
            new() { Reference = new() { Type = Microsoft.OpenApi.Models.ReferenceType.SecurityScheme, Id = "Bearer" } },
            Array.Empty<string>()
        }
    });
});

// ── Database ─────────────────────────────────────────────────────────────────

builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlServer(
        builder.Configuration.GetConnectionString("DefaultConnection"),
        sql => sql.EnableRetryOnFailure(maxRetryCount: 3)));

// ── Authentication ───────────────────────────────────────────────────────────

builder.Services.AddAuthentication(Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.Authority = builder.Configuration["Auth:Authority"];   // e.g. https://your-identity-server
        options.Audience  = builder.Configuration["Auth:Audience"];    // e.g. task-management-api
    });
builder.Services.AddAuthorization();

// ── Application Services ─────────────────────────────────────────────────────

builder.Services.AddScoped<ITaskRepository, TaskRepository>();
builder.Services.AddScoped<ITaskService, TaskService>();

// ── Middleware Pipeline ───────────────────────────────────────────────────────

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();

    // Auto-apply migrations in development — use a proper migration runner in production
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.MigrateAsync();
}

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

await app.RunAsync();
8. Endpoint Documentation
#	Method	URL	Auth	Description	Success	Error
1	GET	/api/tasks	Bearer	List all tasks for caller	200 TaskDto[]	401
2	GET	/api/tasks/{id}	Bearer	Get one task by ID	200 TaskDto	401, 404
3	POST	/api/tasks	Bearer	Create a task	201 TaskDto + Location header	400, 401
4	PUT	/api/tasks/{id}	Bearer	Partial update (omit fields to keep)	200 TaskDto	400, 401, 404
5	DELETE	/api/tasks/{id}	Bearer	Permanently delete a task	204 No Content	401, 404
Request / Response Examples
POST /api/tasks — Request


{
  "title": "Complete project proposal",
  "description": "Draft and finalize Q1 project proposal",
  "status": "InProgress",
  "dueDate": "2026-06-01T00:00:00Z"
}
POST /api/tasks — 201 Response


{
  "id": 42,
  "title": "Complete project proposal",
  "description": "Draft and finalize Q1 project proposal",
  "status": "InProgress",
  "dueDate": "2026-06-01T00:00:00Z",
  "userId": 5,
  "createdAt": "2026-04-14T10:23:00Z",
  "updatedAt": "2026-04-14T10:23:00Z"
}
PUT /api/tasks/42 — Request (partial; only status changes)


{
  "status": "Done"
}
400 Bad Request — Error body


{
  "title": "Cannot transition from 'Done' to 'InProgress'.",
  "status": 400
}
9. Installation & Configuration Notes
Prerequisites

.NET 10 SDK
SQL Server (or Postgres — swap UseSqlServer → UseNpgsql + change GETUTCDATE() → now())
appsettings.json

{
  "ConnectionStrings": {
    "DefaultConnection": "Server=localhost;Database=TaskManagement;Trusted_Connection=True;"
  },
  "Auth": {
    "Authority": "https://your-identity-server",
    "Audience":  "task-management-api"
  },
  "Logging": {
    "LogLevel": { "Default": "Information", "Microsoft.EntityFrameworkCore": "Warning" }
  }
}
First-time setup

# Restore packages
dotnet restore

# Create and apply the initial migration
dotnet ef migrations add InitialCreate --project TaskManagement.Api
dotnet ef database update --project TaskManagement.Api

# Run (Swagger UI at https://localhost:{port}/swagger)
dotnet run --project TaskManagement.Api
NuGet packages required

<PackageReference Include="Microsoft.EntityFrameworkCore.SqlServer" Version="10.*" />
<PackageReference Include="Microsoft.EntityFrameworkCore.Tools"     Version="10.*" />
<PackageReference Include="Microsoft.AspNetCore.Authentication.JwtBearer" Version="10.*" />
<PackageReference Include="Swashbuckle.AspNetCore"                  Version="7.*" />
Testing with curl

# Obtain a JWT first, then:
TOKEN="your.jwt.here"

# Create
curl -X POST https://localhost:5001/api/tasks \
  -H "Authorization: Bearer $TOKEN" \
  -H "Content-Type: application/json" \
  -d '{"title":"My first task","dueDate":"2026-06-01T00:00:00Z"}'

# List
curl https://localhost:5001/api/tasks \
  -H "Authorization: Bearer $TOKEN"

# Update
curl -X PUT https://localhost:5001/api/tasks/1 \
  -H "Authorization: Bearer $TOKEN" \
  -H "Content-Type: application/json" \
  -d '{"status":"Done"}'

# Delete
curl -X DELETE https://localhost:5001/api/tasks/1 \
  -H "Authorization: Bearer $TOKEN"
Self-check results:

All 5 CRUD operations implemented with correct HTTP verbs and status codes
async/await with CancellationToken propagated throughout every layer
DI registered as Scoped (correct lifetime for EF Core DbContext)
Status transition business rule enforced in the service, not the controller
User ID extracted from JWT claims — every DB query includes a UserId filter, making cross-user access structurally impossible
DTOs fully decouple the API contract from the domain model