using LaundryTrack.Models.Requests;

namespace LaundryTrack.Services;

/// <summary>
/// Domain service for inventory: item definitions, deactivation/archival and
/// stock movement auditing.
/// </summary>
public sealed class InventoryService(LaundryDatabase database)
{
    private const int MaxItemNameLength = 80;
    private const int MaxCategoryLength = 50;
    private const int MaxUnitLength = 24;
    private const string ActiveStatus = "Active";

    /// <summary>
    /// Validates inventory item fields, including name uniqueness.
    /// </summary>
    /// <param name="request">Item details submitted from the form.</param>
    /// <param name="existing">The loaded inventory, used for the duplicate check.</param>
    /// <returns>A failure result describing the first invalid field, or a success result.</returns>
    public OperationResult ValidateItem(InventoryItemRequest request, IReadOnlyList<InventoryItem> existing)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Length > MaxItemNameLength ||
            string.IsNullOrWhiteSpace(request.Category) || request.Category.Length > MaxCategoryLength ||
            string.IsNullOrWhiteSpace(request.Unit) || request.Unit.Length > MaxUnitLength ||
            request.ReorderLevel < 0 || request.UnitCost < 0 || request.UnitCost > 9_999_999_999.99m)
        {
            return OperationResult.Fail(
                "Enter an item name, category, unit, non-negative stock threshold, and valid purchase cost.");
        }

        if (existing.Any(x => x.Name.Equals(request.Name, StringComparison.OrdinalIgnoreCase) &&
                              x.Id != (request.OriginalId ?? 0)))
        {
            return OperationResult.Fail("An inventory item with that name already exists.");
        }

        return OperationResult.Ok();
    }

    /// <summary>
    /// Creates or updates an inventory item definition.
    /// </summary>
    /// <param name="request">Validated item details.</param>
    /// <returns>The saved item, or a failure result when persistence fails.</returns>
    public async Task<OperationResult<InventoryItem>> SaveItemAsync(InventoryItemRequest request, long? branchId)
    {
        var item = new InventoryItem(
            request.Name,
            request.Category,
            request.Unit,
            request.Quantity,
            request.ReorderLevel,
            request.Status)
        {
            Id = request.OriginalId ?? 0,
            UnitCost = request.UnitCost
        };

        try
        {
            var id = await database.SaveInventoryItemAsync(request.OriginalId, item, branchId);

            return OperationResult<InventoryItem>.Ok(
                item with { Id = id },
                request.OriginalId is null
                    ? "Inventory item added. Record a stock-in movement to enter its starting quantity."
                    : "Inventory item updated.");
        }
        catch (Exception ex)
        {
            return OperationResult<InventoryItem>.Fail($"Could not save inventory item: {ex.Message}");
        }
    }

    /// <summary>
    /// Marks an item inactive while keeping its balance and movement history.
    /// </summary>
    /// <param name="itemId">Database id of the item.</param>
    public async Task<OperationResult> DeactivateAsync(long itemId, long? branchId)
    {
        await database.DeactivateInventoryItemAsync(itemId, branchId);
        return OperationResult.Ok("Inventory item deactivated; its records were retained.");
    }

    /// <summary>
    /// Archives an item so it disappears from the active inventory list.
    /// </summary>
    /// <param name="itemId">Database id of the item.</param>
    public async Task<OperationResult> ArchiveAsync(long itemId, long? branchId)
    {
        await database.ArchiveInventoryItemAsync(itemId, branchId);
        return OperationResult.Ok("Inventory item archived. Its balance and movement history were kept.");
    }

    /// <summary>
    /// Finds the active inventory item a movement refers to.
    /// </summary>
    /// <param name="request">Stock movement details.</param>
    /// <param name="items">The loaded inventory.</param>
    /// <returns>The matching active item, or null when it is missing or inactive.</returns>
    public InventoryItem? ResolveActiveItem(StockMovementRequest request, IReadOnlyList<InventoryItem> items) =>
        items.FirstOrDefault(x => x.Id == request.ItemId && x.Status == ActiveStatus);

    /// <summary>
    /// Validates a stock movement request.
    /// </summary>
    /// <param name="request">Stock movement details.</param>
    /// <param name="item">The resolved active item, or null when none matched.</param>
    /// <returns>A failure result describing the invalid input, or a success result.</returns>
    public OperationResult ValidateMovement(StockMovementRequest request, InventoryItem? item)
    {
        if (item is null || request.Quantity <= 0 || request.Direction is not ("IN" or "OUT"))
            return OperationResult.Fail("Choose an active item and enter a quantity greater than zero.");

        if (request.TotalPurchaseCost is < 0 or > 9_999_999_999.99m)
            return OperationResult.Fail("Enter a non-negative purchase cost.");

        return OperationResult.Ok();
    }

    /// <summary>
    /// Records a stock movement, updates stock on hand, and returns any auto-created stock-in expense.
    /// </summary>
    /// <param name="request">Validated movement details.</param>
    /// <param name="item">The item receiving the movement.</param>
    /// <param name="username">Username of the staff member recording the movement.</param>
    /// <param name="branchId">Active branch identifier.</param>
    /// <returns>The recorded movement plus any auto-created expense, or a failure result.</returns>
    public async Task<OperationResult<StockMovementOutcome>> RecordMovementAsync(
        StockMovementRequest request,
        InventoryItem item,
        string username,
        long? branchId)
    {
        try
        {
            var outcome = await database.RecordInventoryMovementAsync(
                item.Id,
                request.Direction,
                request.Quantity,
                request.Reason,
                username,
                branchId,
                request.TotalPurchaseCost,
                request.PaymentMethod);

            var message = outcome.AutoExpense is not null
                ? $"Stock in recorded for {item.Name}; ₱{outcome.AutoExpense.Amount:N2} added to Expenses."
                : $"{(request.Direction == "IN" ? "Stock in" : "Stock out")} recorded for {item.Name}.";

            return OperationResult<StockMovementOutcome>.Ok(outcome, message);
        }
        catch (Exception ex)
        {
            return OperationResult<StockMovementOutcome>.Fail(ex.Message);
        }
    }
}
