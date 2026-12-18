using LaundryTrack.Views.Modals;
using LaundryTrack.Models.Requests;
using LaundryTrack.Services;

namespace LaundryTrack.Controllers;

/// <summary>
/// MVC Controller handling payment transactions: recording new payments,
/// correcting existing transactions, archiving payments, and opening receipts.
/// </summary>
public sealed class PaymentsController(
    AppState state,
    AppController app,
    PaymentService paymentService)
{
    /// <summary>Opens the New Payment modal when permitted by the user's role.</summary>
    public void OpenNewPayment()
    {
        if (!state.CanOpen("payments") || !state.CurrentBranchId.HasValue)
        {
            app.Notify("Payments are not available for this branch.");
            return;
        }
        if (state.Role == "Laundry attendant")
        {
            app.Notify("Payments are not available for this role.");
            return;
        }
        state.Modal = "payment";
    }

    /// <summary>Records a new payment against an existing job order.</summary>
    public async Task SavePaymentAsync(PaymentModal.PaymentSaveArgs args)
    {
        if (!state.CanOpen("payments") || !state.CurrentBranchId.HasValue)
        {
            app.Notify("Payments are not available for this branch.");
            return;
        }
        if (state.Role == "Laundry attendant")
        {
            app.Notify("Payments are not available for this role.");
            return;
        }

        var request = new PaymentRequest(args.OrderTag, args.Amount, args.Method);
        var order = state.Orders.FirstOrDefault(o => o.Tag == args.OrderTag);

        var result = await paymentService.RecordAsync(request, order, state.Payments, state.CurrentUsername, state.CurrentBranchId);
        if (result.Failed || result.Value is null)
        {
            app.Notify(result.Message);
            return;
        }

        state.Payments.Insert(0, result.Value);
        state.Modal = "";
        app.Notify(result.Message);
    }

    /// <summary>Opens the Edit Payment modal populated with the selected transaction.</summary>
    public void OpenEditPayment(Payment payment)
    {
        if (!state.CanOpen("payments") || !state.CanManageOperations ||
            !state.Payments.Any(candidate => candidate.Id == payment.Id))
            return;
        state.EditingPayment = payment;
        state.Modal = "edit-payment";
    }

    /// <summary>Validates a payment edit and requests confirmation before persisting.</summary>
    public Task SavePaymentEditAsync(EditPaymentModal.EditPaymentSaveArgs args)
    {
        if (!state.CanOpen("payments") || !state.CanManageOperations || !state.CurrentBranchId.HasValue)
        {
            app.Notify("Enter a valid amount and date.");
            return Task.CompletedTask;
        }

        var request = new PaymentEditRequest(args.Payment, args.Amount, args.Method, args.Date);
        var order = args.Payment is null ? null : state.Orders.FirstOrDefault(x => x.Tag == args.Payment.Tag);
        var validation = paymentService.ValidateEdit(request, order, state.Payments);
        if (validation.Failed)
        {
            app.Notify(validation.Message);
            return Task.CompletedTask;
        }

        var original = args.Payment!;
        app.AskConfirmation(
            "TRANSACTION",
            $"Save changes to transaction {original.Tag}?",
            $"New amount: {(char)0x20B1}{args.Amount:N2} · Method: {args.Method} · Date: {args.Date:MMM d, yyyy}",
            "Save changes",
            () => PersistPaymentEditAsync(request));

        return Task.CompletedTask;
    }

    /// <summary>Prompts for confirmation and archives the specified payment transaction.</summary>
    public Task DeletePaymentAsync(Payment payment)
    {
        if (!state.CanOpen("payments") || !state.CanManageOperations || !state.CurrentBranchId.HasValue ||
            !state.Payments.Any(candidate => candidate.Id == payment.Id))
            return Task.CompletedTask;

        app.AskConfirmation(
            "TRANSACTION",
            $"Delete transaction {payment.Tag}?",
            $"{(char)0x20B1}{payment.Amount:N2} will be removed from active sales totals. The transaction record will be kept.",
            "Delete",
            async () =>
            {
                var result = await paymentService.ArchiveAsync(payment.Id, state.CurrentBranchId);
                state.Payments.Remove(payment);
                app.Notify(result.Message);
            },
            danger: true);

        return Task.CompletedTask;
    }

    /// <summary>Opens the Transaction Receipt modal for printing or viewing.</summary>
    public void OpenReceipt(Payment payment)
    {
        if (!state.CanOpen("payments") || !state.Payments.Any(candidate => candidate.Id == payment.Id))
        {
            app.Notify("This transaction isn't available in your branch.");
            return;
        }
        state.SelectedReceipt = payment;
        state.Modal = "receipt";
    }

    private async Task PersistPaymentEditAsync(PaymentEditRequest request)
    {
        var result = await paymentService.UpdateAsync(request, state.CurrentBranchId);
        if (result.Failed || result.Value is null)
        {
            app.Notify(result.Message);
            return;
        }

        var updated = result.Value;
        var index = state.Payments.FindIndex(x => x.Id == updated.Id);
        if (index >= 0) state.Payments[index] = updated;

        state.EditingPayment = null;
        state.Modal = "";
        app.Notify(result.Message);
    }
}
