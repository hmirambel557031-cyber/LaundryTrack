namespace LaundryTrack.Models;

/// <summary>
/// Represents a financial payment transaction credited toward a laundry job order.
/// </summary>
/// <param name="Tag">Job order tracking tag this payment is applied to (e.g., "LT-1049").</param>
/// <param name="Amount">Monetary amount paid in Philippine Pesos (₱).</param>
/// <param name="Method">Payment method utilized (e.g., "Cash", "GCash", "Maya", "Bank Transfer").</param>
/// <param name="Date">Timestamp when the transaction was received and processed.</param>
public sealed record Payment(string Tag, decimal Amount, string Method, DateTime Date)
{
    /// <summary>Unique database primary key identifier.</summary>
    public long Id { get; init; }
}
