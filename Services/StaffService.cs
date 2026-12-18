using LaundryTrack.Models.Requests;

namespace LaundryTrack.Services;

/// <summary>
/// Domain service for staff accounts: validation, persistence, listing and archival.
/// </summary>
public sealed class StaffService(LaundryDatabase database)
{
    /// <summary>
    /// Loads all active staff accounts.
    /// </summary>
    /// <returns>The active team members.</returns>
    public Task<List<StaffMember>> LoadAsync() => database.LoadStaffAsync();

    /// <summary>
    /// Validates the staff account fields.
    /// </summary>
    /// <param name="request">Account details submitted from the form.</param>
    /// <returns>A failure result describing the missing field, or a success result.</returns>
    public OperationResult Validate(StaffRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name) ||
            string.IsNullOrWhiteSpace(request.Username) ||
            string.IsNullOrWhiteSpace(request.Email) ||
            (request.OriginalId is null && string.IsNullOrWhiteSpace(request.Password)) ||
            request.Role is not ("Owner / Admin" or "Manager" or "Front desk staff"))
        {
            return OperationResult.Fail("Complete the account details and choose a valid role.");
        }

        if (request.Username.Trim().Length is < 3 or > 30)
            return OperationResult.Fail("Usernames must be between 3 and 30 characters.");

        if (request.Role != "Owner / Admin" && !request.BranchId.HasValue)
            return OperationResult.Fail("Assign each employee to an active branch.");

        return OperationResult.Ok();
    }

    /// <summary>
    /// Creates or updates a staff account.
    /// </summary>
    /// <param name="request">Validated account details.</param>
    /// <returns>A success result, or a failure result when persistence fails.</returns>
    public async Task<OperationResult> SaveAsync(StaffRequest request)
    {
        try
        {
            await database.SaveStaffAccountAsync(
                request.OriginalId,
                request.Username,
                request.Name,
                request.Email,
                request.Role,
                request.Password,
                request.BranchId,
                request.PermissionKeysJson);

            return OperationResult.Ok("Staff account saved.");
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"Could not save account: {ex.Message}");
        }
    }

    /// <summary>
    /// Archives a staff account, preventing removal of the last remaining account.
    /// </summary>
    /// <param name="staffId">Database id of the account to archive.</param>
    /// <returns>A success result, or a failure result when archival is not allowed.</returns>
    public async Task<OperationResult> ArchiveAsync(long staffId)
    {
        try
        {
            await database.DeleteStaffAccountAsync(staffId);
            return OperationResult.Ok("Staff account archived. Past activity was kept.");
        }
        catch (InvalidOperationException ex)
        {
            return OperationResult.Fail(ex.Message);
        }
    }
}
