using LaundryTrack.Views.Modals;
using LaundryTrack.Models;

namespace LaundryTrack.Services;

/// <summary>
/// Holds shared UI, session, and workspace state for the active user circuit.
/// Updated by MVC Controllers and observed by Blazor Views.
/// </summary>
public sealed class AppState
{
    // =========================================================================
    // View State Change Notification
    // =========================================================================

    /// <summary>Raised when background events (such as toast auto-dismissal) update state.</summary>
    public event Action? StateChanged;

    /// <summary>Notifies subscribed views that state has changed.</summary>
    public void NotifyStateChanged() => StateChanged?.Invoke();

    // =========================================================================
    // Session / Identity
    // =========================================================================

    /// <summary>Gets or sets whether the app has finished its initial load.</summary>
    public bool Ready { get; set; }

    /// <summary>Gets or sets a startup database connection error, if initial loading failed.</summary>
    public string? LoadError { get; set; }

    /// <summary>Gets or sets whether a user is currently signed in.</summary>
    public bool SignedIn { get; set; }

    /// <summary>Gets or sets the display name of the currently signed-in user.</summary>
    public string CurrentUser { get; set; } = "";

    /// <summary>Database ID of the signed-in user.</summary>
    public long CurrentUserId { get; set; }

    /// <summary>Registration key for revoking this active session when account access changes.</summary>
    public Guid? SessionRegistrationId { get; set; }

    /// <summary>Gets or sets the username (login handle) of the signed-in user.</summary>
    public string CurrentUsername { get; set; } = "";

    /// <summary>Gets or sets the shop location associated with the signed-in account.</summary>
    public string CurrentLocation { get; set; } = "";

    /// <summary>Branch currently selected by an administrator or assigned to the signed-in employee.</summary>
    public long? CurrentBranchId { get; set; }

    /// <summary>JSON list of the signed-in user's administrator-granted modules.</summary>
    public string? PermissionKeysJson { get; set; }

    /// <summary>Gets or sets the role of the signed-in user (e.g. "Owner / Admin").</summary>
    public string Role { get; set; } = "";

    /// <summary>Whether the signed-in user can manage day-to-day shop operations.</summary>
    public bool CanManageOperations => Role is "Owner / Admin" or "Manager";

    public void InvalidateAccess()
    {
        SignedIn = false;
        CurrentUser = "";
        CurrentUserId = 0;
        CurrentUsername = "";
        CurrentLocation = "";
        LoginError = "";
        CurrentBranchId = null;
        PermissionKeysJson = null;
        SessionRegistrationId = null;
        Role = "";
        Section = "overview";
        Modal = "";
        PendingConfirmation = null;
        PendingDiscountSave = null;
        PendingInventoryConfirmation = null;
        PendingStockMovementConfirmation = null;
        SelectedOrder = null;
        InventoryMoveItemId = 0;
        InventoryMoveFormError = "";
        ExpenseFormError = "";
        DiscountFormError = "";
        Customers.Clear();
        Services.Clear();
        Discounts.Clear();
        Orders.Clear();
        Payments.Clear();
        Expenses.Clear();
        InventoryItems.Clear();
        InventoryMovements.Clear();
        StaffMembers.Clear();
        Branches.Clear();
        SelectedReceipt = null;
        EditingCustomer = null;
        EditingService = null;
        EditingDiscount = null;
        EditingInventoryItem = null;
        EditingPayment = null;
        EditingExpense = null;
        EditingStaff = null;
        EditingBranch = null;
        NotifyStateChanged();
    }

    /// <summary>Gets or sets the last authentication error message shown on the login screen.</summary>
    public string LoginError { get; set; } = "";

    // =========================================================================
    // Navigation / Layout
    // =========================================================================

    /// <summary>Gets or sets the current section/page key (e.g. "overview", "orders").</summary>
    public string Section { get; set; } = "overview";

    /// <summary>Gets or sets whether the sidebar is collapsed.</summary>
    public bool SidebarCollapsed { get; set; }

    // =========================================================================
    // Modal & Form Error State
    // =========================================================================

    /// <summary>Gets or sets the key of the currently open modal dialog (empty string = none).</summary>
    public string Modal { get; set; } = "";

    /// <summary>Gets or sets the last inline validation error shown inside the discount form.</summary>
    public string DiscountFormError { get; set; } = "";

    /// <summary>Gets or sets the last inline validation error shown inside the inventory move form.</summary>
    public string InventoryMoveFormError { get; set; } = "";

    /// <summary>Gets or sets the last inline validation error shown inside the expense form.</summary>
    public string ExpenseFormError { get; set; } = "";

    // =========================================================================
    // Confirmation Dialog State
    // =========================================================================

    /// <summary>Represents a pending generic confirmation prompt.</summary>
    public sealed record ActionConfirmation(
        string Eyebrow,
        string Title,
        string Message,
        string ConfirmText,
        bool Danger,
        Func<Task> Action);

    /// <summary>Represents a pending inventory deactivation or archival confirmation.</summary>
    public sealed record InventoryConfirmation(InventoryItem Item, bool Archive);

    /// <summary>Pending generic confirmation prompt rendered by ConfirmationDialog.</summary>
    public ActionConfirmation? PendingConfirmation { get; set; }

    /// <summary>Pending discount creation/edit awaiting confirmation.</summary>
    public DiscountModal.DiscountSaveArgs? PendingDiscountSave { get; set; }

