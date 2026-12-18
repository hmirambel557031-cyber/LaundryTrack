using LaundryTrack.Views.Modals;
using LaundryTrack.Models.Requests;
using LaundryTrack.Services;

namespace LaundryTrack.Controllers;

/// <summary>
/// MVC Controller handling job order actions: opening modals, validating new orders,
/// confirming persistence, and advancing orders through their status lifecycle.
/// </summary>
public sealed class OrdersController(
    AppState state,
    AppController app,
    OrderService orderService,
    CustomerService customerService)
{
    /// <summary>Opens the New Order modal when permitted by the user's role.</summary>
    public void OpenNewOrder()
    {
        if (!state.CanOpen("orders") || !state.CurrentBranchId.HasValue)
        {
            app.Notify("Choose an assigned branch before creating an order.");
            return;
        }
        if (state.Role == "Laundry attendant")
        {
            app.Notify("Laundry attendants can update orders but cannot receive them.");
            return;
        }
        state.Modal = "order";
    }

    /// <summary>Opens the Order Details modal for the specified order.</summary>
    /// <param name="order">The order to inspect.</param>
    public void ShowOrder(Order order)
    {
        if (!state.CanOpen("orders") || !state.CurrentBranchId.HasValue ||
            !state.Orders.Any(candidate => candidate.Tag == order.Tag))
        {
            app.Notify("This order isn't available in your branch.");
            return;
        }
        state.SelectedOrder = order;
        state.Modal = "details";
    }

    /// <summary>
    /// Validates a new job order submission and opens a confirmation dialog before saving.
    /// </summary>
    /// <param name="args">Order form values submitted from <see cref="OrderModal"/>.</param>
    public Task SaveOrderAsync(OrderModal.OrderCreationArgs args)
    {
        if (!state.CanOpen("orders") || !state.CurrentBranchId.HasValue)
        {
            app.Notify("Choose an assigned branch before creating an order.");
            return Task.CompletedTask;
        }
        if (state.Role == "Laundry attendant")
        {
            app.Notify("Laundry attendants cannot receive orders.");
            return Task.CompletedTask;
        }
        if (!string.IsNullOrWhiteSpace(args.DiscountCode) && !state.CanOpen("discounts"))
        {
            app.Notify("You don't have access to apply discount codes.");
            return Task.CompletedTask;
        }

        var request = new NewOrderRequest(
            args.IsNewCustomer,
            args.CustomerId,
            new CustomerRequest(
                args.FirstName,
                args.LastName,
                args.PhoneNumber,
                args.Location?.Address ?? "",
                args.Location?.Latitude,
                args.Location?.Longitude,
                args.Location?.UnitNumber ?? "",
                args.Location?.Landmark ?? "",
                args.Location?.PlaceId),
            args.ServiceName,
            args.Quantity,
            args.Notes,
            args.DiscountCode,
            0,
            false);

        var existingCustomer = args.IsNewCustomer
            ? null
            : state.Customers.FirstOrDefault(x => x.Id == args.CustomerId);

        var validation = orderService.ValidateNewOrder(request, existingCustomer, state.Services);
        if (validation.Failed)
        {
            app.Notify(validation.Message);
            return Task.CompletedTask;
        }

        if (args.IsNewCustomer)
        {
            var activeBranch = state.Branches.FirstOrDefault(branch => branch.Id == state.CurrentBranchId);
            var customerValidation = customerService.Validate(request.NewCustomer, activeBranch);
            if (customerValidation.Failed)
            {
                app.Notify(customerValidation.Message);
                return Task.CompletedTask;
            }
        }

        var customer = args.IsNewCustomer
            ? new Customer(args.FirstName, args.LastName, args.PhoneNumber, request.NewCustomer.Address, DateTime.Today)
            {
                Latitude = request.NewCustomer.Latitude,
                Longitude = request.NewCustomer.Longitude,
                UnitNumber = request.NewCustomer.UnitNumber,
                Landmark = request.NewCustomer.Landmark,
                PlaceId = request.NewCustomer.PlaceId
            }
            : existingCustomer!;

        var service = orderService.ResolveService(request, state.Services)!;
        var discount = state.Discounts.FirstOrDefault(x =>
            x.Code.Equals(args.DiscountCode, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(args.DiscountCode) && discount?.Status != "Active")
        {
            app.Notify("Choose an active discount code.");
            return Task.CompletedTask;
        }

        var verified = discount?.RequiresVerification == true && args.DiscountEligibilityVerified;
        if (discount is not null)
        {
            var phone = args.IsNewCustomer ? args.PhoneNumber : existingCustomer!.Phone;
            var isFirstOrder = !DiscountRules.HasPreviousOrders(
                args.IsNewCustomer ? null : args.CustomerId,
                phone,
                state.Orders);
            var ineligibility = DiscountRules.GetIneligibility(
                discount,
                service.Price * args.Quantity,
                service.Name,
                service.Unit,
                args.Quantity,
                isFirstOrder,
                phone,
                state.Orders,
                DateTime.Today);
            if (ineligibility is not null)
            {
                app.Notify(ineligibility);
                return Task.CompletedTask;
            }
            if (discount.RequiresVerification && !verified)
            {
                app.Notify($"Verify the customer's {discount.VerificationIdType ?? "eligibility"} ID before applying this discount.");
                return Task.CompletedTask;
            }

            request = request with
            {
                DiscountAmount = DiscountRules.CalculateAmount(discount, service.Price * args.Quantity),
                DiscountEligibilityVerified = verified
            };
        }

        app.AskConfirmation(
            "NEW JOB ORDER",
            $"Create this job order for {customer.Name}?",
            $"Service: {service.Name} · Quantity: {args.Quantity:0.##} {service.Unit} · Estimated total: ₱{Math.Max(0, service.Price * args.Quantity - request.DiscountAmount):N2}",
            "Create job order",
            () => CreateConfirmedOrderAsync(request, customer, service));

        return Task.CompletedTask;
    }

    /// <summary>
    /// Advances an order one step through its workflow and notifies the user.
    /// </summary>
    /// <param name="order">Order to advance.</param>
    public async Task AdvanceOrderAsync(Order order)
    {
        if (!state.CanOpen("orders") || !state.Orders.Any(candidate => candidate.Tag == order.Tag))
        {
            app.Notify("This order isn't available in your branch.");
            return;
        }

        var result = await orderService.AdvanceAsync(
            order, state.Payments, state.Customers, state.CurrentUsername, state.CurrentUser, state.CurrentBranchId);

        if (result.Failed)
        {
            app.Notify(result.Message);
            return;
        }

        if (state.SelectedOrder?.Tag == order.Tag)
            state.SelectedOrder = result.Value;

        if (!string.IsNullOrEmpty(result.Message))
            app.Notify(result.Message);
    }

    private async Task CreateConfirmedOrderAsync(NewOrderRequest request, Customer customer, Service service)
    {
        if (request.IsNewCustomer)
        {
            var activeBranch = state.Branches.FirstOrDefault(branch => branch.Id == state.CurrentBranchId);
            var validation = customerService.Validate(request.NewCustomer, activeBranch);
            if (validation.Failed)
            {
                app.Notify(validation.Message);
                return;
            }
        }

        var result = await orderService.CreateAsync(
            request, customer, service, state.CurrentUsername, state.CurrentUser, state.Orders, state.CurrentBranchId);

        if (result.Failed || result.Value is null)
        {
            app.Notify(result.Message);
            return;
        }

        if (result.Value.CustomerCreated)
            state.Customers.Insert(0, result.Value.Customer);

        state.Orders.Insert(0, result.Value.Order);
        state.Modal = "";
        app.Notify(result.Message);
    }
}
