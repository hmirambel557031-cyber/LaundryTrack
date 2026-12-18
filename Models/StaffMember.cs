namespace LaundryTrack.Models;

/// <summary>
/// Represents a shop team member profile displayed in team directories and audit records.
/// </summary>
/// <param name="Name">Full name of the team member.</param>
/// <param name="Email">Contact email address.</param>
/// <param name="Role">Assigned role: "Owner / Admin", "Manager", or "Front desk staff".</param>
/// <param name="Status">Account status: "Active" or "Inactive".</param>
public sealed record StaffMember(string Name, string Email, string Role, string Status)
{
    /// <summary>Unique database primary key identifier.</summary>
    public long Id { get; init; }

    /// <summary>Login username assigned to this staff account.</summary>
    public string Username { get; init; } = "";

    /// <summary>Branch assigned to this staff account; administrators can access all branches.</summary>
    public long? BranchId { get; init; }

    /// <summary>JSON list of module keys granted by an administrator.</summary>
    public string? PermissionKeysJson { get; init; }
}
