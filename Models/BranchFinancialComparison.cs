namespace LaundryTrack.Models;

/// <summary>
/// Sales and expense totals for a branch across two reporting periods.
/// </summary>
public sealed record BranchFinancialComparison(
    long BranchId,
    string BranchName,
    decimal CurrentSales,
    decimal PreviousSales,
    decimal CurrentExpenses,
    decimal PreviousExpenses)
{
    public decimal CurrentProfitEstimate => CurrentSales - CurrentExpenses;
    public decimal PreviousProfitEstimate => PreviousSales - PreviousExpenses;
}
