using LaundryTrack.Models.Requests;

namespace LaundryTrack.Services;

/// <summary>
/// Domain service for the shop's service menu and promotional discount rules.
/// </summary>
public sealed class CatalogService(LaundryDatabase database)
{
    private const int MaxDiscountNameLength = 80;
    private const int MaxDiscountCodeLength = 40;
    private static readonly HashSet<string> DiscountCategories = new(StringComparer.Ordinal)
    {
        "Promotion", "Senior citizen", "PWD", "Student", "Loyalty", "Birthday", "Referral", "Employee"
    };
    private static readonly HashSet<string> VerificationIdTypes = new(StringComparer.Ordinal)
    {
        "Senior Citizen", "PWD", "Student"
    };

    // =========================================================================
    // Services
    // =========================================================================

    /// <summary>
    /// Creates or updates a service offering.
    /// </summary>
    /// <param name="request">Service details submitted from the form.</param>
    /// <param name="existing">The currently loaded service menu, used for duplicate checks.</param>
    /// <returns>The saved service, or a failure result describing the validation error.</returns>
    public async Task<OperationResult<Service>> SaveServiceAsync(ServiceRequest request, IReadOnlyList<Service> existing)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Price <= 0 ||
            (request.Unit == "load" && (request.LoadCapacityKg ?? 0) <= 0))
        {
            return OperationResult<Service>.Fail("Enter a service name, valid price, and maximum load weight.");
        }

        if (existing.Any(x => x.Name.Equals(request.Name, StringComparison.OrdinalIgnoreCase) &&
                              x.Name != request.OriginalName))
        {
            return OperationResult<Service>.Fail("A service with that name already exists.");
        }

        var index = request.OriginalName is null
            ? -1
            : IndexOfService(existing, request.OriginalName);

        var service = new Service(
            request.Name,
            request.Unit,
            request.Price,
            index < 0 ? "New service" : existing[index].Description)
        {
            Id = index < 0 ? 0 : existing[index].Id,
            LoadCapacityKg = request.Unit == "load" ? request.LoadCapacityKg : null,
            Status = request.Status
        };

        await database.SaveServiceAsync(request.OriginalName, service);

        return OperationResult<Service>.Ok(
            service,
            index < 0 ? "Service added to your menu." : "Service updated.");
    }

    /// <summary>
    /// Archives a service so it can no longer be used on new orders.
    /// </summary>
    /// <param name="name">Name of the service to archive.</param>
    public async Task<OperationResult> ArchiveServiceAsync(string name)
    {
        await database.DeleteServiceAsync(name);
        return OperationResult.Ok("Service archived from the menu. Past orders remain available.");
    }

    // =========================================================================
    // Discounts
    // =========================================================================

    /// <summary>
    /// Validates discount rules, including code uniqueness, date ordering and the
    /// eligible-service condition.
    /// </summary>
    /// <param name="request">Discount details submitted from the form.</param>
    /// <param name="existing">The currently loaded discounts, used for code uniqueness.</param>
    /// <param name="services">The service menu, used for the eligible-service condition.</param>
    /// <returns>A failure result describing the first invalid rule, or a success result.</returns>
    public OperationResult ValidateDiscount(
        DiscountRequest request,
        IReadOnlyList<Discount> existing,
        IReadOnlyList<Service> services)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Length > MaxDiscountNameLength ||
            string.IsNullOrWhiteSpace(request.Code) || request.Code.Length > MaxDiscountCodeLength ||
            request.Value <= 0 || request.MinimumOrderAmount < 0 || request.MinimumQuantity < 0 ||
            request.MinimumWeightKg < 0 || request.MaximumDiscountAmount is <= 0 ||
            request.UsesPerCustomer is <= 0 || request.ValidDaysMask is < 0 or > 127 ||
            (request.Type == "Percent" && (request.Value < 1 || request.Value > 100)) ||
            (request.FirstOrderOnly && request.UsesPerCustomer != 1) ||
            request.Type is not ("Percent" or "Fixed amount" or "Fixed") ||
            (request.Type != "Percent" && request.MaximumDiscountAmount.HasValue) ||
            request.UsageLimit is <= 0 ||
            !DiscountCategories.Contains(request.Category) ||
            (request.RequiresVerification && !VerificationIdTypes.Contains(request.VerificationIdType ?? "")) ||
            (request.Category == "Senior citizen" &&
                (!request.RequiresVerification || request.VerificationIdType != "Senior Citizen")) ||
            (request.Category == "PWD" &&
                (!request.RequiresVerification || request.VerificationIdType != "PWD")))
        {
            return OperationResult.Fail(
                "Enter a valid name and code, a discount greater than zero, non-negative minimum amount and quantity, " +
                "positive optional caps and use limits, a valid ID type, and percentages from 1% to 100%.");
        }

        if (existing.Any(x => x.Code.Equals(request.Code, StringComparison.OrdinalIgnoreCase) &&
                              x.Id != (request.OriginalId ?? 0)))
        {
            return OperationResult.Fail("That discount code is already in use. Choose a different code.");
        }

        if (request.StartsAt.HasValue && request.EndsAt.HasValue && request.EndsAt.Value < request.StartsAt.Value)
        {
            return OperationResult.Fail(
                $"The end date ({request.EndsAt.Value:d}) must be on or after the start date ({request.StartsAt.Value:d}).");
        }

        if (!string.IsNullOrEmpty(request.EligibleService) &&
            !services.Any(s => s.Name == request.EligibleService))
        {
            return OperationResult.Fail("Choose a valid service condition.");
        }

        return OperationResult.Ok();
    }

    /// <summary>
    /// Persists a validated discount and returns the authoritative record loaded from storage.
    /// </summary>
    /// <param name="request">Validated discount details.</param>
    /// <returns>The saved discount, or a failure result when persistence fails.</returns>
    public async Task<OperationResult<Discount>> SaveDiscountAsync(DiscountRequest request)
    {
        var discount = new Discount(request.Name, request.Code, request.Type, request.Value, request.Status)
        {
            Id = request.OriginalId ?? 0,
            MinimumOrderAmount = request.MinimumOrderAmount,
            MinimumQuantity = request.MinimumQuantity,
            FirstOrderOnly = request.FirstOrderOnly,
            EligibleService = string.IsNullOrEmpty(request.EligibleService) ? null : request.EligibleService,
            StartsAt = request.StartsAt,
            EndsAt = request.EndsAt,
            UsageLimit = request.UsageLimit,
            Category = request.Category,
            RequiresVerification = request.RequiresVerification,
            VerificationIdType = request.RequiresVerification ? request.VerificationIdType : null,
            MaximumDiscountAmount = request.MaximumDiscountAmount,
            MinimumWeightKg = request.MinimumWeightKg,
            UsesPerCustomer = request.UsesPerCustomer,
            ExcludeAddOns = request.ExcludeAddOns,
            ValidDaysMask = request.ValidDaysMask
        };

        try
        {
            await database.SaveDiscountAsync(request.OriginalId, discount);
        }
        catch (Exception ex)
        {
            return OperationResult<Discount>.Fail($"The discount could not be saved. {ex.Message}");
        }

        if (request.OriginalId is null)
        {
            var data = await database.LoadWorkspaceAsync();
            var created = data.Discounts.FirstOrDefault(x => x.Code == request.Code) ?? discount;
            return OperationResult<Discount>.Ok(created, "Discount created.");
        }

        return OperationResult<Discount>.Ok(discount, "Discount updated.");
    }

    /// <summary>
    /// Archives a discount code so it can no longer be applied.
    /// </summary>
    /// <param name="id">Database id of the discount to archive.</param>
    public async Task<OperationResult> ArchiveDiscountAsync(long id)
    {
        await database.DeleteDiscountAsync(id);
        return OperationResult.Ok("Discount archived.");
    }

    private static int IndexOfService(IReadOnlyList<Service> services, string name)
    {
        for (var i = 0; i < services.Count; i++)
        {
            if (services[i].Name == name) return i;
        }
        return -1;
    }
}
