namespace LaundryTrack.Models.Requests;

/// <summary>
/// Service offering details submitted from the service menu form.
/// </summary>
/// <param name="Name">Distinctive service name.</param>
/// <param name="Unit">Billing unit (kg, load, piece).</param>
/// <param name="Price">Price per unit.</param>
/// <param name="LoadCapacityKg">Maximum load weight, when the unit is "load".</param>
/// <param name="Status">"Active" or "Inactive".</param>
/// <param name="OriginalName">Previous name when editing an existing service; null when creating.</param>
public sealed record ServiceRequest(
    string Name,
    string Unit,
    decimal Price,
    decimal? LoadCapacityKg,
    string Status,
    string? OriginalName);
