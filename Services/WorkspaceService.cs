namespace LaundryTrack.Services;

/// <summary>
/// Loads the workspace snapshot the dashboard renders, seeding starter data
/// the first time the shop runs against an empty database.
/// </summary>
public sealed class WorkspaceService(LaundryDatabase database)
{
    public Task<List<Branch>> LoadBranchesAsync() => database.LoadBranchesAsync();

    public Task<List<BranchFinancialComparison>> LoadBranchFinancialComparisonAsync(string period)
    {
        var today = DateTime.Today;
        DateTime currentFrom;
        DateTime currentTo;
        DateTime previousFrom;
        DateTime previousTo;

        if (period == "Month")
        {
            currentFrom = new DateTime(today.Year, today.Month, 1);
            currentTo = today.AddDays(1);
            previousFrom = currentFrom.AddMonths(-1);
            previousTo = previousFrom.AddDays(Math.Min(today.Day, DateTime.DaysInMonth(previousFrom.Year, previousFrom.Month)));
        }
        else
        {
            currentFrom = today.AddDays(-6);
            currentTo = today.AddDays(1);
            previousFrom = currentFrom.AddDays(-7);
            previousTo = currentFrom;
        }

        return database.LoadBranchFinancialComparisonAsync(currentFrom, currentTo, previousFrom, previousTo);
    }

    /// <summary>
    /// Loads all workspace collections, seeding demo content when the database is empty.
    /// </summary>
    /// <returns>The fully hydrated workspace snapshot.</returns>
    public async Task<WorkspaceData> LoadAsync() => (await LoadWithStaffAsync()).Workspace;

    /// <summary>
    /// Loads both the workspace snapshot and active staff list in a single database roundtrip,
    /// seeding demo content on first launch when the database is empty.
    /// </summary>
    public async Task<(WorkspaceData Workspace, List<StaffMember> Staff)> LoadWithStaffAsync(
        long? branchId = null,
        bool allBranches = true,
        bool includeAllBranches = true)
    {
        var snapshot = await database.LoadStartupSnapshotAsync(branchId, allBranches, includeAllBranches);

        if (IsEmpty(snapshot.Workspace))
        {
            await database.SeedWorkspaceAsync(SeedData.CreateInitialWorkspace());
            snapshot = await database.LoadStartupSnapshotAsync(branchId, allBranches, includeAllBranches);
        }

        return snapshot;
    }

    private static bool IsEmpty(WorkspaceData data) =>
        data.Customers.Count == 0 &&
        data.Services.Count == 0 &&
        data.Orders.Count == 0 &&
        data.Payments.Count == 0 &&
        data.Expenses.Count == 0;
}
