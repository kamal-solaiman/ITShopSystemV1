using ITShopSystemV1.Core.Enums;

namespace ITShopSystemV1.Core.Models;

/// <summary>
/// Standardized outcome wrapper for service operations across modules.
/// </summary>
public class OperationResult
{
    public OperationStatus Status { get; init; }
    public string Message { get; init; } = string.Empty;
    public Exception? Exception { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();

    public bool IsSuccess => Status is OperationStatus.Success or OperationStatus.PartialSuccess;

    public static OperationResult Ok(string message = "") =>
        new() { Status = OperationStatus.Success, Message = message };

    public static OperationResult Fail(string message, Exception? exception = null) =>
        new() { Status = OperationStatus.Failed, Message = message, Exception = exception };

    public static OperationResult Cancelled(string message = "Operation cancelled.") =>
        new() { Status = OperationStatus.Cancelled, Message = message };
}

public sealed class OperationResult<T> : OperationResult
{
    public T? Value { get; init; }

    public static OperationResult<T> Ok(T value, string message = "") =>
        new() { Status = OperationStatus.Success, Value = value, Message = message };

    public static new OperationResult<T> Fail(string message, Exception? exception = null) =>
        new() { Status = OperationStatus.Failed, Message = message, Exception = exception };

    public static new OperationResult<T> Cancelled(string message = "Operation cancelled.") =>
        new() { Status = OperationStatus.Cancelled, Message = message };
}
