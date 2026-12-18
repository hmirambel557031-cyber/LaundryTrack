namespace LaundryTrack.Models;

/// <summary>
/// Represents a customer laundry job order tracking garments/loads from drop-off through washing,
/// drying, folding, and release.
/// </summary>
public sealed class Order
{
    public Order() { }

    public Order(string tag, string customer, string service, decimal quantity, decimal price, DateTime received, string status, string notes, string receivedBy = "System")
    {
        Tag = tag;
        Customer = customer;
        Service = service;
        Quantity = quantity;
        Price = price;
        Received = received;
        Status = status;
        Notes = notes;
        StatusHistory.Add(new(status, receivedBy, received));
    }

    /// <summary>Unique job tracking tag displayed to staff and customers (e.g., "LT-1049").</summary>
    public string Tag { get; set; } = "";

    /// <summary>Snapshot display name of the customer at order creation.</summary>
    public string Customer { get; set; } = "";

    /// <summary>Database ID of the associated customer record.</summary>
    public long CustomerId { get; set; }

    /// <summary>Phone snapshot used for per-customer discount usage checks.</summary>
    public string CustomerPhone { get; set; } = "";

    /// <summary>Name of the laundry service selected (e.g., "Wash &amp; Fold").</summary>
    public string Service { get; set; } = "";

    /// <summary>Total quantity/weight (e.g., in kilograms or loads).</summary>
    public decimal Quantity { get; set; }

    /// <summary>Price per unit charged at the time of order intake.</summary>
    public decimal Price { get; set; }

    /// <summary>Persisted total from the database, if already committed.</summary>
    public decimal? PersistedTotal { get; set; }

    /// <summary>Total monetary discount deducted from the gross subtotal.</summary>
    public decimal DiscountAmount { get; set; }

    /// <summary>Promo voucher code applied, if any.</summary>
    public string DiscountCode { get; set; } = "";

    /// <summary>Whether staff confirmed the applied discount's eligibility requirements.</summary>
    public bool DiscountEligibilityVerified { get; set; }

    /// <summary>Gross subtotal calculated before discounts: Quantity * Price.</summary>
    public decimal Subtotal => Quantity * Price;

    /// <summary>Net total payable amount after applying discounts.</summary>
    public decimal Total => PersistedTotal ?? Math.Max(0, Subtotal - DiscountAmount);

    /// <summary>Date and time the laundry load was received.</summary>
    public DateTime Received { get; set; }

    /// <summary>Current lifecycle status (e.g., "Received", "Order Processing", "Ready for pickup", "Released").</summary>
    public string Status { get; set; } = "";

    /// <summary>Special fabric care instructions, stain alerts, or customer preferences.</summary>
    public string Notes { get; set; } = "";

    /// <summary>Date and time when the finished laundry was collected/released to the customer.</summary>
    public DateTime? Released { get; set; }

    /// <summary>Full chronological audit log of status progressions for this order.</summary>
    public List<StatusUpdate> StatusHistory { get; set; } = new();
}
