using LaundryTrack.Models.Requests;

namespace LaundryTrack.Services;

/// <summary>
/// Domain service for customer profiles: validation, creation, updates and archival.
/// </summary>
public sealed class CustomerService(LaundryDatabase database, IConfiguration configuration)
{
    /// <summary>
    /// Validates the customer profile fields.
    /// </summary>
    /// <param name="request">Customer details to validate.</param>
    /// <returns>A failure result describing the first invalid field, or a success result.</returns>
    public OperationResult Validate(CustomerRequest request, Branch? activeBranch = null)
    {
        if (string.IsNullOrWhiteSpace(request.First) || string.IsNullOrWhiteSpace(request.Last))
            return OperationResult.Fail("Add the customer's first and last name.");

        if (request.Address.Length > 2000)
            return OperationResult.Fail("The selected address is too long.");
        if (request.UnitNumber.Length > 100)
            return OperationResult.Fail("Unit number must be 100 characters or fewer.");
        if (request.Landmark.Length > 255)
            return OperationResult.Fail("Landmark and delivery notes must be 255 characters or fewer.");
        if (request.PlaceId?.Length > 255)
            return OperationResult.Fail("The Google Place ID is invalid.");
        if (request.Gender.Length > 40)
            return OperationResult.Fail("Gender must be 40 characters or fewer.");
        if (request.CivilStatus.Length > 40)
            return OperationResult.Fail("Civil status must be 40 characters or fewer.");
        if (request.Occupation.Length > 100)
            return OperationResult.Fail("Occupation must be 100 characters or fewer.");
        if (request.DateOfBirth.HasValue && (request.DateOfBirth.Value.Date > DateTime.Today ||
                                             request.DateOfBirth.Value.Year < 1900))
            return OperationResult.Fail("Enter a valid birth date that is not in the future.");

        if (request.Latitude.HasValue != request.Longitude.HasValue)
            return OperationResult.Fail("The selected map location is incomplete. Pick the address again.");

        var hasAddressDetails = !string.IsNullOrWhiteSpace(request.Address) ||
                                !string.IsNullOrWhiteSpace(request.UnitNumber) ||
                                !string.IsNullOrWhiteSpace(request.Landmark) ||
                                !string.IsNullOrWhiteSpace(request.PlaceId);
        if (!request.Latitude.HasValue)
        {
            return hasAddressDetails
                ? OperationResult.Fail("Choose the address on the map so LaundryTrack can verify it is within the delivery area.")
                : OperationResult.Ok();
        }

        if (string.IsNullOrWhiteSpace(request.Address))
            return OperationResult.Fail("Choose an address on the map before saving its location.");

        if (!GeoDistance.IsValidCoordinate(request.Latitude.Value, request.Longitude!.Value))
            return OperationResult.Fail("The selected map coordinates are invalid. Pick the address again.");

        var shopLatitudeValue = activeBranch?.Latitude ?? configuration.GetValue<double?>("Delivery:ShopLatitude");
        var shopLongitudeValue = activeBranch?.Longitude ?? configuration.GetValue<double?>("Delivery:ShopLongitude");
        if (shopLatitudeValue is not double shopLatitude ||
            shopLongitudeValue is not double shopLongitude ||
            !GeoDistance.IsValidCoordinate(shopLatitude, shopLongitude))
        {
            return OperationResult.Fail("Set valid map coordinates for the active branch or Delivery:ShopLatitude/ShopLongitude before saving a delivery address.");
        }

        var radiusKm = configuration.GetValue<double?>("Delivery:RadiusKm") ?? 5;
        if (!double.IsFinite(radiusKm) || radiusKm <= 0 || radiusKm > 100)
            return OperationResult.Fail("The delivery radius configuration must be greater than 0 and no more than 100 km.");

        var distance = GeoDistance.Kilometers(shopLatitude, shopLongitude, request.Latitude.Value, request.Longitude.Value);
        var branchLabel = !string.IsNullOrWhiteSpace(activeBranch?.Name) ? activeBranch.Name : "the shop";
        if (distance > radiusKm)
            return OperationResult.Fail($"This address is {distance:0.0} km from {branchLabel}, outside the {radiusKm:0.#} km delivery radius.");

        return OperationResult.Ok();
    }

    /// <summary>
    /// Creates a new customer profile.
    /// </summary>
    /// <param name="request">Validated customer details.</param>
    /// <param name="username">Username of the staff member recording the customer.</param>
    /// <returns>The created customer carrying its database id.</returns>
    public async Task<OperationResult<Customer>> CreateAsync(
        CustomerRequest request,
        string username,
        long? branchId,
        Branch? activeBranch)
    {
        var validation = Validate(request, activeBranch);
        if (validation.Failed)
            return OperationResult<Customer>.Fail(validation.Message);

        var customer = new Customer(request.First.Trim(), request.Last.Trim(), request.Phone.Trim(), request.Address.Trim(), DateTime.Today)
        {
            Latitude = request.Latitude,
            Longitude = request.Longitude,
            UnitNumber = request.UnitNumber.Trim(),
            Landmark = request.Landmark.Trim(),
            PlaceId = request.PlaceId,
            DateOfBirth = request.DateOfBirth,
            Gender = request.Gender.Trim(),
            CivilStatus = request.CivilStatus.Trim(),
            Occupation = request.Occupation.Trim()
        };
        var id = await database.AddCustomerAsync(customer, username, branchId);

        return OperationResult<Customer>.Ok(customer with { Id = id }, "Customer added successfully.");
    }

    /// <summary>
    /// Updates an existing customer profile.
    /// </summary>
    /// <param name="customerId">Database id of the customer being edited.</param>
    /// <param name="request">Updated customer details.</param>
    /// <param name="joined">Original registration date, preserved across the edit.</param>
    /// <returns>The updated customer, or a failure result.</returns>
    public async Task<OperationResult<Customer>> UpdateAsync(
        long customerId,
        CustomerRequest request,
        DateTime joined,
        long? branchId,
        Branch? activeBranch)
    {
        var validation = Validate(request, activeBranch);
        if (validation.Failed)
            return OperationResult<Customer>.Fail(validation.Message);

        var updated = new Customer(
            request.First.Trim(),
            request.Last.Trim(),
            request.Phone.Trim(),
            request.Address.Trim(),
            joined)
        {
            Id = customerId,
            Latitude = request.Latitude,
            Longitude = request.Longitude,
            UnitNumber = request.UnitNumber.Trim(),
            Landmark = request.Landmark.Trim(),
            PlaceId = request.PlaceId,
            DateOfBirth = request.DateOfBirth,
            Gender = request.Gender.Trim(),
            CivilStatus = request.CivilStatus.Trim(),
            Occupation = request.Occupation.Trim()
        };
        await database.UpdateCustomerAsync(customerId, updated, branchId);

        return OperationResult<Customer>.Ok(updated, "Customer updated successfully.");
    }

    /// <summary>
    /// Soft-deletes a customer, preserving their order history.
    /// </summary>
    /// <param name="customerId">Database id of the customer to archive.</param>
    /// <returns>A failure result when the customer was already archived or missing.</returns>
    public async Task<OperationResult> ArchiveAsync(long customerId, long? branchId)
    {
        try
        {
            await database.DeleteCustomerAsync(customerId, branchId);
            return OperationResult.Ok("Customer archived. Its order history was kept.");
        }
        catch (InvalidOperationException ex)
        {
            return OperationResult.Fail(ex.Message);
        }
    }
}
