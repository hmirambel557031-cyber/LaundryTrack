using LaundryTrack.Views.Modals;
using LaundryTrack.Models;
using LaundryTrack.Models.Requests;
using LaundryTrack.Services;

namespace LaundryTrack.Controllers;

/// <summary>
/// MVC Controller handling team access and staff account management.
/// </summary>
public sealed class TeamController(
    AppState state,
    AppController app,
    StaffService staffService,
    SessionAccessRegistry sessionAccessRegistry)
{
    /// <summary>Opens the New Staff Account modal.</summary>
    public void OpenNewStaff()
    {
        if (!state.CanOpen("team")) return;
        if (state.Role == "Manager" &&
            !state.Branches.Any(branch => branch.Id == state.CurrentBranchId && branch.Status == "Active"))
        {
            app.Notify("Your account must be assigned to an active branch to create staff accounts.");
            return;
        }
        state.EditingStaff = null;
        state.Modal = "account";
    }

    /// <summary>Opens the Edit Staff Account modal populated with the selected member.</summary>
    public void OpenEditStaff(StaffMember staff)
    {
        if (state.Role != "Owner / Admin") return;
        state.EditingStaff = staff;
        state.Modal = "account";
    }

    /// <summary>Validates and saves a staff account (confirming updates first).</summary>
    public async Task SaveStaffAsync(StaffModal.StaffSaveArgs args)
    {
        var managerLimited = state.Role == "Manager";
        if (!state.CanOpen("team") || (state.Role != "Owner / Admin" && !managerLimited)) return;
        if (managerLimited && (args.Original is not null || !state.CurrentBranchId.HasValue))
        {
            app.Notify("Managers can only create Front desk accounts for their assigned branch.");
            return;
        }

        var role = managerLimited ? "Front desk staff" : args.Role;
        var branchId = role == "Owner / Admin"
            ? null
            : managerLimited
                ? state.CurrentBranchId
                : args.BranchId;
        var permissionKeysJson = role == "Owner / Admin"
            ? ""
            : managerLimited
                ? AccessModules.Serialize(AccessModules.DefaultsFor(role))
                : AccessModules.Serialize(AccessModules.Deserialize(args.PermissionKeysJson, role));

        var request = new StaffRequest(
            args.Original?.Id,
            args.Name,
            args.Username,
            args.Email,
            role,
            args.Password,
            branchId,
            permissionKeysJson);

        var validation = staffService.Validate(request);
        if (!validation.Failed && request.Role != "Owner / Admin" &&
            !state.Branches.Any(branch => branch.Id == request.BranchId && branch.Status == "Active"))
        {
            validation = OperationResult.Fail("Assign this employee to an active branch.");
        }
        if (!validation.Failed && args.Original is not null &&
            state.Branches.Any(branch =>
                branch.ManagerId == args.Original.Id &&
                (request.Role != "Manager" || request.BranchId != branch.Id)))
        {
            validation = OperationResult.Fail("Assign another manager to this branch before changing this account's role or branch.");
        }
        if (validation.Failed)
        {
            app.Notify(validation.Message);
            return;
        }

        if (args.Original is not null)
        {
            app.AskConfirmation(
                "TEAM ACCESS",
                $"Save changes to {args.Original.Name}'s account?",
                "The updated account details will take effect immediately.",
                "Save changes",
                () => PersistStaffAsync(args.Original.Username, request));
            return;
        }

        await PersistStaffAsync(null, request);
    }

    /// <summary>Prompts for confirmation and archives a staff account.</summary>
    public Task DeleteStaffAsync(StaffMember staff)
    {
        if (state.Role != "Owner / Admin" || !state.CanOpen("team")) return Task.CompletedTask;

        if (staff.Username == state.CurrentUsername)
        {
            app.Notify("You cannot archive the account you're signed in with.");
            return Task.CompletedTask;
        }
        if (state.Branches.Any(branch => branch.ManagerId == staff.Id))
        {
            app.Notify("Assign another manager to this branch before archiving this account.");
            return Task.CompletedTask;
        }

        app.AskConfirmation(
            "TEAM ACCESS",
            $"Delete {staff.Name}'s staff account?",
            "They will no longer be able to sign in. Their past activity will remain in the records.",
            "Delete",
            async () =>
            {
                var result = await staffService.ArchiveAsync(staff.Id);
                if (result.Failed)
                {
                    app.Notify(result.Message);
                    return;
                }
                sessionAccessRegistry.Revoke(staff.Id);
                state.StaffMembers.Remove(staff);
                app.Notify(result.Message);
            },
            danger: true);

        return Task.CompletedTask;
    }

    private async Task PersistStaffAsync(string? originalUsername, StaffRequest request)
    {
        var result = await staffService.SaveAsync(request);
        if (result.Failed)
        {
            app.Notify(result.Message);
            return;
        }

        state.StaffMembers = await staffService.LoadAsync();
        if (request.OriginalId is long updatedStaffId)
            sessionAccessRegistry.Revoke(updatedStaffId);

        if (originalUsername == state.CurrentUsername)
        {
            var currentBranchId = state.CurrentBranchId;
            state.CurrentUser = request.Name;
            state.CurrentUsername = request.Username;
            state.Role = request.Role;
            state.CurrentBranchId = request.Role == "Owner / Admin"
                ? currentBranchId ?? state.Branches.Where(branch => branch.Status == "Active").OrderBy(branch => branch.Id).Select(branch => (long?)branch.Id).FirstOrDefault()
                : request.BranchId;
            state.PermissionKeysJson = request.PermissionKeysJson;
            if (!state.CanOpen(state.Section))
                state.Section = "overview";
            await app.LoadAuthorizedWorkspaceAsync(
                state.CurrentBranchId,
                allBranches: request.Role == "Owner / Admin" && !state.CurrentBranchId.HasValue,
                includeAllBranches: request.Role == "Owner / Admin");
        }

        state.EditingStaff = null;
        state.Modal = "";
        app.Notify(result.Message);
    }
}
