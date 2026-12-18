namespace LaundryTrack.Services;

/// <summary>
/// Domain service for authentication and account onboarding.
/// Verifies credentials and provisions the first owner account; it never touches UI state.
/// </summary>
public sealed class AuthService(LaundryDatabase database)
{
    private const int MinimumPasswordLength = 8;

    /// <summary>
    /// Authenticates the supplied credentials.
    /// </summary>
    /// <param name="username">Username or e-mail address.</param>
    /// <param name="password">Plain-text password.</param>
    /// <returns>The authenticated account, or a failure result explaining the rejection.</returns>
    public async Task<OperationResult<StaffAccount>> SignInAsync(string username, string password)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            return OperationResult<StaffAccount>.Fail("That email/username or password doesn't match an account.");

        var account = await database.AuthenticateAsync(username, password);
        return account is null
            ? OperationResult<StaffAccount>.Fail("That email/username or password doesn't match an account.")
            : OperationResult<StaffAccount>.Ok(account);
    }

    /// <summary>
    /// Validates and creates the shop owner account used for first-time setup.
    /// </summary>
    /// <param name="name">Full display name of the owner.</param>
    /// <param name="location">Shop location or address (optional).</param>
    /// <param name="email">Owner e-mail address.</param>
    /// <param name="username">Chosen login username.</param>
    /// <param name="password">Password with at least 8 characters.</param>
    /// <returns>The created account, or a failure result describing the validation error.</returns>
    public async Task<OperationResult<StaffAccount>> RegisterOwnerAsync(
        string name,
        string location,
        string email,
        string username,
        string password)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(email) ||
            string.IsNullOrWhiteSpace(username) || password.Length < MinimumPasswordLength)
        {
            return OperationResult<StaffAccount>.Fail(
                "Enter your name, email, username, and a password with at least 8 characters.");
        }

        try
        {
            var account = await database.CreateOwnerAccountAsync(name, email, username, password, location);
            return OperationResult<StaffAccount>.Ok(account);
        }
        catch (InvalidOperationException ex)
        {
            return OperationResult<StaffAccount>.Fail(ex.Message);
        }
    }
}
