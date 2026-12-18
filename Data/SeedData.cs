namespace LaundryTrack.Data;

/// <summary>
/// Defines the starter workspace content used the first time LaundryTrack runs
/// against an empty database, so the dashboard is not blank on first launch.
/// </summary>
public static class SeedData
{
    /// <summary>
    /// Builds starter shop branch locations with Google Maps coordinates.
    /// </summary>
    public static List<Branch> CreateInitialBranches() =>
    [
        new("Main Branch — Mandaluyong", "742 Shaw Blvd, Mandaluyong City, Metro Manila", "0917 555 0101", "Jordan Miller", "Active")
        {
            BranchType = "Main branch",
            Latitude = 14.5832,
            Longitude = 121.0509
        },
        new("BGC Express Branch", "26th St, Bonifacio Global City, Taguig, Metro Manila", "0917 555 0102", "Camille Santos", "Active")
        {
            BranchType = "Sub-branch",
            Latitude = 14.5495,
            Longitude = 121.0493
        }
    ];

    /// <summary>
    /// Builds the demo customers, services, orders, payments, and branches for a fresh install.
    /// </summary>
    /// <returns>A workspace snapshot ready to be persisted.</returns>
    public static WorkspaceData CreateInitialWorkspace()
    {
        var now = DateTime.Now;

        var customers = new List<Customer>
        {
            new("Mia", "Santos", "0917 238 4102", "Mandaluyong City", DateTime.Today.AddDays(-45))
            {
                DateOfBirth = new DateTime(1994, 5, 18), Gender = "Female", CivilStatus = "Single", Occupation = "Teacher"
            },
            new("Lucas", "Reyes", "0928 441 0927", "Makati City", DateTime.Today.AddDays(-32))
            {
                DateOfBirth = new DateTime(1988, 9, 3), Gender = "Male", CivilStatus = "Married", Occupation = "Engineer"
            },
            new("Sofia", "Garcia", "0915 665 3821", "Pasig City", DateTime.Today.AddDays(-28))
            {
                DateOfBirth = new DateTime(2001, 2, 11), Gender = "Female", CivilStatus = "Single", Occupation = "Student"
            },
            new("Noah", "Cruz", "0998 204 6183", "Quezon City", DateTime.Today.AddDays(-19))
            {
                DateOfBirth = new DateTime(1991, 7, 24), Gender = "Male", CivilStatus = "Single", Occupation = "Designer"
            },
            new("Amara", "Lim", "0917 820 5512", "Taguig City", DateTime.Today.AddDays(-12))
            {
                DateOfBirth = new DateTime(1976, 12, 8), Gender = "Female", CivilStatus = "Married", Occupation = "Business Owner"
            },
            new("Ethan", "Flores", "0920 447 9310", "Mandaluyong City", DateTime.Today.AddDays(-7))
            {
                DateOfBirth = new DateTime(1999, 4, 27), Gender = "Male", CivilStatus = "Single", Occupation = "Accountant"
            }
        };

        var orders = new List<Order>
        {
            new("LT-1048", customers[0].Name, "Wash & Fold", 6.2m, 85, now.Date.AddHours(9).AddMinutes(18), "Received", "Regular wash"),
            new("LT-1047", customers[1].Name, "Wash, Dry & Fold", 8.5m, 105, now.Date.AddHours(8).AddMinutes(42), "Order Processing", "Separate whites"),
            new("LT-1046", customers[2].Name, "Bedding & Linens", 3, 180, now.Date.AddDays(-1).AddHours(16).AddMinutes(10), "Ready for pickup", "2 comforters, 1 sheet"),
            new("LT-1045", customers[3].Name, "Wash & Fold", 5.8m, 85, now.Date.AddDays(-1).AddHours(14).AddMinutes(25), "Order Processing", ""),
            new("LT-1044", customers[4].Name, "Delicate Care", 2.4m, 150, now.Date.AddDays(-2).AddHours(11), "Released", ""),
            new("LT-1043", customers[5].Name, "Wash & Fold", 7.1m, 85, now.Date.AddDays(-2).AddHours(10), "Released", ""),
            new("LT-1042", customers[0].Name, "Express Service", 4, 135, now.Date.AddDays(-3).AddHours(13), "Released", "Express")
        };

        return new WorkspaceData
        {
            Customers = customers,
            Services = new()
            {
                new("Wash & Fold", "kg", 85, "Everyday care, neatly folded"),
                new("Wash, Dry & Fold", "kg", 105, "A complete clean and dry"),
                new("Bedding & Linens", "piece", 180, "Fresh, hotel-style linens"),
                new("Delicate Care", "kg", 150, "Gentle wash for special pieces"),
                new("Express Service", "kg", 135, "Fresh and ready in 6 hours")
            },
            Orders = orders,
            Payments = new()
            {
                new("LT-1044", orders[4].Total, "GCash", now.Date.AddHours(10)),
                new("LT-1043", orders[5].Total, "Cash", now.Date.AddHours(9).AddMinutes(30)),
                new("LT-1047", 300, "Cash", now.Date.AddHours(8).AddMinutes(50))
            },
            Branches = CreateInitialBranches()
        };
    }
}
