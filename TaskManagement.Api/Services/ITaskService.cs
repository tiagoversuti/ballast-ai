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
