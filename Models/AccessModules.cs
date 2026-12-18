using System.Text.Json;

namespace LaundryTrack.Models;

public static class AccessModules
{
    public static readonly (string Key, string Label)[] Assignable =
    {
        ("overview", "Overview"),
        ("orders", "Job orders"),
        ("customers", "Customers"),
        ("payments", "Transactions"),
        ("expenses", "Expenses"),
        ("inventory", "Inventory"),
        ("services", "Services"),
        ("discounts", "Discounts"),
        ("pos", "Revenue"),
        ("reports", "Reports"),
        ("branches", "My branch")
    };

    public static string[] DefaultsFor(string role) => role switch
    {
        "Manager" => new[] { "overview", "orders", "customers", "payments", "expenses", "inventory", "services", "discounts", "pos", "reports" },
        "Front desk staff" => new[] { "overview", "orders", "payments", "inventory" },
        _ => Array.Empty<string>()
    };

    public static string[] Deserialize(string? json, string role)
    {
        if (string.IsNullOrWhiteSpace(json))
            return DefaultsFor(role);

        try
        {
            return (JsonSerializer.Deserialize<string[]>(json) ?? Array.Empty<string>())
                .Where(key => Assignable.Any(module => module.Key == key))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
        }
        catch (JsonException)
        {
            return Array.Empty<string>();
        }
    }

    public static string Serialize(IEnumerable<string> keys)
    {
        var allowed = keys
            .Where(key => Assignable.Any(module => module.Key == key))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return JsonSerializer.Serialize(allowed);
    }
}
