using LaundryTrack.Services;

namespace LaundryTrack.Controllers;

/// <summary>
/// Application-level MVC controller managing workspace initialization,
/// navigation, modal lifecycle, confirmation dialogs, and toast notifications.
/// </summary>
public sealed class AppController(
    AppState state,
    WorkspaceService workspaceService) : IDisposable
{
    private System.Threading.Timer? _toastTimer;

    // =========================================================================
    // Initialization
    // =========================================================================

    /// <summary>
    /// Loads the workspace snapshot and team members into <see cref="AppState"/>
    /// in a single database roundtrip, seeding starter data if the database is empty.
    /// </summary>
    public async Task InitializeAsync()
    {
        state.LoadError = null;
        try
        {
            var (data, staff) = await workspaceService.LoadWithStaffAsync();
            state.Customers = data.Customers;
            state.Services = data.Services;
            state.Discounts = data.Discounts;
            state.Orders = data.Orders;
            state.Payments = data.Payments;
            state.Expenses = data.Expenses;
            state.InventoryItems = data.InventoryItems;
            state.InventoryMovements = data.InventoryMovements;
            state.Branches = data.Branches;
            state.StaffMembers = staff;
            state.Ready = true;
        }
        catch (Exception ex)
        {
            state.LoadError = $"Could not load workspace data from the database: {ex.Message}";
        }
    }

    public async Task LoadAuthorizedWorkspaceAsync(long? branchId, bool allBranches, bool includeAllBranches)
    {
        var (data, staff) = await workspaceService.LoadWithStaffAsync(branchId, allBranches, includeAllBranches);
        ApplyWorkspace(data, staff);
    }

    public async Task LoadBranchDirectoryAsync() =>
        state.Branches = await workspaceService.LoadBranchesAsync();

    public async Task ChangeBranchAsync(long? branchId)
    {
        if (state.Role != "Owner / Admin" ||
            !state.Branches.Any(branch => branch.Id == branchId && branch.Status == "Active"))
        {
            Notify("Choose an active branch.");
            return;
        }

        var previousBranchId = state.CurrentBranchId;
        state.CurrentBranchId = branchId;
        try
        {
            await LoadAuthorizedWorkspaceAsync(branchId, allBranches: false, includeAllBranches: true);
        }
        catch (Exception ex)
        {
            state.CurrentBranchId = previousBranchId;
            Notify($"Could not load this branch: {ex.Message}");
        }
    }

    private void ApplyWorkspace(WorkspaceData data, List<StaffMember> staff)
    {
        state.Customers = data.Customers;
        state.Services = data.Services;
        state.Discounts = data.Discounts;
        state.Orders = data.Orders;
        state.Payments = data.Payments;
        state.Expenses = data.Expenses;
        state.InventoryItems = data.InventoryItems;
        state.InventoryMovements = data.InventoryMovements;
        state.Branches = data.Branches;
        state.StaffMembers = staff;
    }

    // =========================================================================
    // Navigation & Layout
    // =========================================================================

    /// <summary>
    /// Navigates to the requested section if permitted for the current user's role.
    /// </summary>
    /// <param name="section">Target section key (e.g. "overview", "orders").</param>
    public void Go(string section)
    {
        if (!state.CanOpen(section))
        {
            Notify("This section isn't available for your role.");
            return;
        }
        state.Section = section;
    }

    /// <summary>Toggles the collapsed state of the navigation sidebar.</summary>
    public void ToggleSidebar() => state.SidebarCollapsed = !state.SidebarCollapsed;

    // =========================================================================
    // Modals
    // =========================================================================

    /// <summary>Closes the currently active modal and clears transient form errors.</summary>
    public void CloseModal()
    {
        state.Modal = "";
        state.DiscountFormError = "";
        state.InventoryMoveFormError = "";
        state.ExpenseFormError = "";
        state.PendingDiscountSave = null;
        state.PendingStockMovementConfirmation = null;
        state.SelectedReceipt = null;
        state.EditingExpense = null;
    }

    // =========================================================================
    // Confirmation Dialog Orchestration
    // =========================================================================

    /// <summary>
    /// Queues a confirmation dialog before executing a state-changing operation.
    /// </summary>
    public void AskConfirmation(
        string eyebrow,
        string title,
        string message,
        string confirmText,
        Func<Task> action,
        bool danger = false)
        => state.PendingConfirmation = new AppState.ActionConfirmation(eyebrow, title, message, confirmText, danger, action);

    /// <summary>Dismisses the pending confirmation dialog without executing the action.</summary>
    public void CancelPendingAction() => state.PendingConfirmation = null;

    /// <summary>Executes the queued confirmation action and handles unexpected errors.</summary>
    public async Task ConfirmPendingActionAsync()
    {
        var request = state.PendingConfirmation;
        state.PendingConfirmation = null;
        if (request is null) return;

        try
        {
            await request.Action();
        }
        catch (Exception ex)
        {
            Notify($"Could not complete the action: {ex.Message}");
        }
    }

    // =========================================================================
    // Toast Notifications
    // =========================================================================

    /// <summary>Displays a temporary toast banner that automatically clears after 2.8 seconds.</summary>
    /// <param name="text">Message text to display.</param>
    public void Notify(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;

        state.Toast = text;
        _toastTimer?.Dispose();
        _toastTimer = new System.Threading.Timer(_ =>
        {
            state.Toast = "";
            state.NotifyStateChanged();
        }, null, 2800, Timeout.Infinite);
    }

    /// <summary>Disposes the toast auto-dismiss timer.</summary>
    public void Dispose() => _toastTimer?.Dispose();
}
