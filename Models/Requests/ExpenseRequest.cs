namespace LaundryTrack.Models.Requests;

/// <summary>Expense details submitted from the expense form.</summary>
public sealed record ExpenseRequest(
    long? OriginalId,
    string Category,
    string Description,
    decimal Amount,
    DateTime Date,
    string Payee,
    string Method,
    string Reference,
    string OriginalRecordedBy,
    long? InventoryTransactionId);
