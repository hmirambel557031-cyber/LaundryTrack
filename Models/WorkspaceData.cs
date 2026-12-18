namespace LaundryTrack.Models;

/// <summary>
/// Root state container for active shop workspace data, loaded during application bootstrap.
/// </summary>
public sealed class WorkspaceData
{
    /// <summary>Active customer profiles.</summary>
    public List<Customer> Customers { get; set; } = new();

    /// <summary>Available laundry service packages and pricing.</summary>
    public List<Service> Services { get; set; } = new();

    /// <summary>Active and configured promotional discount vouchers.</summary>
    public List<Discount> Discounts { get; set; } = new();

    /// <summary>All active and historic laundry job orders.</summary>
    public List<Order> Orders { get; set; } = new();

    /// <summary>Payment transactions logged across all job orders.</summary>
    public List<Payment> Payments { get; set; } = new();

    /// <summary>Branch-scoped operating expense records.</summary>
    public List<Expense> Expenses { get; set; } = new();

    /// <summary>Current consumable inventory supply items and stock balances.</summary>
    public List<InventoryItem> InventoryItems { get; set; } = new();

    /// <summary>Historical log of stock movements (in / out).</summary>
    public List<InventoryMovement> InventoryMovements { get; set; } = new();

    /// <summary>Configured shop branches and Google Maps locations.</summary>
    public List<Branch> Branches { get; set; } = new();
}
