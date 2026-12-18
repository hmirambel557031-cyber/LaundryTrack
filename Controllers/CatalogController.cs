using LaundryTrack.Views.Modals;
using LaundryTrack.Models.Requests;
using LaundryTrack.Services;

namespace LaundryTrack.Controllers;

/// <summary>
/// MVC Controller handling the shop's service menu and discount offer workflows.
/// </summary>
public sealed class CatalogController(
    AppState state,
    AppController app,
    CatalogService catalogService)
{
    // =========================================================================
    // Services
    // =========================================================================

    /// <summary>Opens the New Service modal for Owner/Admin users.</summary>
    public void OpenNewService()
    {
        if (state.Role != "Owner / Admin")
        {
            app.Notify("Only the owner/admin can manage services.");
            return;
        }
        state.EditingService = null;
        state.Modal = "service";
    }

    /// <summary>Opens the Edit Service modal for the specified service.</summary>
    public void OpenEditService(Service service)
    {
        if (state.Role != "Owner / Admin")
        {
            app.Notify("Only the owner/admin can manage services.");
            return;
        }
        state.EditingService = service;
        state.Modal = "service";
    }

    /// <summary>Validates and saves a service offering (confirming edits first).</summary>
    public async Task SaveServiceAsync(ServiceModal.ServiceSaveArgs args)
    {
        if (state.Role != "Owner / Admin")
        {
            app.Notify("Only the owner/admin can manage services.");
            return;
        }

        if (string.IsNullOrWhiteSpace(args.ServiceName) || args.Price <= 0 ||
            (args.Unit == "load" && args.LoadCapacityKg <= 0))
        {
            app.Notify("Enter a service name, valid price, and maximum load weight.");
            return;
        }

        if (state.Services.Any(x => x.Name.Equals(args.ServiceName, StringComparison.OrdinalIgnoreCase) &&
                                    x.Name != args.OriginalName))
        {
            app.Notify("A service with that name already exists.");
            return;
        }

        var request = new ServiceRequest(
            args.ServiceName, args.Unit, args.Price, args.LoadCapacityKg, args.Status, args.OriginalName);

        var index = args.OriginalName is null ? -1 : state.Services.FindIndex(x => x.Name == args.OriginalName);
        if (index >= 0)
        {
            app.AskConfirmation(
                "SERVICE MENU",
                $"Save changes to {args.OriginalName}?",
                "The updated service details will be used for new orders.",
                "Save changes",
                () => PersistServiceAsync(request, index));
            return;
        }

        await PersistServiceAsync(request, index);
    }

    /// <summary>Prompts for confirmation and archives the specified service.</summary>
    public Task DeleteServiceAsync(Service service)
    {
        if (state.Role != "Owner / Admin") return Task.CompletedTask;

        app.AskConfirmation(
            "SERVICE MENU",
            $"Delete {service.Name}?",
            "It will be removed from new orders. Past orders will remain available.",
            "Delete",
            async () =>
            {
                var result = await catalogService.ArchiveServiceAsync(service.Name);
                state.Services.Remove(service);
                app.Notify(result.Message);
            },
            danger: true);

        return Task.CompletedTask;
    }

    private async Task PersistServiceAsync(ServiceRequest request, int index)
    {
        var result = await catalogService.SaveServiceAsync(request, state.Services);
        if (result.Failed || result.Value is null)
        {
            app.Notify(result.Message);
            return;
        }

        if (index >= 0) state.Services[index] = result.Value;
        else state.Services.Add(result.Value);

        state.EditingService = null;
        state.Modal = "";
        app.Notify(result.Message);
    }

    // =========================================================================
    // Discounts
    // =========================================================================

    /// <summary>Opens the New Discount modal for Owner/Admin users.</summary>
    public void OpenNewDiscount()
    {
        if (!state.CanManageOperations || !state.CanOpen("discounts"))
        {
            app.Notify("Only the owner/admin or a manager can manage discounts.");
            return;
        }
        state.DiscountFormError = "";
        state.EditingDiscount = null;
        state.Modal = "discount";
    }

    /// <summary>Opens the Edit Discount modal for the specified discount.</summary>
    public void OpenEditDiscount(Discount discount)
    {
        if (!state.CanOpen("discounts") || !state.CanManageOperations) return;
        state.DiscountFormError = "";
        state.EditingDiscount = discount;
        state.Modal = "discount";
    }

    /// <summary>Validates discount fields and queues the inline confirmation prompt.</summary>
    public Task SaveDiscountAsync(DiscountModal.DiscountSaveArgs args)
    {
        state.DiscountFormError = "";
        if (!state.CanOpen("discounts") || !state.CanManageOperations)
        {
            state.DiscountFormError = "Only the owner/admin or a manager can manage discounts.";
            return Task.CompletedTask;
        }

        var request = ToDiscountRequest(args);
        var validation = catalogService.ValidateDiscount(request, state.Discounts, state.Services);
        if (validation.Failed)
        {
            state.DiscountFormError = validation.Message;
            return Task.CompletedTask;
        }

        state.PendingDiscountSave = args;
        return Task.CompletedTask;
    }

    /// <summary>Cancels the pending discount confirmation prompt.</summary>
    public void CancelDiscountSave() => state.PendingDiscountSave = null;

    /// <summary>Persists the pending discount after confirmation.</summary>
    public async Task ConfirmDiscountSaveAsync()
    {
        if (!state.CanOpen("discounts") || !state.CanManageOperations)
        {
            state.PendingDiscountSave = null;
            state.DiscountFormError = "Only the owner/admin or a manager can manage discounts.";
            return;
        }
        if (state.PendingDiscountSave is null) return;
        var args = state.PendingDiscountSave;
        state.PendingDiscountSave = null;

        var result = await catalogService.SaveDiscountAsync(ToDiscountRequest(args));
        if (result.Failed || result.Value is null)
        {
            state.DiscountFormError = result.Message;
            return;
        }

        if (args.Original is null)
        {
            state.Discounts.Add(result.Value);
        }
        else
        {
            var index = state.Discounts.FindIndex(x => x.Id == args.Original.Id);
            if (index >= 0) state.Discounts[index] = result.Value;
        }

        state.EditingDiscount = null;
        state.Modal = "";
        app.Notify(result.Message);
    }

    /// <summary>Prompts for confirmation and archives the specified discount offer.</summary>
    public Task DeleteDiscountAsync(Discount discount)
    {
        if (!state.CanOpen("discounts") || !state.CanManageOperations) return Task.CompletedTask;

        app.AskConfirmation(
            "DISCOUNT OFFER",
            $"Delete discount {discount.Code}?",
            "It will no longer be available on new orders. Existing orders keep their recorded discount.",
            "Delete",
            async () =>
            {
                var result = await catalogService.ArchiveDiscountAsync(discount.Id);
                state.Discounts.Remove(discount);
                app.Notify(result.Message);
            },
            danger: true);

        return Task.CompletedTask;
    }

    private static DiscountRequest ToDiscountRequest(DiscountModal.DiscountSaveArgs args) => new(
        args.Name,
        args.Code,
        args.Type,
        args.Value,
        args.Status,
        args.MinimumOrderAmount,
        args.MinimumQuantity,
        args.FirstOrderOnly,
        args.EligibleService,
        args.StartsAt,
        args.EndsAt,
        args.UsageLimit,
        args.Category,
        args.RequiresVerification,
        args.VerificationIdType,
        args.MaximumDiscountAmount,
        args.MinimumWeightKg,
        args.UsesPerCustomer,
        args.ExcludeAddOns,
        args.ValidDaysMask,
        args.Original?.Id);
}
