namespace LaundryTrack.Models.Requests;

/// <summary>
/// Job order intake details submitted from the new-order form.
/// </summary>
/// <param name="IsNewCustomer">True when the order is for a walk-in customer created inline.</param>
/// <param name="CustomerId">Selected existing customer id (ignored when <paramref name="IsNewCustomer"/> is true).</param>
/// <param name="NewCustomer">Details of the walk-in customer to create.</param>
/// <param name="ServiceName">Chosen service name.</param>
/// <param name="Quantity">Weight, loads, or piece count.</param>
/// <param name="Notes">Special handling instructions.</param>
/// <param name="DiscountCode">Applied promo code, if any.</param>
/// <param name="DiscountAmount">Discount amount already deducted by the form.</param>
public sealed record NewOrderRequest(
    bool IsNewCustomer,
    long CustomerId,
    CustomerRequest NewCustomer,
    string ServiceName,
    decimal Quantity,
    string Notes,
    string DiscountCode,
    decimal DiscountAmount,
    bool DiscountEligibilityVerified);

/// <summary>
/// Result of persisting a job order, including the customer that must appear in the list.
/// </summary>
/// <param name="Customer">The customer the order belongs to, carrying its database id.</param>
/// <param name="Order">The persisted job order.</param>
/// <param name="CustomerCreated">True when a new walk-in customer was created by this call.</param>
public sealed record OrderCreationOutcome(Customer Customer, Order Order, bool CustomerCreated);
