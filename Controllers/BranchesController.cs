using LaundryTrack.Models.Requests;
using LaundryTrack.Services;
using LaundryTrack.Views.Modals;

namespace LaundryTrack.Controllers;

/// <summary>
/// MVC Controller handling shop branch management: opening modals,
/// creating, updating (with confirmation), and archiving branches.
/// </summary>
public sealed class BranchesController(
    AppState state,
    AppController app,
    BranchService branchService)
{
    /// <summary>Opens the Add Branch modal for Owner/Admin users.</summary>
    public void OpenNewBranch()
    {
        if (state.Role != "Owner / Admin")
        {
            app.Notify("Branch management is only available to the owner/admin.");
            return;
        }
        state.EditingBranch = null;
        state.Modal = "branch";
    }

    /// <summary>Opens the Edit Branch modal pre-populated with the selected branch.</summary>
    public void OpenEditBranch(Branch branch)
    {
        if (state.Role != "Owner / Admin")
        {
            app.Notify("Branch management is only available to the owner/admin.");
            return;
        }
        state.EditingBranch = branch;
        state.Modal = "branch";
    }

    /// <summary>
    /// Validates and saves a branch (immediate insert for new branches;
    /// confirmation prompt before updating an existing branch).
    /// </summary>
    public async Task SaveBranchAsync(BranchModal.BranchSaveArgs args)
    {
        if (state.Role != "Owner / Admin")
        {
            app.Notify("Branch management is only available to the owner/admin.");
            return;
        }

        var request = new BranchRequest(
            args.Original?.Id,
            args.Name,
            args.Address,
            args.Phone,
            args.ManagerId,
            args.ManagerName,
            args.Status,
            args.Latitude,
            args.Longitude,
            args.PlaceId,
            args.BranchType);

        var validation = branchService.Validate(request, state.Branches);
        if (!validation.Failed && request.ManagerId is not null &&
            !state.StaffMembers.Any(staff =>
                staff.Id == request.ManagerId &&
                staff.Role == "Manager" &&
                staff.BranchId == request.OriginalId))
        {
            validation = OperationResult.Fail("Choose a manager assigned to this branch.");
        }
        if (!validation.Failed && request.Status == "Inactive" && request.OriginalId is long branchId &&
            state.StaffMembers.Any(staff => staff.BranchId == branchId))
        {
            validation = OperationResult.Fail("Reassign this branch's team accounts before setting the branch inactive.");
        }
        if (!validation.Failed && request.Status == "Inactive" && request.OriginalId == state.CurrentBranchId)
        {
            validation = OperationResult.Fail("Switch to another branch before setting the working branch inactive.");
        }
        if (validation.Failed)
        {
            app.Notify(validation.Message);
            return;
        }

        if (args.Original is not null)
        {
            app.AskConfirmation(
                "BRANCHES",
                $"Save changes to {args.Original.Name}?",
                "The updated branch name and Google Maps location will take effect immediately.",
                "Save changes",
                () => PersistBranchAsync(request, isNew: false));
            return;
        }

        await PersistBranchAsync(request, isNew: true);
    }

    /// <summary>Prompts for confirmation and archives the specified branch.</summary>
    public Task DeleteBranchAsync(Branch branch)
    {
        if (state.Role != "Owner / Admin") return Task.CompletedTask;
        if (state.CurrentBranchId == branch.Id)
        {
            app.Notify("Switch to another branch before archiving the working branch.");
            return Task.CompletedTask;
        }

        app.AskConfirmation(
            "BRANCHES",
            $"Delete {branch.Name}?",
            "This branch will be removed from active branch listings.",
            "Delete",
            async () =>
            {
                var result = await branchService.ArchiveAsync(branch.Id);
                if (result.Failed)
                {
                    app.Notify(result.Message);
                    return;
                }
                state.Branches.Remove(branch);
                app.Notify(result.Message);
            },
            danger: true);

        return Task.CompletedTask;
    }

    private async Task PersistBranchAsync(BranchRequest request, bool isNew)
    {
        var result = await branchService.SaveAsync(request);
        if (result.Failed || result.Value is null)
        {
            app.Notify(result.Message);
            return;
        }

        if (isNew)
        {
            state.Branches.Add(result.Value);
        }
        else
        {
            var index = state.Branches.FindIndex(x => x.Id == result.Value.Id);
            if (index >= 0) state.Branches[index] = result.Value;
        }

        state.EditingBranch = null;
        state.Modal = "";
        app.Notify(result.Message);
    }
}
