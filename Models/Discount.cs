namespace LaundryTrack.Models;

/// <summary>
/// Represents a promotional discount code with percentage or fixed value reductions,
/// minimum spending rules, and validity constraints.
/// </summary>
/// <param name="Name">Human-readable marketing title for the promo (e.g., "Grand Opening Sale").</param>
/// <param name="Code">Unique voucher or promo coupon code entered at POS/order creation (e.g., "SAVE20").</param>
/// <param name="Type">Discount calculation type: "Percent" or "Fixed".</param>
/// <param name="Value">The discount percentage (e.g. 10.0 for 10%) or fixed peso amount (e.g. 50.00 for ₱50).</param>
/// <param name="Status">Active status: "Active" or "Inactive".</param>
public sealed record Discount(string Name, string Code, string Type, decimal Value, string Status)
{
    /// <summary>Unique database primary key identifier.</summary>
    public long Id { get; init; }

    /// <summary>Kind of offer, such as a promotion, senior-citizen, or PWD discount.</summary>
    public string Category { get; init; } = "Promotion";

    /// <summary>Whether staff must check eligibility evidence before applying this offer.</summary>
    public bool RequiresVerification { get; init; }

    /// <summary>Optional ID type staff must check for this offer.</summary>
    public string? VerificationIdType { get; init; }

    /// <summary>Minimum order amount (in pesos) required to qualify for this discount.</summary>
    public decimal MinimumOrderAmount { get; init; }

    /// <summary>Minimum quantity (in service units, e.g. kg) required to qualify.</summary>
    public decimal MinimumQuantity { get; init; }

    /// <summary>Indicates if this discount can only be applied to a customer's very first job order.</summary>
    public bool FirstOrderOnly { get; init; }

    /// <summary>Optional specific service name this promotion is restricted to (null allows all services).</summary>
    public string? EligibleService { get; init; }

    /// <summary>Optional promo campaign start date and time.</summary>
    public DateTime? StartsAt { get; init; }

    /// <summary>Optional promo campaign expiration date and time.</summary>
    public DateTime? EndsAt { get; init; }

    /// <summary>Optional maximum total number of times this promo code can be redeemed across the system.</summary>
    public int? UsageLimit { get; init; }

    /// <summary>Optional maximum peso value for a percentage discount.</summary>
    public decimal? MaximumDiscountAmount { get; init; }

    /// <summary>Minimum kilogram weight for eligible per-kilogram services.</summary>
    public decimal MinimumWeightKg { get; init; }

    /// <summary>Optional maximum number of uses for an individual customer phone number.</summary>
    public int? UsesPerCustomer { get; init; }

    /// <summary>Whether discounts are restricted to laundry service charges, excluding add-ons.</summary>
    public bool ExcludeAddOns { get; init; } = true;

    /// <summary>Monday-first bit mask of eligible weekdays; zero means every day.</summary>
    public int ValidDaysMask { get; init; }
}
