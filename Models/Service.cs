namespace LaundryTrack.Models;

/// <summary>
/// Represents a commercial laundry service offering (e.g., Wash &amp; Fold, Bedding, Dry Cleaning) with pricing and machine capacity constraints.
/// </summary>
/// <param name="Name">Distinctive name of the service.</param>
/// <param name="Unit">Billing unit used for quantity pricing (e.g., "kg", "load", "piece").</param>
/// <param name="Price">Base price per unit in Philippine Pesos (₱).</param>
/// <param name="Description">Detailed description of what is included in the service.</param>
public sealed record Service(string Name, string Unit, decimal Price, string Description)
{
    /// <summary>Unique database primary key identifier.</summary>
    public long Id { get; init; }

    /// <summary>Optional maximum capacity in kilograms supported per cycle or load.</summary>
    public decimal? LoadCapacityKg { get; init; }

    /// <summary>Service offering status: "Active" or "Inactive".</summary>
    public string Status { get; init; } = "Active";
}
