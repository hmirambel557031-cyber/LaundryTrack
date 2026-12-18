namespace LaundryTrack.Models;

/// <summary>
/// Represents a physical laundry shop branch location managed inside LaundryTrack,
/// including its Google Maps coordinates and place metadata.
/// </summary>
public sealed record Branch(
    string Name,
    string Address,
    string Phone,
    string ManagerName,
    string Status)
{
    /// <summary>Primary database key.</summary>
    public long Id { get; init; }

    /// <summary>Linked team account assigned as this branch's manager.</summary>
    public long? ManagerId { get; init; }

    /// <summary>Whether this location is the main branch or a sub-branch.</summary>
    public string BranchType { get; init; } = "Sub-branch";

    /// <summary>Optional Google Maps latitude coordinate.</summary>
    public double? Latitude { get; init; }

    /// <summary>Optional Google Maps longitude coordinate.</summary>
    public double? Longitude { get; init; }

    /// <summary>Optional Google Places identifier returned by Google Maps Autocomplete/Geocoding.</summary>
    public string? PlaceId { get; init; }

    /// <summary>Timestamp when the branch was registered.</summary>
    public DateTime CreatedAt { get; init; } = DateTime.Now;

    /// <summary>True when exact map coordinates are saved for this branch.</summary>
    public bool HasCoordinates => Latitude.HasValue && Longitude.HasValue;

    /// <summary>Builds a direct Google Maps link from pinned coordinates or the street address.</summary>
    public string GoogleMapsUrl => HasCoordinates
        ? FormattableString.Invariant($"https://www.google.com/maps/search/?api=1&query={Latitude!.Value:F6},{Longitude!.Value:F6}")
        : string.IsNullOrWhiteSpace(Address)
            ? "https://www.google.com/maps"
            : $"https://www.google.com/maps/search/?api=1&query={Uri.EscapeDataString(Address)}";
}
