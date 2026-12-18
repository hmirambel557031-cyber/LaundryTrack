namespace LaundryTrack.Models;

/// <summary>
/// Represents an audit timeline entry recording when an order changed status and who performed the change.
/// </summary>
/// <param name="Status">The new order status (e.g. "Received", "Order Processing", "Ready for pickup", "Released").</param>
/// <param name="By">The user who initiated the status progression.</param>
/// <param name="At">Timestamp when the status transition was recorded.</param>
public sealed record StatusUpdate(string Status, string By, DateTime At);
