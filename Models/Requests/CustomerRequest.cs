namespace LaundryTrack.Models.Requests;

/// <summary>
/// Customer profile details submitted from the customer form.
/// </summary>
/// <param name="First">Customer's first name.</param>
/// <param name="Last">Customer's last name.</param>
/// <param name="Phone">Contact phone number.</param>
/// <param name="Address">Formatted address returned by the map picker.</param>
/// <param name="Latitude">Selected map latitude.</param>
/// <param name="Longitude">Selected map longitude.</param>
/// <param name="UnitNumber">Apartment, unit, or suite number.</param>
/// <param name="Landmark">Additional directions or nearby landmark.</param>
/// <param name="PlaceId">Optional Google Place ID.</param>
public sealed record CustomerRequest(
    string First,
    string Last,
    string Phone,
    string Address,
    double? Latitude = null,
    double? Longitude = null,
    string UnitNumber = "",
    string Landmark = "",
    string? PlaceId = null,
    DateTime? DateOfBirth = null,
    string Gender = "",
    string CivilStatus = "",
    string Occupation = "");
