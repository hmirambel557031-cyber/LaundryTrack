namespace LaundryTrack.Models.Requests;

/// <summary>
/// Discount coupon details submitted from the discount form.
/// </summary>
/// <param name="Name">Marketing title of the promotion.</param>
/// <param name="Code">Unique coupon code.</param>
/// <param name="Type">"Percent" or "Fixed".</param>
/// <param name="Value">Percentage or fixed peso reduction.</param>
/// <param name="Status">"Active" or "Inactive".</param>
/// <param name="MinimumOrderAmount">Minimum order amount required to qualify.</param>
/// <param name="MinimumQuantity">Minimum quantity required to qualify.</param>
/// <param name="FirstOrderOnly">Whether the promo is limited to a customer's first order.</param>
/// <param name="EligibleService">Optional service this promotion is restricted to.</param>
/// <param name="StartsAt">Optional campaign start date.</param>
/// <param name="EndsAt">Optional campaign end date.</param>
/// <param name="UsageLimit">Optional maximum number of redemptions.</param>
/// <param name="OriginalId">Database id when editing an existing discount; null when creating.</param>
public sealed record DiscountRequest(
    string Name,
    string Code,
    string Type,
    decimal Value,
    string Status,
    decimal MinimumOrderAmount,
    decimal MinimumQuantity,
    bool FirstOrderOnly,
    string? EligibleService,
    DateTime? StartsAt,
    DateTime? EndsAt,
    int? UsageLimit,
    string Category,
    bool RequiresVerification,
    string? VerificationIdType,
    decimal? MaximumDiscountAmount,
    decimal MinimumWeightKg,
    int? UsesPerCustomer,
    bool ExcludeAddOns,
    int ValidDaysMask,
    long? OriginalId);
