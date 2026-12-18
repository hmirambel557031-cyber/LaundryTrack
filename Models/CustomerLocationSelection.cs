namespace LaundryTrack.Models;

/// <summary>
/// Location details returned by the desktop Google Maps picker.
/// </summary>
public sealed record CustomerLocationSelection(
    string Address,
    double Latitude,
    double Longitude,
    string UnitNumber,
    string Landmark,
    string? PlaceId);
