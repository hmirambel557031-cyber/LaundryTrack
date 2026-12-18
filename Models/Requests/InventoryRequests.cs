namespace LaundryTrack.Models.Requests;

/// <summary>
/// Inventory supply item details submitted from the inventory item form.
/// </summary>
/// <param name="OriginalId">Database id when editing an existing item; null when creating.</param>
/// <param name="Name">Item name.</param>
/// <param name="Category">Item category.</param>
/// <param name="Unit">Measurement unit.</param>
/// <param name="Quantity">Current on-hand balance (preserved from the existing item).</param>
/// <param name="ReorderLevel">Low-stock warning threshold.</param>
/// <param name="Status">"Active" or "Inactive".</param>
/// <param name="UnitCost">Unit purchase cost in Philippine Pesos.</param>
public sealed record InventoryItemRequest(
    long? OriginalId,
    string Name,
    string Category,
    string Unit,
    decimal Quantity,
    decimal ReorderLevel,
    string Status,
    decimal UnitCost);

/// <summary>
/// A stock-in or stock-out movement submitted from the stock movement form.
/// </summary>
/// <param name="ItemId">Inventory item receiving the movement.</param>
/// <param name="Direction">"IN" for restock, "OUT" for consumption.</param>
/// <param name="Quantity">Quantity to move (must be greater than zero).</param>
/// <param name="Reason">Audit reason for the movement.</param>
/// <param name="TotalPurchaseCost">Optional total purchase cost for stock-in auto-expense creation.</param>
/// <param name="PaymentMethod">Payment method recorded on the auto-created expense.</param>
public sealed record StockMovementRequest(
    long ItemId,
    string Direction,
    decimal Quantity,
    string Reason,
    decimal? TotalPurchaseCost = null,
    string PaymentMethod = "Cash");

/// <summary>
/// Result of persisting an inventory movement, including any auto-detected stock-in expense.
/// </summary>
public sealed record StockMovementOutcome(InventoryMovement Movement, Expense? AutoExpense);
