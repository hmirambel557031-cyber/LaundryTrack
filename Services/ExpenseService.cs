using LaundryTrack.Models.Requests;

namespace LaundryTrack.Services;

/// <summary>Validates and persists branch expenses.</summary>
public sealed class ExpenseService(LaundryDatabase database)
{
    public static readonly string[] Categories =
    {
        "Rent", "Utilities", "Payroll", "Supplies", "Maintenance", "Transportation", "Marketing", "Other"
    };

    public static readonly string[] PaymentMethods =
    {
        "Cash", "GCash", "Maya", "Bank transfer", "Card", "Check", "Other"
    };

    public OperationResult Validate(ExpenseRequest request)
    {
        if (!Categories.Contains(request.Category, StringComparer.Ordinal) ||
            string.IsNullOrWhiteSpace(request.Description) || request.Description.Length > 255 ||
            request.Amount <= 0 || request.Amount > 9_999_999_999.99m ||
            request.Date < new DateTime(1000, 1, 1) ||
            string.IsNullOrWhiteSpace(request.Method) || !PaymentMethods.Contains(request.Method, StringComparer.Ordinal) ||
            (request.Payee?.Length ?? 0) > 120 || (request.Reference?.Length ?? 0) > 80)
        {
            return OperationResult.Fail(
                "Enter a valid category, description, positive amount, date, and payment method. Optional details must fit their fields.");
        }

        return OperationResult.Ok();
    }

    public async Task<OperationResult<Expense>> SaveAsync(
        ExpenseRequest request,
        string username,
        long? branchId)
    {
        var expense = new Expense(
            request.Category,
            request.Description.Trim(),
            request.Amount,
            request.Date.Date,
            request.Payee.Trim(),
            request.Method,
            request.Reference.Trim(),
            request.OriginalId.HasValue ? request.OriginalRecordedBy : username)
        {
            Id = request.OriginalId ?? 0,
            InventoryTransactionId = request.InventoryTransactionId
        };

        try
        {
            var id = await database.SaveExpenseAsync(request.OriginalId, expense, branchId);
            return OperationResult<Expense>.Ok(
                expense with { Id = id },
                request.OriginalId.HasValue ? "Expense updated." : "Expense recorded.");
        }
        catch (Exception ex)
        {
            return OperationResult<Expense>.Fail($"Could not save expense: {ex.Message}");
        }
    }

    public async Task<OperationResult> ArchiveAsync(long id, long? branchId)
    {
        try
        {
            await database.ArchiveExpenseAsync(id, branchId);
            return OperationResult.Ok("Expense archived. Its history was retained.");
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"Could not archive expense: {ex.Message}");
        }
    }
}
