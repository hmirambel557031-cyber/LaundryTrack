namespace LaundryTrack.Models;

/// <summary>
/// Represents a tracked shop supply, chemical, or consumable item (e.g., detergent powder, fabric softener, plastic packaging).
/// </summary>
/// <param name="Name">Descriptive name of the inventory item.</param>
/// <param name="Category">Inventory category (e.g., "Detergent", "Fabric Care", "Packaging").</param>
/// <param name="Unit">Measurement unit for the stock (e.g., "kg", "liters", "pcs", "boxes").</param>
/// <param name="Quantity">Current real-time stock balance on hand.</param>
/// <param name="ReorderLevel">Low-stock warning threshold triggering alert badges.</param>
/// <param name="Status">Item status: "Active" or "Inactive".</param>
public sealed record InventoryItem(string Name, string Category, string Unit, decimal Quantity, decimal ReorderLevel, string Status)
{
    /// <summary>Unique database primary key identifier.</summary>
    public long Id { get; init; }

    /// <summary>Unit purchase cost in Philippine Pesos.</summary>
    public decimal UnitCost { get; init; }
}
