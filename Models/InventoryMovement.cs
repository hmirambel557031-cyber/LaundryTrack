namespace LaundryTrack.Models;

/// <summary>
/// Records an immutable inventory stock adjustment transaction (Stock In or Stock Out) with audit trail details.
/// </summary>
/// <param name="ItemId">Foreign key ID referencing the affected InventoryItem.</param>
/// <param name="ItemName">Snapshot name of the inventory item at the time of movement.</param>
/// <param name="Direction">Transaction direction: "IN" (restock) or "OUT" (consumption/loss).</param>
/// <param name="Quantity">The quantity adjusted in this transaction.</param>
/// <param name="Reason">Staff memo or audit reason (e.g., "Supplier restock", "Batch wash", "Damaged").</param>
/// <param name="User">Username or display name of the staff member who logged the movement.</param>
/// <param name="Date">Timestamp when the adjustment took place.</param>
public sealed record InventoryMovement(long ItemId, string ItemName, string Direction, decimal Quantity, string Reason, string User, DateTime Date)
{
    /// <summary>Unique database primary key identifier.</summary>
    public long Id { get; init; }
}
