namespace LaundryTrack.Models;

/// <summary>
/// Outcome of a domain operation: whether it succeeded plus a human-readable message
/// that the controller may surface to the user.
/// </summary>
public class OperationResult
{
    protected OperationResult(bool succeeded, string message)
    {
        Succeeded = succeeded;
        Message = message;
    }

    /// <summary>True when the operation completed successfully.</summary>
    public bool Succeeded { get; }

    /// <summary>True when the operation was rejected or failed.</summary>
    public bool Failed => !Succeeded;

    /// <summary>Explanation suitable for display in the UI (empty when nothing to report).</summary>
    public string Message { get; }

    /// <summary>Creates a successful result.</summary>
    public static OperationResult Ok(string message = "") => new(true, message);

    /// <summary>Creates a failed result carrying the validation or failure reason.</summary>
    public static OperationResult Fail(string message) => new(false, message);
}

/// <summary>
/// Outcome of a domain operation that produces a value on success.
/// </summary>
/// <typeparam name="T">Type of the produced value.</typeparam>
public sealed class OperationResult<T> : OperationResult
{
    private OperationResult(bool succeeded, T? value, string message) : base(succeeded, message)
        => Value = value;

    /// <summary>The produced value, or default when the operation failed.</summary>
    public T? Value { get; }

    /// <summary>Creates a successful result carrying <paramref name="value"/>.</summary>
    public static OperationResult<T> Ok(T value, string message = "") => new(true, value, message);

    /// <summary>Creates a failed result.</summary>
    public static new OperationResult<T> Fail(string message) => new(false, default, message);
}