    /// <summary>Pending inventory item deactivation/archival awaiting confirmation.</summary>
    public InventoryConfirmation? PendingInventoryConfirmation { get; set; }

    /// <summary>Pending stock movement awaiting confirmation.</summary>
    public StockMovementModal.StockMoveArgs? PendingStockMovementConfirmation { get; set; }

    // =========================================================================
    // Toast Notification
    // =========================================================================

    /// <summary>Gets or sets the text of the currently visible toast notification (empty = hidden).</summary>
    public string Toast { get; set; } = "";

    // =========================================================================
    // Entities Being Inspected or Edited in Modals
    // =========================================================================

    /// <summary>Gets or sets the order currently shown in the Order Details modal.</summary>
    public Order? SelectedOrder { get; set; }

    /// <summary>Gets or sets the customer currently being created or edited.</summary>
    public Customer? EditingCustomer { get; set; }

    /// <summary>Gets or sets the service currently being created or edited.</summary>
    public Service? EditingService { get; set; }

    /// <summary>Gets or sets the discount currently being created or edited.</summary>
    public Discount? EditingDiscount { get; set; }

    /// <summary>Gets or sets the inventory item currently being created or edited.</summary>
    public InventoryItem? EditingInventoryItem { get; set; }

    /// <summary>Gets or sets the payment currently being edited.</summary>
    public Payment? EditingPayment { get; set; }

    /// <summary>Gets or sets the expense currently being edited.</summary>
    public Expense? EditingExpense { get; set; }

    /// <summary>Gets or sets the staff member currently being created or edited.</summary>
    public StaffMember? EditingStaff { get; set; }

    /// <summary>Gets or sets the branch currently being created or edited.</summary>
    public Branch? EditingBranch { get; set; }

    /// <summary>Gets or sets the payment whose receipt is being shown.</summary>
    public Payment? SelectedReceipt { get; set; }

    // =========================================================================
    // Inventory Move Parameters
    // =========================================================================

    /// <summary>Gets or sets the direction for the pending stock movement ("IN" or "OUT").</summary>
    public string InventoryMoveType { get; set; } = "IN";

    /// <summary>Gets or sets the pre-selected item ID for the stock movement modal.</summary>
    public long InventoryMoveItemId { get; set; }

    // =========================================================================
    // Data Collections Shared Across All Views
    // =========================================================================

    /// <summary>All active customers loaded from the database.</summary>
    public List<Customer> Customers { get; set; } = new();

    /// <summary>All services offered by the shop.</summary>
    public List<Service> Services { get; set; } = new();

    /// <summary>All discount codes configured for the shop.</summary>
    public List<Discount> Discounts { get; set; } = new();

    /// <summary>All laundry job orders.</summary>
    public List<Order> Orders { get; set; } = new();

    /// <summary>All payment transactions recorded.</summary>
    public List<Payment> Payments { get; set; } = new();

    /// <summary>All branch-scoped expense records.</summary>
    public List<Expense> Expenses { get; set; } = new();

    /// <summary>All staff members registered in the system.</summary>
    public List<StaffMember> StaffMembers { get; set; } = new();

    /// <summary>All inventory items tracked by the shop.</summary>
    public List<InventoryItem> InventoryItems { get; set; } = new();

    /// <summary>All recorded stock-in and stock-out movements.</summary>
    public List<InventoryMovement> InventoryMovements { get; set; } = new();

    /// <summary>All configured shop branches.</summary>
    public List<Branch> Branches { get; set; } = new();

    // =========================================================================
    // Computed Properties & Role-Based Access
    // =========================================================================

    /// <summary>Number of active inventory items whose quantity is at or below their reorder level.</summary>
    public int LowStockCount => InventoryItems.Count(x => x.Status == "Active" && x.Quantity <= x.ReorderLevel);

    /// <summary>Number of active orders not yet released.</summary>
    public int ActiveOrdersCount => Orders.Count(o => o.Status != "Released");

    /// <summary>Returns true if the current role is allowed to open the given section.</summary>
    public bool CanOpen(string section) =>
        Role == "Owner / Admin" ||
        (Role == "Manager" && section == "team" && CurrentBranchId.HasValue) ||
        (CurrentBranchId.HasValue && AccessModules.Deserialize(PermissionKeysJson, Role).Contains(section, StringComparer.Ordinal));

    /// <summary>Full list of sidebar navigation items (key, label, icon).</summary>
    public static readonly List<(string Key, string Label, string Icon)> AllMenuItems = new()
    {
        ("overview",   "Overview",      "◫"),
        ("orders",     "Job orders",    "▧"),
        ("customers",  "Customers",     "♙"),
        ("payments",   "Transactions",  "₱"),
        ("expenses",   "Expenses",      "−"),
        ("inventory",  "Inventory",     "▤"),
        ("services",   "Services",      "✳"),
        ("discounts",  "Discounts",     "％"),
        ("pos",        "Revenue",       "▧"),
        ("reports",    "Reports",       "▥"),
        ("branches",   "Branches",      "⌂"),
        ("team",       "Team access",   "♧")
    };

    /// <summary>Filtered menu items based on the signed-in user's role.</summary>
    public IEnumerable<(string Key, string Label, string Icon)> VisibleMenuItems =>
        AllMenuItems.Where(i => CanOpen(i.Key));

    /// <summary>Human-readable label of the current section.</summary>
    public string CurrentSectionLabel =>
        AllMenuItems.FirstOrDefault(i => i.Key == Section).Label ?? "Overview";
}
