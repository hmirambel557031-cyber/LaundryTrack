using LaundryTrack.Services;

namespace LaundryTrack.Controllers;

/// <summary>
/// MVC Controller handling authentication actions: sign-in, first-time owner
/// registration, and sign-out, updating session fields on <see cref="AppState"/>.
/// </summary>
public sealed class AuthController(
    AppState state,
    AuthService authService,
    AppController app,
    SessionAccessRegistry sessionAccessRegistry)
{
    /// <summary>
    /// Authenticates user credentials and initializes the active session on success.
    /// </summary>
    /// <param name="creds">Username/email and password entered on the login screen.</param>
    public async Task SignInAsync((string Username, string Password) creds)
    {
        var result = await authService.SignInAsync(creds.Username, creds.Password);
        if (result.Failed || result.Value is null)
        {
            state.LoginError = result.Message;
            return;
        }

        await CompleteSignInAsync(result.Value);
    }

    /// <summary>
    /// Creates the shop owner account during first-time setup and signs them in.
    /// </summary>
    /// <param name="details">Owner registration form values.</param>
    public async Task RegisterOwnerAsync(
        (string Name, string Location, string Email, string Username, string Password) details)
    {
        state.LoginError = "";
        var result = await authService.RegisterOwnerAsync(
            details.Name, details.Location, details.Email, details.Username, details.Password);

        if (result.Failed || result.Value is null)
        {
            state.LoginError = result.Message;
            return;
        }

        await CompleteSignInAsync(result.Value);
    }

    /// <summary>
    /// Clears all active session state and returns the view to the login screen.
    /// </summary>
    public void SignOut()
    {
        sessionAccessRegistry.Unregister(state.CurrentUserId, state.SessionRegistrationId);
        state.InvalidateAccess();
    }

    private async Task ApplySignedInSessionAsync(StaffAccount account)
    {
        state.CurrentUsername = account.Username;
        state.CurrentUser = account.Name;
        state.CurrentUserId = account.Id;
        state.CurrentLocation = account.Location;
        state.Role = account.Role;
        state.PermissionKeysJson = account.PermissionKeysJson;
        state.CurrentBranchId = account.Role == "Owner / Admin"
            ? state.Branches.Where(branch => branch.Status == "Active").OrderBy(branch => branch.Id).Select(branch => (long?)branch.Id).FirstOrDefault()
            : account.BranchId;
        state.Section = "overview";
        state.LoginError = "";
        state.SignedIn = true;

        if (account.Role != "Owner / Admin" && !account.BranchId.HasValue)
        {
            state.SignedIn = false;
            state.LoginError = "Your account has no assigned branch. Ask an Owner/Admin to assign one.";
            return;
        }
        if (account.Role != "Owner / Admin" &&
            !state.Branches.Any(branch => branch.Id == account.BranchId && branch.Status == "Active"))
        {
            state.SignedIn = false;
            state.LoginError = "Your assigned branch is inactive. Ask an Owner/Admin to assign you to an active branch.";
            return;
        }

        try
        {
            await app.LoadAuthorizedWorkspaceAsync(
                state.CurrentBranchId,
                allBranches: account.Role == "Owner / Admin" && !state.CurrentBranchId.HasValue,
                includeAllBranches: account.Role == "Owner / Admin");
            state.SessionRegistrationId = sessionAccessRegistry.Register(account.Id, state);
        }
        catch (Exception ex)
        {
            state.SignedIn = false;
            state.LoginError = $"Could not load your branch workspace: {ex.Message}";
        }
    }

    private async Task CompleteSignInAsync(StaffAccount account)
    {
        try
        {
            await app.LoadBranchDirectoryAsync();
        }
        catch (Exception ex)
        {
            state.LoginError = $"Could not load branch access details: {ex.Message}";
            return;
        }

        await ApplySignedInSessionAsync(account);
    }
}
