namespace LaundryTrack.Services;

/// <summary>
/// Geographic coordinate validation and straight-line distance helpers.
/// </summary>
public static class GeoDistance
{
    private const double EarthRadiusKilometers = 6371.0088;

    public static bool IsValidCoordinate(double latitude, double longitude) =>
        double.IsFinite(latitude) &&
        double.IsFinite(longitude) &&
        latitude is >= -90 and <= 90 &&
        longitude is >= -180 and <= 180;

    public static double Kilometers(double latitude1, double longitude1, double latitude2, double longitude2)
    {
        var latitudeDelta = ToRadians(latitude2 - latitude1);
        var longitudeDelta = ToRadians(longitude2 - longitude1);
        var firstLatitude = ToRadians(latitude1);
        var secondLatitude = ToRadians(latitude2);
        var haversine = Math.Pow(Math.Sin(latitudeDelta / 2), 2) +
                        Math.Cos(firstLatitude) * Math.Cos(secondLatitude) *
                        Math.Pow(Math.Sin(longitudeDelta / 2), 2);

        return EarthRadiusKilometers * 2 * Math.Asin(Math.Sqrt(Math.Clamp(haversine, 0, 1)));
    }

    private static double ToRadians(double degrees) => degrees * Math.PI / 180;
}
