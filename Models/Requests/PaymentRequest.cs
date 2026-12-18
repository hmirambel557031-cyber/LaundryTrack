namespace LaundryTrack.Models.Requests;

/// <summary>
/// A new payment to apply against an existing job order.
/// </summary>
/// <param name="OrderTag">Claim tag of the job order being paid.</param>
/// <param name="Amount">Amount tendered.</param>
/// <param name="Method">Payment method (Cash, GCash, Maya, Bank Transfer).</param>
public sealed record PaymentRequest(string OrderTag, decimal Amount, string Method);

/// <summary>
/// An adjustment to an already recorded payment transaction.
/// </summary>
/// <param name="Original">The transaction being edited.</param>
/// <param name="Amount">Corrected amount.</param>
/// <param name="Method">Corrected payment method.</param>
/// <param name="Date">Corrected transaction date.</param>
public sealed record PaymentEditRequest(Payment Original, decimal Amount, string Method, DateTime Date);
