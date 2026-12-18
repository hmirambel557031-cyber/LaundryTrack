namespace LaundryTrack.Models;

/// <summary>
/// Represents staff authentication credentials and security payload for system sign-in.
/// </summary>
/// <param name="Id">Unique user ID in the database.</param>
/// <param name="Username">Unique login username (case-insensitive).</param>
/// <param name="Name">Display name of the employee or administrator.</param>
/// <param name="Email">Contact or sign-in email address.</param>
/// <param name="Role">System access role: "Owner / Admin", "Manager", "Front desk staff", or "Laundry attendant".</param>
/// <param name="PasswordHash">Secure PBKDF2-SHA256 salted password hash.</param>
public sealed record StaffAccount(long Id, string Username, string Name, string Email, string Role, string PasswordHash)
{
    /// <summary>Optional registered location or branch address associated with the account.</summary>
    public string Location { get; init; } = "";

    /// <summary>Assigned branch for non-administrator accounts.</summary>
    public long? BranchId { get; init; }

    /// <summary>JSON list of module keys granted by an administrator.</summary>
    public string? PermissionKeysJson { get; init; }
}
