# LaundryTrack

LaundryTrack is a laundry shop management application built with ASP.NET Core Razor Components and .NET 10. It includes a WPF desktop host for Windows and uses MySQL for persistence.

## Features

- Job-order intake, tracking, stage updates, and order details
- Customer and branch management
- Payments and transaction reporting
- Expenses and inventory tracking
- Services and discount rules
- Staff accounts, roles, permissions, and branch access
- Reports and owner point-of-sale comparisons
- Optional Google Maps location picking in the desktop application
- Optional Semaphore SMS notifications

## Technology

- .NET 10
- ASP.NET Core Razor Components (interactive server Blazor)
- MySQL
- WPF and Microsoft Edge WebView2 for the Windows desktop host

## Project Structure

```text
LaundryTrack/
├── Controllers/                 MVC/API controllers
├── Data/                        Database access and seed data
├── Models/                      Domain models and request types
├── Services/                    Application services and integrations
├── Views/                       Razor components, layouts, pages, and modals
├── wwwroot/                     Static assets and styles
├── LaundryTrack.Desktop/        WPF desktop host
├── appsettings.json
├── appsettings.Development.json
├── appsettings.Local.example.json
├── LaundryTrack.csproj
└── LaundryTrack.sln             Solution file, when present
```

## Prerequisites

- .NET 10 SDK
- A MySQL server/database
- Windows 10/11 for the WPF desktop host
- Microsoft Edge WebView2 Runtime for the desktop host

## Database configuration

The application requires a MySQL connection. It accepts either:

- `ConnectionStrings__LaundryTrack`
- `MYSQL_ADDON_URI`
- `MYSQL_URL`
- `ConnectionStrings:LaundryTrack` in configuration

The environment variables can contain a standard MySQL connection string or a URI such as:

```text
mysql://USER:PASSWORD@HOST:3306/DATABASE
```

PowerShell example:

```powershell
$env:MYSQL_URL = 'mysql://USER:PASSWORD@HOST:3306/DATABASE'
dotnet run --project .\LaundryTrack.csproj
```

Do not commit database passwords or private API keys. `appsettings.Local.json` is for local configuration and should remain excluded from source control.

## Run the web application

From the repository root:

```powershell
dotnet restore
dotnet run --project .\LaundryTrack.csproj
```

Use the URL printed by `dotnet run`, normally an HTTPS or HTTP localhost address.

## Run the desktop application

From Windows PowerShell:

```powershell
dotnet run --project .\LaundryTrack.Desktop\LaundryTrack.Desktop.csproj
```

The desktop project references the web project and hosts it locally. Database configuration must be available to the desktop process.

## Google Maps configuration

The desktop location picker requires Google Maps configuration, billing/API enablement, a Google Maps Map ID, and an internet connection.

1. In Google Cloud, enable the Maps JavaScript API, Places API (New), and Geocoding API.
2. Create a Maps Map ID for Advanced Markers.
3. Copy `appsettings.Local.example.json` to `appsettings.Local.json`.
4. Set `GoogleMapsDesktop:ApiKey` and `GoogleMapsDesktop:MapId`.
5. Restrict the key appropriately for desktop use.

The desktop project copies `appsettings.Local.json` to its output when the file exists. Do not commit this file or a real API key.

## Local configuration

`appsettings.Local.example.json` contains desktop-only Google Maps and delivery examples:

```json
{
  "GoogleMapsDesktop": {
    "ApiKey": "ADD_YOUR_RESTRICTED_API_KEY",
    "MapId": "ADD_YOUR_MAP_ID"
  },
  "Delivery": {
    "RadiusKm": 5
  }
}
```

Additional settings used by the application may be supplied through `appsettings.Local.json` or environment variables.

## Main modules

| Module | Purpose |
| --- | --- |
| Overview | Dashboard and daily activity |
| Job orders | Laundry order workflow and details |
| Customers | Customer records and location data |
| Transactions | Payments and balances |
| Expenses | Branch operating expenses |
| Inventory | Supplies and stock movements |
| Services | Service catalog and pricing |
| Discounts | Promotions and eligibility rules |
| Point of sale | Owner-focused sales and expense comparisons |
| Reports | Operational and financial summaries |
| Team access | Staff accounts and module permissions |
| Branches | Branch setup and working-branch selection |

## Security

- Use environment variables or ignored local configuration for secrets.
- Restrict API keys to the required APIs and allowed usage.
- Review staff roles and branch permissions before granting access.
- Keep MySQL credentials and production configuration outside source control.

## Contributing

1. Create a feature branch.
2. Make focused changes.
3. Run restore/build checks before opening a pull request.
4. Do not commit credentials, local database configuration, build output, or secrets.
