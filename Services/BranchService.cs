using LaundryTrack.Models.Requests;

namespace LaundryTrack.Services;

/// <summary>
/// Domain service for shop branch profiles: validation, creation, updates, and archival.
/// </summary>
public sealed class BranchService(LaundryDatabase database)
{
    public static readonly string[] BranchTypes = { "Main branch", "Sub-branch" };

    private const int MaxBranchNameLength = 100;
    private const int MaxAddressLength = 300;
    private const int MaxManagerLength = 100;
    private const int MaxPhoneLength = 40;

    /// <summary>
    /// Validates branch fields and ensures the branch name is unique.
    /// </summary>
    /// <param name="request">Branch details submitted from the form.</param>
    /// <param name="existing">Currently loaded branches, used for duplicate checks.</param>
    /// <returns>A failure result describing the invalid field, or a success result.</returns>
    public OperationResult Validate(BranchRequest request, IReadOnlyList<Branch> existing)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > MaxBranchNameLength)
            return OperationResult.Fail("Enter a branch name (up to 100 characters).");

        if (string.IsNullOrWhiteSpace(request.Address) || request.Address.Trim().Length > MaxAddressLength)
            return OperationResult.Fail("Select or enter the branch location address.");

        if (request.ManagerName.Trim().Length > MaxManagerLength || request.Phone.Trim().Length > MaxPhoneLength)
            return OperationResult.Fail("Manager name or phone number exceeds the allowed length.");

        if (!BranchTypes.Contains(request.BranchType, StringComparer.Ordinal))
            return OperationResult.Fail("Choose Main branch or Sub-branch.");

        if (existing.Any(x => x.Name.Equals(request.Name.Trim(), StringComparison.OrdinalIgnoreCase) &&
                              x.Id != (request.OriginalId ?? 0)))
        {
            return OperationResult.Fail("A branch with that name already exists.");
        }

        return OperationResult.Ok();
    }

    /// <summary>
    /// Creates or updates a branch record in the database.
    /// </summary>
    /// <param name="request">Validated branch details.</param>
    /// <returns>The persisted branch carrying its database id, or a failure result.</returns>
    public async Task<OperationResult<Branch>> SaveAsync(BranchRequest request)
    {
        var branch = new Branch(
            request.Name.Trim(),
            request.Address.Trim(),
            request.Phone.Trim(),
            request.ManagerName.Trim(),
            request.Status is "Inactive" ? "Inactive" : "Active")
        {
            Id = request.OriginalId ?? 0,
            BranchType = request.BranchType,
            ManagerId = request.ManagerId,
            Latitude = request.Latitude,
            Longitude = request.Longitude,
            PlaceId = string.IsNullOrWhiteSpace(request.PlaceId) ? null : request.PlaceId.Trim()
        };

        try
        {
            var id = await database.SaveBranchAsync(request.OriginalId, branch);
            return OperationResult<Branch>.Ok(
                branch with { Id = id },
                request.OriginalId is null ? "Branch added successfully." : "Branch updated successfully.");
        }
        catch (Exception ex)
        {
            return OperationResult<Branch>.Fail($"Could not save branch: {ex.Message}");
        }
    }

    /// <summary>
    /// Soft-deletes a branch while preserving historical records.
    /// </summary>
    /// <param name="branchId">Database id of the branch to archive.</param>
    public async Task<OperationResult> ArchiveAsync(long branchId)
    {
        try
        {
            await database.ArchiveBranchAsync(branchId);
            return OperationResult.Ok("Branch archived.");
        }
        catch (InvalidOperationException ex)
        {
            return OperationResult.Fail(ex.Message);
        }
    }
}
