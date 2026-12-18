namespace LaundryTrack.Models;

/// <summary>
/// Represents a laundry shop customer profile, contact details, and account creation date.
/// </summary>
/// <param name="First">Customer's first name.</param>
/// <param name="Last">Customer's last name or surname.</param>
/// <param name="Phone">Customer's primary mobile or contact phone number.</param>
/// <param name="Address">Customer's physical address or general location (optional).</param>
/// <param name="Joined">The date the customer was registered in the system.</param>
public sealed record Customer(string First, string Last, string Phone, string Address, DateTime Joined)
{
    /// <summary>Unique database primary key identifier.</summary>
    public long Id { get; init; }

    /// <summary>Optional map pin for pickup and delivery.</summary>
    public double? Latitude { get; init; }

    /// <summary>Optional map pin for pickup and delivery.</summary>
    public double? Longitude { get; init; }

    /// <summary>Apartment, unit, or suite number associated with the address.</summary>
    public string UnitNumber { get; init; } = "";

    /// <summary>Additional directions or a nearby landmark.</summary>
    public string Landmark { get; init; } = "";

    /// <summary>Optional Google Place ID for the selected address.</summary>
    public string? PlaceId { get; init; }

    /// <summary>Optional customer date of birth.</summary>
    public DateTime? DateOfBirth { get; init; }

    /// <summary>Optional customer gender for demographic reporting.</summary>
    public string Gender { get; init; } = "";

    /// <summary>Optional civil or marital status.</summary>
    public string CivilStatus { get; init; } = "";

    /// <summary>Optional occupation or livelihood.</summary>
    public string Occupation { get; init; } = "";

    /// <summary>True when the saved address includes a complete map pin.</summary>
    public bool HasCoordinates => Latitude.HasValue && Longitude.HasValue;

    /// <summary>Returns the formatted full name of the customer.</summary>
    public string Name => $"{First} {Last}";

    /// <summary>Returns the customer's current age, or null when a birth date is unavailable.</summary>
    public int? Age
    {
        get
        {
            if (!DateOfBirth.HasValue) return null;
            var today = DateTime.Today;
            var age = today.Year - DateOfBirth.Value.Year;
            if (DateOfBirth.Value.Date > today.AddYears(-age)) age--;
            return age >= 0 ? age : null;
        }
    }
}
