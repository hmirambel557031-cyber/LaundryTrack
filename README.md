# LaundryTrack

A laundry shop management system built with ASP.NET Core Blazor (Server-Interactive) and .NET 10, featuring a desktop host via WPF and WebView2.

---

## Workspace Directory Structure

All files have been organized into clean, dedicated directories with accurate labels:

```
LaundryTrack/
├── Models/                          # Domain data entities and records
│   ├── Customer.cs                  # Customer profile model
│   ├── Discount.cs                  # Discount promotion and conditions model
│   ├── InventoryItem.cs             # Shop consumable and supply tracking model
│   ├── InventoryMovement.cs         # Stock In / Stock Out audit transaction model
│   ├── Order.cs                     # Laundry job order and lifecycle state model
│   ├── Payment.cs                   # Payment ledger transaction model
│   ├── Service.cs                   # Laundry service offering, pricing, and load limits
│   ├── StaffAccount.cs              # Staff credentials and authentication model
│   ├── StaffMember.cs               # Team member profile and role model
│   ├── StatusUpdate.cs              # Order progression timeline entry model
│   └── WorkspaceData.cs             # Shop workspace dataset container
│
├── Components/                      # Blazor user interface components
│   ├── Auth/                        # Authentication & login interfaces
│   │   └── LoginScreen.razor        # Staff sign-in screen with shop branding
│   ├── Layout/                      # Application shell and framing components
│   │   ├── AppSidebar.razor         # Workspace navigation sidebar with live counters
│   │   ├── AppTopbar.razor          # Topbar breadcrumb and user status header
│   │   ├── MainLayout.razor         # Blazor root layout component
│   │   ├── NavMenu.razor            # Responsive mobile/off-canvas navigation menu
│   │   └── ReconnectModal.razor     # Connection status indicator & retry modal
│   ├── Modals/                      # Reusable dialogs and action modals
│   │   ├── CustomerModal.razor      # Add or edit customer profile
│   │   ├── DiscountModal.razor      # Create or edit promotional discount codes
│   │   ├── EditPaymentModal.razor   # Adjust recorded payment transactions
│   │   ├── InventoryItemModal.razor # Add or edit inventory supply items
│   │   ├── OrderDetailsModal.razor  # Comprehensive job order details and history
│   │   ├── OrderModal.razor         # Receive laundry & create new job order
│   │   ├── PaymentModal.razor       # Record customer payments against open orders
│   │   ├── ServiceModal.razor       # Configure laundry services and unit pricing
│   │   ├── StaffModal.razor         # Provision staff accounts and set role permissions
│   │   └── StockMovementModal.razor # Record stock replenishments (IN) or usage (OUT)
│   ├── Views/                       # Primary functional workspace views
│   │   ├── CustomersView.razor      # Customer directory and history
│   │   ├── DiscountsView.razor      # Promo code management and savings rules
│   │   ├── InventoryView.razor      # Supply tracking and stock movement audit log
│   │   ├── OrdersView.razor         # Job orders tracker with workflow stage advances
│   │   ├── OverviewView.razor       # Main dashboard with live KPIs and quick actions
│   │   ├── PaymentsView.razor       # Financial ledger of recorded transactions
│   │   ├── PosView.razor            # Point of sale analytics and period comparisons
│   │   ├── ReportsView.razor        # Gross sales summaries, stage stats, popular services
│   │   ├── ServicesView.razor       # Menu of shop services, units, and load limits
│   │   └── TeamView.razor           # Team access, staff roster, and role assignments
│   ├── Pages/                       # Routable application pages
│   │   ├── Home.razor               # Core single-page orchestrator ("/")
│   │   ├── Error.razor              # System error handling display
│   │   └── NotFound.razor           # 404 page for invalid routes
│   ├── App.razor                    # Blazor HTML root shell and stylesheet links
│   ├── Routes.razor                 # Application route dispatcher
│   └── _Imports.razor               # Global Razor directives and namespace imports
│
├── Data/                            # Persistence and database access
│   ├── LaundryDatabase.cs           # MySQL connector and data access operations
│   └── PSGC/                         # Bundled Philippine regions, provinces, cities, and barangays
│
├── Services/                        # Business services and integrations
│   ├── LocationCatalog.cs           # Offline location hierarchy backed by PSGC data
│   └── SemaphoreSmsSender.cs        # SMS gateway integration for pickup notifications
│
├── LaundryTrack.Desktop/            # WPF desktop wrapper application
│   ├── Assets/                      # Desktop application icons and graphics
│   ├── App.xaml                     # Desktop application entry definition
│   ├── MainWindow.xaml              # WebView2 chromeless desktop application window
│   └── LaundryTrack.Desktop.csproj  # Desktop project specification
│
├── wwwroot/                         # Static client assets
│   ├── assets/                      # Organized image and media files
│   │   ├── favicon.png              # Shop browser tab icon
│   │   ├── laundry-shop.jpg         # Hero imagery for login panel
│   │   └── laundrytrack-logo.jpg    # LaundryTrack brand logo
│   ├── app.css                      # Core workspace styles
│   ├── design-system.css            # Color tokens, typography, and layout rules
│   └── login.css                    # Authentication page styling
│
├── GlobalUsings.cs                  # Shared global namespaces for C# models and data
├── Program.cs                       # Web application bootstrap and service DI setup
├── LaundryTrack.csproj              # Web project specification (.NET 10.0)
└── appsettings.json                 # Connection strings and configuration
```

