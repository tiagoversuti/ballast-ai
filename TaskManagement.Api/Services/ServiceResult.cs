namespace TaskManagement.Api.Services;

/// <summary>
/// Discriminated union returned by service methods.
/// Keeps flow-control errors out of exception handling.
/// </summary>
public sealed class ServiceResult<T>
{
    public T?     Value   { get; private init; }
    public string? Error  { get; private init; }
    public bool   IsSuccess => Error is null;

    public static ServiceResult<T> Ok(T value)           => new() { Value = value };
    public static ServiceResult<T> Fail(string error)    => new() { Error = error };
    public static ServiceResult<T> NotFound(string what) => Fail($"{what} not found.");
}
