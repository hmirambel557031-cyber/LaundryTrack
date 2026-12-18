using LaundryTrack.Models.Requests;

namespace LaundryTrack.Services;

/// <summary>
/// Domain service for payment transactions: recording, correcting and archiving
/// financial entries against job orders.
/// </summary>
public sealed class PaymentService(LaundryDatabase database)
{
    /// <summary>
    /// Computes the remaining unpaid balance for an order.
    /// </summary>
    /// <param name="order">Order to evaluate.</param>
    /// <param name="payments">All recorded payments.</param>
    /// <returns>Outstanding balance in Philippine Pesos (never negative).</returns>
    public decimal Balance(Order order, IEnumerable<Payment> payments) =>
        Math.Max(0, order.Total - payments.Where(p => p.Tag == order.Tag).Sum(p => p.Amount));

    /// <summary>
    /// Records a payment against an order, rejecting overpayments.
    /// </summary>
    /// <param name="request">Payment details submitted from the form.</param>
    /// <param name="order">The order being paid, or null when the tag did not match.</param>
    /// <param name="payments">All recorded payments, used to compute the outstanding balance.</param>
    /// <param name="username">Username of the staff member receiving the payment.</param>
    /// <returns>The recorded payment, or a failure result.</returns>
    public async Task<OperationResult<Payment>> RecordAsync(
        PaymentRequest request,
        Order? order,
        IEnumerable<Payment> payments,
        string username,
        long? branchId)
    {
        if (order is null || request.Amount <= 0)
            return OperationResult<Payment>.Fail("Choose an order and enter a valid amount.");

        var balance = Balance(order, payments);
        if (request.Amount > balance)
            return OperationResult<Payment>.Fail($"The remaining balance is ₱{balance:N2}.");

        var payment = new Payment(order.Tag, request.Amount, request.Method, DateTime.Now);
        await database.AddPaymentAsync(payment, username, branchId);

        return OperationResult<Payment>.Ok(payment, "Payment recorded successfully.");
    }

    /// <summary>
    /// Validates a transaction correction so the amended amount cannot exceed the order total.
    /// </summary>
    /// <param name="request">Correction details submitted from the form.</param>
    /// <param name="order">The order the transaction belongs to.</param>
    /// <param name="payments">All recorded payments.</param>
    /// <returns>A failure result describing the invalid amount, or a success result.</returns>
    public OperationResult ValidateEdit(PaymentEditRequest request, Order? order, IEnumerable<Payment> payments)
    {
        if (request.Original is null || request.Amount <= 0)
            return OperationResult.Fail("Enter a valid amount and date.");

        var otherPaid = payments
            .Where(x => x.Tag == request.Original.Tag && x.Id != request.Original.Id)
            .Sum(x => x.Amount);

        if (order is null || request.Amount > order.Total - otherPaid)
            return OperationResult.Fail("This amount would exceed the order total.");

        return OperationResult.Ok();
    }

    /// <summary>
    /// Applies a validated correction to a recorded transaction.
    /// </summary>
    /// <param name="request">Validated correction details.</param>
    /// <returns>The updated payment, or a failure result.</returns>
    public async Task<OperationResult<Payment>> UpdateAsync(PaymentEditRequest request, long? branchId)
    {
        var updated = new Payment(request.Original.Tag, request.Amount, request.Method, request.Date)
        {
            Id = request.Original.Id
        };

        await database.UpdatePaymentAsync(updated.Id, updated.Amount, updated.Method, updated.Date, branchId);

        return OperationResult<Payment>.Ok(updated, "Transaction updated.");
    }

    /// <summary>
    /// Soft-deletes a payment transaction while retaining the record.
    /// </summary>
    /// <param name="paymentId">Database id of the transaction to archive.</param>
    public async Task<OperationResult> ArchiveAsync(long paymentId, long? branchId)
    {
        await database.DeletePaymentAsync(paymentId, branchId);
        return OperationResult.Ok("Transaction archived. Its record was kept.");
    }
}