The location picker uses data from the [PSGC npm package](https://www.npmjs.com/package/psgc), bundled in `Data/PSGC`, so the hierarchy remains available offline and in published builds. The package and dataset are distributed under the MIT license; its notice is included alongside the data.

## Connecting to a hosted MySQL database

The application reads its database connection from `ConnectionStrings__LaundryTrack`.
For hosted MySQL providers that expose a URI, it also accepts `MYSQL_ADDON_URI` or
`MYSQL_URL` in that order. These variables may contain a standard MySQL connection
string or a `mysql://user:password@host:port/database` URI. The configured database
must already exist and the account needs permissions to create and update tables.

Set one of these variables in the environment where the app runs; do not put database
credentials in source control or `appsettings*.json`. For local PowerShell testing,
set the variable in the same terminal before starting the web app:

```powershell
$env:MYSQL_URL = 'mysql://USER:PASSWORD@HOST:3306/DATABASE'
dotnet run
```

In a hosting dashboard, add the same variable to the application's runtime environment.
For the desktop app, configure it in the environment that launches the desktop process.
The first startup creates or migrates the LaundryTrack tables in the configured database.

## Google Maps location picker

Branch and owner-registration forms support manual address entry, Google Maps place
search, selecting or dragging a map pin, and current-location selection. Branch locations
also save coordinates and the Google Place ID. Customer profiles and new-order intake in
the WPF desktop app use the native Google Maps location dialog described below.

The WPF desktop customer picker opens a separate WebView2 dialog. It uses the current
branch's saved coordinates as the center of a 5 km straight-line delivery radius. To
configure it:

1. Enable billing and the Maps JavaScript API, Places API (New), and Geocoding API in
   Google Cloud.
2. Create a Google Maps Map ID for Advanced Markers.
3. Copy `appsettings.Local.example.json` to `appsettings.Local.json` and enter the
   restricted API key and Map ID. The local file is excluded from source control and is
   copied to the desktop output directory when present.
4. In Google Cloud, restrict the key to the Maps JavaScript API, Places API (New), and
   Geocoding API. Under website restrictions, allow only
   `https://laundrytrack-map.local/*`, the virtual host mapped to the local picker HTML.
   Do not use this desktop-only key for other websites.
5. Set the active branch's map pin from the Branches page. The customer picker remains
   disabled until the branch has valid coordinates. Set `Delivery:RadiusKm` to adjust the
   default 5 km limit.

The desktop picker requires the Microsoft Edge WebView2 Runtime and an internet
connection. It reports missing runtime/configuration, network, invalid-key, and
unmatched-address errors in the dialog. Address coordinates and the configured branch
radius are validated again in the C# customer service before parameterized database
writes. Customer records retain the address, coordinates, unit number, landmark, and
optional Place ID for later editing.

The branch's address, coordinates, and Place ID are stored in the database and can be
opened in Google Maps from the Branches page.

Picker test checklist: choose a search result; click the map; drag the pin repeatedly and
confirm the last address wins; test a pin inside and outside the configured radius; edit a
customer and confirm the saved pin and unit/landmark restore; cancel and verify no changes
are saved; then test missing WebView2 Runtime, no internet, and an invalid/restricted API
key.

## Discounts, branches, and staff access

Discounts can be categorized as promotions, senior-citizen, PWD, student, loyalty,
birthday, referral, or employee offers. Rules include percentage caps, minimum spend,
quantity or kilogram weight, global and per-phone use limits, eligible service, ID type,
and valid weekdays/date ranges. All configured requirements must be met; blank minimum
fields mean no minimum. Percent discounts are limited to 1–100%, and first-order-only
offers are limited to one use per customer. Senior-citizen and PWD offers require an
in-person ID check; LaundryTrack records only that the check was completed, not the ID
number. Configure discount amounts and eligibility rules for local requirements.
Orders currently price laundry services only; the "Exclude add-ons / consumables" option
is saved for the rule, but has no amount to exclude until add-ons are itemized as order
charges.

Each non-admin staff account is assigned to one active branch. Managers and front-desk
staff only load that branch's customers, orders, payments, inventory, and branch profile;
the database queries and write operations enforce the same branch boundary. Services and
discount rules are shared shop catalogs. New orders include the branch ID in their tag.
Owner/Admin accounts can switch their working branch from the sidebar and retain access
to team and branch setup.

Team access lets an Owner/Admin generate a username suggestion from the employee's full
name, select a branch, and grant module access. Managers can open Team access only to
create Front desk accounts for their assigned branch; they cannot change roles,
permissions, branches, or existing accounts. A branch manager is selected from Manager
accounts assigned to that branch; create the branch, assign its manager in Team access,
then edit the branch to link the manager.

The Expenses module records branch operating costs by category, amount, date, payee,
payment method, and receipt/reference. It provides monthly and daily totals, category
summaries, search, and an expense ledger. Authorized staff can record expenses; only
Owner/Admin and Managers can edit or archive them. Expense records are branch-scoped,
and archiving keeps the underlying history while excluding it from active totals.
Managers receive expense access by default; Owner/Admin can grant the module to other
staff accounts through Team access. Inventory items retain their unit purchase cost for
reference, while stock-in and stock-out activity stays in the inventory movement history
and does not create expense entries. Record purchase costs separately in Expenses.
Previously generated inventory-linked expense entries are excluded from the expense
ledger and totals; their stock movement audit history is retained. Expense entries are
displayed in separate, collapsible tables by category.

Branches are classified as Main branch or Sub-branch. The Point of sale page offers
cross-branch sales, expenses, and estimated-profit comparisons only while an Owner/Admin
is working in the main branch. Estimated profit is collected payments minus recorded
expenses, not a full accounting profit calculation. Managers do not receive the
Branches module by default; their assigned branch is shown as a read-only working-branch
label in the sidebar.

On startup, schema migrations add branch and permission fields and create the expense
ledger table. Existing customers, orders, inventory, and unassigned non-admin accounts
are assigned to the oldest active branch. Existing free-text branch-manager names are
retained for display; link them to team accounts by editing each branch. Staff without an
active branch cannot sign in until an Owner/Admin assigns one.
Changing an account's role, branch, or access revokes its active sessions so the updated
access takes effect at the next sign-in.

--

## Workspace Navigation & Feature Labels

| Module Key | Sidebar Label | Topbar Eyebrow | Description |
| :--- | :--- | :--- | :--- |
| `overview` | **Overview** | `WORKSPACE / OVERVIEW` | Daily KPIs, recent orders, quick actions, and pickup queue |
| `orders` | **Job orders** | `KEEP EVERY LOAD MOVING` | Active order tracking, stage advancement, and details |
| `customers` | **Customers** | `THE PEOPLE BEHIND THE FRESH` | Customer contact directory, order history, and spending |
| `payments` | **Transactions** | `EVERY PAYMENT, ACCOUNTED FOR` | Payment transaction records, daily revenue, and balances |
| `expenses` | **Expenses** | `KEEP SHOP COSTS IN VIEW` | Branch expense ledger, category summaries, and monthly totals |
| `inventory` | **Inventory** | `SUPPLIES IN, SUPPLIES OUT` | Supply levels, unit purchase costs, linked purchase expenses, and movements |
| `services` | **Services** | `A LITTLE CARE FOR EVERY FABRIC` | Service menu, per-unit/load pricing, and capacities |
| `discounts` | **Discounts** | `FLEXIBLE SAVINGS FOR YOUR CUSTOMERS` | Promo codes, percent/fixed savings, and condition rules |
| `pos` | **Point of sale** | `OWNER WORKSPACE` | Revenue charts, period comparisons, and receipts |
| `reports` | **Reports** | `A LITTLE CLARITY GOES A LONG WAY` | Analytics, gross collections by day, and popular services |
| `team` | **Team access** | `THE PEOPLE KEEPING IT FRESH` | Staff accounts, credentials, and role authorizations |
#   L a u n d r y T r a c k 
 
 "# LaundryTrack" 
