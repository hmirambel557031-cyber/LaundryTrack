using LaundryTrack.Views.Modals;
using LaundryTrack.Models.Requests;
using LaundryTrack.Services;

namespace LaundryTrack.Controllers;

/// <summary>
/// MVC Controller handling inventory item definitions, deactivation/archival,
/// and stock-in / stock-out movement workflows.
/// </summary>
public sealed class InventoryController(
    AppState state,
    AppController app,
    InventoryService inventoryService)
{
    // =========================================================================
    // Inventory Items
    // =========================================================================

    /// <summary>Opens the New Inventory Item modal for Owner/Admin users.</summary>
    public void OpenNewItem()
    {
        if (!state.CanManageOperations || !state.CanOpen("inventory") || !state.CurrentBranchId.HasValue)
        {
            app.Notify("Only the owner/admin can add inventory items.");
            return;
        }
        state.EditingInventoryItem = null;
        state.Modal = "inventory-item";
    }

    /// <summary>Opens the Edit Inventory Item modal populated with the selected item.</summary>
    public void OpenEditItem(InventoryItem item)
    {
        if (!state.CanManageOperations || !state.CanOpen("inventory") ||
            !state.InventoryItems.Any(candidate => candidate.Id == item.Id))
            return;
        state.EditingInventoryItem = item;
        state.Modal = "inventory-item";
    }

    /// <summary>Validates and saves an inventory item (confirming edits first).</summary>
    public async Task SaveItemAsync(InventoryItemModal.InventoryItemSaveArgs args)
    {
        if (!state.CanManageOperations || !state.CanOpen("inventory") || !state.CurrentBranchId.HasValue)
        {
            app.Notify("Only the owner/admin can manage inventory items.");
            return;
        }

        var request = new InventoryItemRequest(
            args.Original?.Id,
            args.Name,
            args.Category,
            args.Unit,
            args.Original?.Quantity ?? 0,
            args.ReorderLevel,
            args.Status,
            args.UnitCost);

        var validation = inventoryService.ValidateItem(request, state.InventoryItems);
        if (validation.Failed)
        {
            app.Notify(validation.Message);
            return;
        }

        if (args.Original is not null)
        {
            app.AskConfirmation(
                "INVENTORY",
                $"Save changes to {args.Original.Name}?",
                "These item details will be used for stock tracking.",
                "Save changes",
                () => PersistItemAsync(request, isNew: false));
            return;
        }

        await PersistItemAsync(request, isNew: true);
    }

    /// <summary>Queues a confirmation dialog to mark an inventory item inactive.</summary>
    public Task DeactivateItemAsync(InventoryItem item)
    {
        if (!state.CanManageOperations || !state.CanOpen("inventory") ||
            !state.InventoryItems.Any(candidate => candidate.Id == item.Id))
            return Task.CompletedTask;
        state.PendingInventoryConfirmation = new AppState.InventoryConfirmation(item, Archive: false);
        return Task.CompletedTask;
    }

    /// <summary>Queues a confirmation dialog to archive an inventory item.</summary>
    public Task DeleteItemAsync(InventoryItem item)
    {
        if (!state.CanManageOperations || !state.CanOpen("inventory") ||
            !state.InventoryItems.Any(candidate => candidate.Id == item.Id))
            return Task.CompletedTask;
        state.PendingInventoryConfirmation = new AppState.InventoryConfirmation(item, Archive: true);
        return Task.CompletedTask;
    }

    /// <summary>Dismisses the pending inventory deactivation/archival confirmation.</summary>
    public void CancelInventoryConfirmation() => state.PendingInventoryConfirmation = null;

    /// <summary>Executes the pending inventory deactivation or archival action.</summary>
    public async Task ConfirmInventoryActionAsync()
    {
        if (!state.CanManageOperations || !state.CanOpen("inventory") || !state.CurrentBranchId.HasValue) return;
        if (state.PendingInventoryConfirmation is null) return;
        var action = state.PendingInventoryConfirmation;
        state.PendingInventoryConfirmation = null;

        if (action.Archive)
        {
            var result = await inventoryService.ArchiveAsync(action.Item.Id, state.CurrentBranchId);
            state.InventoryItems.RemoveAll(x => x.Id == action.Item.Id);
            app.Notify(result.Message);
            return;
        }

        var deactivateResult = await inventoryService.DeactivateAsync(action.Item.Id, state.CurrentBranchId);
        var index = state.InventoryItems.FindIndex(x => x.Id == action.Item.Id);
        if (index >= 0) state.InventoryItems[index] = action.Item with { Status = "Inactive" };
        app.Notify(deactivateResult.Message);
    }

    private async Task PersistItemAsync(InventoryItemRequest request, bool isNew)
    {
        var result = await inventoryService.SaveItemAsync(request, state.CurrentBranchId);
        if (result.Failed || result.Value is null)
        {
            app.Notify(result.Message);
            return;
        }

        var saved = result.Value;
        if (isNew)
        {
            state.InventoryItems.Add(saved);
        }
        else
        {
            var index = state.InventoryItems.FindIndex(x => x.Id == saved.Id);
            if (index >= 0) state.InventoryItems[index] = saved;
        }

        state.EditingInventoryItem = null;
        state.Modal = "";
        app.Notify(result.Message);
    }

    // =========================================================================
    // Stock Movements
    // =========================================================================

    /// <summary>Opens the Stock Movement modal for the given direction and optional item.</summary>
    public void OpenStockMovement(string direction, long? selectedItemId = null)
    {
        if (!state.CanOpen("inventory") || !state.CurrentBranchId.HasValue)
        {
            app.Notify("Inventory isn't available for your role.");
            return;
        }

        state.InventoryMoveType = direction;
        state.InventoryMoveItemId = selectedItemId
            ?? state.InventoryItems.FirstOrDefault(x => x.Status == "Active")?.Id
            ?? 0;
        state.InventoryMoveFormError = "";
        state.PendingStockMovementConfirmation = null;
        state.Modal = "stock-move";
    }

    /// <summary>Validates a stock movement submission and queues confirmation.</summary>
    public Task SaveStockMovementAsync(StockMovementModal.StockMoveArgs args)
    {
        state.InventoryMoveFormError = "";
        if (!state.CanOpen("inventory") || !state.CurrentBranchId.HasValue)
        {
            state.InventoryMoveFormError = "Inventory isn't available for your role.";
            return Task.CompletedTask;
        }

        var request = new StockMovementRequest(
            args.ItemId,
            args.Direction,
            args.Quantity,
            args.Reason,
            args.TotalPurchaseCost,
            args.PaymentMethod);
        var item = inventoryService.ResolveActiveItem(request, state.InventoryItems);
        var validation = inventoryService.ValidateMovement(request, item);
        if (validation.Failed)
        {
            state.InventoryMoveFormError = validation.Message;
            return Task.CompletedTask;
        }
        var reason = string.IsNullOrWhiteSpace(args.Reason)
            ? $"Manual stock {(args.Direction == "IN" ? "in" : "out")}"
            : args.Reason.Trim();

        state.PendingStockMovementConfirmation = args with { Reason = reason };
        return Task.CompletedTask;
    }

    /// <summary>Dismisses the pending stock movement confirmation dialog.</summary>
    public void CancelStockMovementConfirmation() => state.PendingStockMovementConfirmation = null;

    /// <summary>Persists the confirmed stock movement and updates on-hand inventory quantity and auto-expenses.</summary>
    public async Task ConfirmStockMovementAsync()
    {
        if (!state.CanOpen("inventory") || !state.CurrentBranchId.HasValue) return;
        if (state.PendingStockMovementConfirmation is null) return;
        var args = state.PendingStockMovementConfirmation;
        state.PendingStockMovementConfirmation = null;

        var request = new StockMovementRequest(
            args.ItemId,
            args.Direction,
            args.Quantity,
            args.Reason,
            args.TotalPurchaseCost,
            args.PaymentMethod);
        var item = inventoryService.ResolveActiveItem(request, state.InventoryItems);
        if (item is null)
        {
            state.InventoryMoveFormError = "This inventory item is no longer active. Choose another item.";
            return;
        }

        var result = await inventoryService.RecordMovementAsync(request, item, state.CurrentUsername, state.CurrentBranchId);
        if (result.Failed || result.Value is null)
        {
            state.InventoryMoveFormError = result.Message;
            return;
        }

        var index = state.InventoryItems.FindIndex(x => x.Id == item.Id);
        if (index >= 0)
        {
            state.InventoryItems[index] = item with
            {
                Quantity = args.Direction == "IN"
                    ? item.Quantity + args.Quantity
                    : item.Quantity - args.Quantity
            };
        }

        state.InventoryMovements.Insert(0, result.Value.Movement);
        if (result.Value.AutoExpense is not null)
            state.Expenses.Insert(0, result.Value.AutoExpense);

        state.Modal = "";
        state.InventoryMoveFormError = "";
        app.Notify(result.Message);
    }
}
