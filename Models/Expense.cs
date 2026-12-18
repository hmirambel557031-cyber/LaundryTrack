namespace LaundryTrack.Models;

/// <summary>
/// A branch expense with payment details and the staff member who first recorded it.
/// </summary>
public sealed record Expense(
    string Category,
    string Description,
    decimal Amount,
    DateTime Date,
    string Payee,
    string Method,
    string Reference,
    string RecordedBy)
{
    /// <summary>Unique database primary key identifier.</summary>
    public long Id { get; init; }

    /// <summary>Inventory movement that generated this expense, if it came from a stock-in.</summary>
    public long? InventoryTransactionId { get; init; }
}
