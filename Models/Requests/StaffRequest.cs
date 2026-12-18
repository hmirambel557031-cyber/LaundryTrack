namespace LaundryTrack.Models.Requests;

/// <summary>
/// Staff account details submitted from the team access form.
/// </summary>
/// <param name="OriginalId">Database id when editing an existing account; null when creating.</param>
/// <param name="Name">Full display name.</param>
/// <param name="Username">Login username.</param>
/// <param name="Email">Contact email address.</param>
/// <param name="Role">"Owner / Admin", "Manager", or "Front desk staff".</param>
/// <param name="Password">Plain-text password; null or empty when unchanged.</param>
public sealed record StaffRequest(
    long? OriginalId,
    string Name,
    string Username,
    string Email,
    string Role,
    string? Password,
    long? BranchId,
    string PermissionKeysJson);
