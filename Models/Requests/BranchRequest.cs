namespace LaundryTrack.Models.Requests;

/// <summary>
/// Branch profile and Google Maps location details submitted from the branch form.
/// </summary>
/// <param name="OriginalId">Database id when editing an existing branch; null when creating.</param>
/// <param name="Name">Unique branch display name.</param>
/// <param name="Address">Formatted street/location address.</param>
/// <param name="Phone">Branch contact phone number.</param>
/// <param name="ManagerId">Linked manager account, when assigned.</param>
/// <param name="ManagerName">Manager name retained for legacy display.</param>
/// <param name="Status">"Active" or "Inactive".</param>
/// <param name="Latitude">Pinned Google Maps latitude, if selected.</param>
/// <param name="Longitude">Pinned Google Maps longitude, if selected.</param>
/// <param name="PlaceId">Google Places identifier, if selected.</param>
public sealed record BranchRequest(
    long? OriginalId,
    string Name,
    string Address,
    string Phone,
    long? ManagerId,
    string ManagerName,
    string Status,
    double? Latitude,
    double? Longitude,
    string? PlaceId,
    string BranchType);
