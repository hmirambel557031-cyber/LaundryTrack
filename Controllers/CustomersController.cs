using LaundryTrack.Models.Requests;
using LaundryTrack.Services;

namespace LaundryTrack.Controllers;

/// <summary>
/// MVC Controller handling customer profile actions: opening modals,
/// creating, updating (with confirmation), and archiving customers.
/// </summary>
public sealed class CustomersController(
    AppState state,
    AppController app,
    CustomerService customerService)
{
    /// <summary>Opens the New Customer modal for Owner/Admin users.</summary>
    public void OpenNewCustomer()
    {
        if (!state.CanOpen("customers") || !state.CanManageOperations)
        {
            app.Notify("Customer management is only available to the owner/admin.");
            return;
        }
        state.EditingCustomer = null;
        state.Modal = "customer";
    }

    /// <summary>Opens the Edit Customer modal populated with the selected customer.</summary>
    /// <param name="customer">Customer record to edit.</param>
    public void OpenEditCustomer(Customer customer)
    {
        if (!state.CanOpen("customers") || !state.CanManageOperations)
        {
            app.Notify("Customer management is only available to the owner/admin.");
            return;
        }
        if (!state.Customers.Any(candidate => candidate.Id == customer.Id))
        {
            app.Notify("This customer isn't available in your branch.");
            return;
        }
        state.EditingCustomer = customer;
        state.Modal = "customer";
    }

    /// <summary>
    /// Validates and saves a customer profile (immediate insert for new customers;
    /// confirmation prompt before updating an existing customer).
    /// </summary>
    public async Task SaveCustomerAsync((Customer? Original, string First, string Last, string Phone, CustomerLocationSelection? Location,
        DateTime? DateOfBirth, string Gender, string CivilStatus, string Occupation) args)
    {
        if (!state.CanOpen("customers") || !state.CanManageOperations || !state.CurrentBranchId.HasValue)
        {
            app.Notify("Customer management is only available to the owner/admin.");
            return;
        }

        var location = args.Location;
        var request = new CustomerRequest(
            args.First,
            args.Last,
            args.Phone,
            location?.Address ?? args.Original?.Address ?? "",
            location?.Latitude,
            location?.Longitude,
            location?.UnitNumber ?? args.Original?.UnitNumber ?? "",
            location?.Landmark ?? args.Original?.Landmark ?? "",
            location is null ? args.Original?.PlaceId : location.PlaceId,
            args.DateOfBirth,
            args.Gender,
            args.CivilStatus,
            args.Occupation);
        var activeBranch = state.Branches.FirstOrDefault(branch => branch.Id == state.CurrentBranchId);
        var validation = customerService.Validate(request, activeBranch);
        if (validation.Failed)
        {
            app.Notify(validation.Message);
            return;
        }

        if (args.Original is not null)
        {
            var original = args.Original;
            app.AskConfirmation(
                "CUSTOMER PROFILE",
                $"Save changes to {original.Name}'s customer profile?",
                "The updated name and location will appear on future records.",
                "Save changes",
                () => UpdateConfirmedCustomerAsync(original, request));
            return;
        }

        var result = await customerService.CreateAsync(request, state.CurrentUsername, state.CurrentBranchId, activeBranch);
        if (result.Failed || result.Value is null)
        {
            app.Notify(result.Message);
            return;
        }

        state.Customers.Insert(0, result.Value);
        state.Modal = "";
        app.Notify(result.Message);
    }

    /// <summary>Prompts for confirmation and archives the specified customer.</summary>
    /// <param name="customer">Customer profile to archive.</param>
    public Task DeleteCustomerAsync(Customer customer)
    {
        if (!state.CanOpen("customers") || !state.CanManageOperations || !state.CurrentBranchId.HasValue ||
            !state.Customers.Any(candidate => candidate.Id == customer.Id))
            return Task.CompletedTask;

        app.AskConfirmation(
            "CUSTOMER PROFILE",
            $"Delete {customer.Name}?",
            "The customer profile will be hidden. Their existing order history will be kept.",
            "Delete",
            async () =>
            {
                var result = await customerService.ArchiveAsync(customer.Id, state.CurrentBranchId);
                if (result.Failed)
                {
                    app.Notify(result.Message);
                    return;
                }
                state.Customers.Remove(customer);
                app.Notify(result.Message);
            },
            danger: true);

        return Task.CompletedTask;
    }

    private async Task UpdateConfirmedCustomerAsync(Customer original, CustomerRequest request)
    {
        if (!state.CanOpen("customers") || !state.CanManageOperations || !state.CurrentBranchId.HasValue)
        {
            app.Notify("Customer access is unavailable in this branch.");
            return;
        }
        var activeBranch = state.Branches.FirstOrDefault(branch => branch.Id == state.CurrentBranchId);
        var result = await customerService.UpdateAsync(original.Id, request, original.Joined, state.CurrentBranchId, activeBranch);
        if (result.Failed || result.Value is null)
        {
            app.Notify(result.Message);
            return;
        }

        var updated = result.Value;
        var index = state.Customers.FindIndex(x => x.Id == original.Id);
        if (index >= 0) state.Customers[index] = updated;

        foreach (var order in state.Orders.Where(x => x.CustomerId == original.Id))
        {
            order.Customer = updated.Name;
            order.CustomerPhone = updated.Phone;
        }

        state.EditingCustomer = null;
        state.Modal = "";
        app.Notify(result.Message);
    }
}
