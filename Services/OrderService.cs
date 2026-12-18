using LaundryTrack.Models.Requests;

namespace LaundryTrack.Services;

/// <summary>
/// Domain service for laundry job orders: intake validation, persistence,
/// lifecycle transitions, pickup notifications and balance calculation.
/// </summary>
public sealed class OrderService(LaundryDatabase database, SemaphoreSmsSender smsSender)
{
    private const string Received = "Received";
    private const string Processing = "Order Processing";
    private const string ReadyForPickup = "Ready for pickup";
    private const string Released = "Released";
    private const int FirstEstimatedTag = 1049;

    /// <summary>
    /// Computes the remaining unpaid balance for an order.
    /// </summary>
    /// <param name="order">Order to evaluate.</param>
    /// <param name="payments">All recorded payments.</param>
    /// <returns>Outstanding balance in Philippine Pesos (never negative).</returns>
    public decimal Balance(Order order, IEnumerable<Payment> payments) =>
        Math.Max(0, order.Total - payments.Where(p => p.Tag == order.Tag).Sum(p => p.Amount));

    /// <summary>
    /// Validates an order intake request against the loaded customer and service data.
    /// </summary>
    /// <param name="request">Order intake details.</param>
    /// <param name="existingCustomer">The selected existing customer, or null when none matched.</param>
    /// <param name="services">The current service menu.</param>
    /// <returns>A failure result describing the first invalid field, or a success result.</returns>
    public OperationResult ValidateNewOrder(
        NewOrderRequest request,
        Customer? existingCustomer,
        IReadOnlyList<Service> services)
    {
        if (request.IsNewCustomer)
        {
            if (string.IsNullOrWhiteSpace(request.NewCustomer.First) ||
                string.IsNullOrWhiteSpace(request.NewCustomer.Last))
            {
                return OperationResult.Fail("Enter the new customer's first and last name.");
            }
        }
        else if (existingCustomer is null)
        {
            return OperationResult.Fail("Choose a previous customer to continue.");
        }

        var service = services.FirstOrDefault(x => x.Name == request.ServiceName && x.Status == "Active");
        if (service is null || request.Quantity <= 0)
            return OperationResult.Fail("Choose a service and enter a valid quantity.");

        return OperationResult.Ok();
    }

    /// <summary>
    /// Finds the active service matching the requested service name.
    /// </summary>
    /// <param name="request">Order intake details.</param>
    /// <param name="services">The current service menu.</param>
    /// <returns>The matching active service, or null when unavailable.</returns>
    public Service? ResolveService(NewOrderRequest request, IReadOnlyList<Service> services) =>
        services.FirstOrDefault(x => x.Name == request.ServiceName && x.Status == "Active");

    /// <summary>
    /// Persists a confirmed job order and creates the walk-in customer when required.
    /// </summary>
    /// <param name="request">Validated order intake details.</param>
    /// <param name="customer">The customer the order belongs to.</param>
    /// <param name="service">The service being purchased.</param>
    /// <param name="username">Username recorded as the order taker.</param>
    /// <param name="currentUser">Display name recorded in the status history.</param>
    /// <param name="existingOrders">Loaded orders, used to allocate the next claim tag.</param>
    /// <returns>The persisted order plus the customer that must appear in the list.</returns>
    public async Task<OperationResult<OrderCreationOutcome>> CreateAsync(
        NewOrderRequest request,
        Customer customer,
        Service service,
        string username,
        string currentUser,
        IReadOnlyList<Order> existingOrders,
        long? branchId)
    {
        var customerCreated = false;
        if (request.IsNewCustomer)
        {
            var customerId = await database.AddCustomerAsync(customer, username, branchId);
            customer = customer with { Id = customerId };
            customerCreated = true;
        }

        var nextTagNumber = existingOrders
            .Select(x =>
            {
                var separator = x.Tag.LastIndexOf('-');
                return separator >= 0 && int.TryParse(x.Tag.AsSpan(separator + 1), out var number) ? number : 0;
            })
            .DefaultIfEmpty(FirstEstimatedTag - 1)
            .Max() + 1;
        var tag = branchId.HasValue ? $"LT-{branchId.Value}-{nextTagNumber}" : $"LT-{nextTagNumber}";

        var order = new Order(
            tag,
            customer.Name,
            service.Name,
            request.Quantity,
            service.Price,
            DateTime.Now,
            Received,
            request.Notes,
            currentUser)
        {
            CustomerId = customer.Id,
            CustomerPhone = customer.Phone,
            DiscountCode = request.DiscountCode,
            DiscountAmount = request.DiscountAmount,
            DiscountEligibilityVerified = request.DiscountEligibilityVerified
        };

        await database.AddOrderAsync(order, service.Unit, username, branchId);

        return OperationResult<OrderCreationOutcome>.Ok(
            new OrderCreationOutcome(customer, order, customerCreated),
            $"Job order {order.Tag} created.");
    }

    /// <summary>
    /// Advances an order one step through its lifecycle, blocking release while a balance
    /// remains and sending a pickup SMS when the order becomes ready.
    /// </summary>
    /// <param name="order">Order to advance.</param>
    /// <param name="payments">All recorded payments.</param>
    /// <param name="customers">Loaded customers, used to resolve the pickup phone number.</param>
    /// <param name="username">Username performing the transition.</param>
    /// <param name="currentUser">Display name recorded in the status history.</param>
    /// <returns>The updated order and the message to surface to the user.</returns>
    public async Task<OperationResult<Order>> AdvanceAsync(
        Order order,
        IEnumerable<Payment> payments,
        IEnumerable<Customer> customers,
        string username,
        string currentUser,
        long? branchId)
    {
        var balance = Balance(order, payments);
        if (order.Status == ReadyForPickup && balance > 0)
            return OperationResult<Order>.Fail($"Payment is required before release. Balance due: ₱{balance:N2}.");

        var next = order.Status switch
        {
            Received => Processing,
            Processing => ReadyForPickup,
            ReadyForPickup => Released,
            _ => ""
        };

        if (next == "")
            return OperationResult<Order>.Ok(order);

        var at = DateTime.Now;
        await database.UpdateOrderStatusAsync(order.Tag, next, username, at, branchId);

        order.Status = next;
        if (next == Released) order.Released = at;
        order.StatusHistory.Add(new StatusUpdate(next, currentUser, at));

        if (next != ReadyForPickup)
            return OperationResult<Order>.Ok(order, $"{order.Tag} moved to {order.Status}.");

        var customer = customers.FirstOrDefault(x => x.Id == order.CustomerId);
        var sms = await smsSender.SendPickupReadyAsync(
            customer?.Phone,
            $"Hi {order.Customer}, your laundry is ready for pickup! Claim tag: {order.Tag}. " +
            $"Balance due: ₱{balance:N2}. Please show your claim tag at pickup. Thank you, LaundryTrack.");

        return OperationResult<Order>.Ok(order, $"{order.Tag} is ready for pickup. {sms.Detail}");
    }
}
