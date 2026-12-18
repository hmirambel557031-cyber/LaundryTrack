using LaundryTrack.Models.Requests;
using LaundryTrack.Services;
using LaundryTrack.Views.Modals;

namespace LaundryTrack.Controllers;

/// <summary>Handles branch expense entry, editing, and archival workflows.</summary>
public sealed class ExpensesController(
    AppState state,
    AppController app,
    ExpenseService expenseService)
{
    public void OpenNewExpense()
    {
        if (!state.CanOpen("expenses") || !state.CurrentBranchId.HasValue)
        {
            app.Notify("Expenses are not available for this branch.");
            return;
        }

        state.ExpenseFormError = "";
        state.EditingExpense = null;
        state.Modal = "expense";
    }

    public void OpenEditExpense(Expense expense)
    {
        if (!state.CanOpen("expenses") || !state.CanManageOperations ||
            !state.Expenses.Any(item => item.Id == expense.Id))
            return;

        state.ExpenseFormError = "";
        state.EditingExpense = expense;
        state.Modal = "expense";
    }

    public async Task SaveExpenseAsync(ExpenseModal.ExpenseSaveArgs args)
    {
        state.ExpenseFormError = "";
        if (!state.CanOpen("expenses") || !state.CurrentBranchId.HasValue)
        {
            state.ExpenseFormError = "Expenses are not available for this branch.";
            return;
        }
        var original = args.Original is null
            ? null
            : state.Expenses.FirstOrDefault(item => item.Id == args.Original.Id);
        if (args.Original is not null && original is null)
        {
            state.ExpenseFormError = "This expense is not available in the selected branch.";
            return;
        }
        if (original is not null && !state.CanManageOperations)
        {
            state.ExpenseFormError = "Only the owner/admin or a manager can edit expenses.";
            return;
        }

        var request = new ExpenseRequest(
            original?.Id,
            args.Category,
            args.Description,
            args.Amount,
            args.Date,
            args.Payee,
            args.Method,
            args.Reference,
            original?.RecordedBy ?? "",
            original?.InventoryTransactionId);
        var validation = expenseService.Validate(request);
        if (validation.Failed)
        {
            state.ExpenseFormError = validation.Message;
            return;
        }

        var result = await expenseService.SaveAsync(request, state.CurrentUsername, state.CurrentBranchId);
        if (result.Failed || result.Value is null)
        {
            state.ExpenseFormError = result.Message;
            return;
        }

        var saved = result.Value;
        var index = state.Expenses.FindIndex(item => item.Id == saved.Id);
        if (index >= 0)
            state.Expenses[index] = saved;
        else
            state.Expenses.Insert(0, saved);

        state.EditingExpense = null;
        state.ExpenseFormError = "";
        state.Modal = "";
        app.Notify(result.Message);
    }

    public Task ArchiveExpenseAsync(Expense expense)
    {
        var existing = state.Expenses.FirstOrDefault(item => item.Id == expense.Id);
        if (!state.CanOpen("expenses") || !state.CanManageOperations ||
            !state.CurrentBranchId.HasValue || existing is null)
            return Task.CompletedTask;

        app.AskConfirmation(
            "EXPENSE",
            $"Delete {existing.Category.ToLowerInvariant()} expense?",
            $"₱{existing.Amount:N2} · {existing.Description}. This removes it from active totals but keeps its record.",
            "Delete",
            async () =>
            {
                var result = await expenseService.ArchiveAsync(expense.Id, state.CurrentBranchId);
                if (result.Succeeded)
                    state.Expenses.RemoveAll(item => item.Id == expense.Id);
                app.Notify(result.Message);
            },
            danger: true);

        return Task.CompletedTask;
    }
}
