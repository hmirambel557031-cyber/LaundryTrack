using LaundryTrack.Views;
using LaundryTrack.Controllers;
using LaundryTrack.Data;
using LaundryTrack.Services;

/// <summary>
/// Main entry point and web application host configuration for LaundryTrack.
/// Configures dependency injection (Data, Services, MVC Controllers), database initialization, and middleware pipeline.
/// </summary>
public partial class Program
{
    /// <summary>
    /// Builds and configures the LaundryTrack WebApplication instance.
    /// Can be invoked directly or embedded within desktop wrappers (WPF/MAUI).
    /// </summary>
    /// <param name="args">Command-line startup arguments.</param>
    /// <param name="useEphemeralLocalPort">When true, binds to an available random loopback port (useful for embedded desktop hosting).</param>
    /// <returns>A configured and initialized WebApplication instance.</returns>
    public static async Task<WebApplication> CreateAppAsync(string[] args, bool useEphemeralLocalPort = false)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ApplicationName = typeof(Program).Assembly.GetName().Name,
            ContentRootPath = useEphemeralLocalPort ? AppContext.BaseDirectory : null
        });
        builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false);
        builder.Configuration.AddEnvironmentVariables();

        // =========================================================================
        // 1. Dependency Injection & MVC Layer Registration
        // =========================================================================

        // Register interactive server Blazor components (Views)
        builder.Services.AddRazorComponents()
            .AddInteractiveServerComponents();

        // Register HTTP client factory for outbound API requests (e.g., SMS alerts)
        builder.Services.AddHttpClient();

        // Register Data / Persistence Layer (Model backing store)
        builder.Services.AddSingleton(sp =>
        {
            var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__LaundryTrack")
                ?? builder.Configuration["MYSQL_ADDON_URI"]
                ?? builder.Configuration["MYSQL_URL"]
                ?? builder.Configuration.GetConnectionString("LaundryTrack")
                ?? throw new InvalidOperationException(
                    "The LaundryTrack connection string is missing. Set ConnectionStrings__LaundryTrack, MYSQL_ADDON_URI, or MYSQL_URL.");
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new InvalidOperationException(
                    "The LaundryTrack connection string is empty. Set ConnectionStrings__LaundryTrack, MYSQL_ADDON_URI, or MYSQL_URL.");
            return new LaundryDatabase(connectionString);
        });

        // Register Shared Circuit State & Domain Services (Model / Business Logic)
        builder.Services.AddScoped<AppState>();
        builder.Services.AddSingleton<SessionAccessRegistry>();
        builder.Services.AddScoped<SemaphoreSmsSender>();
        builder.Services.AddScoped<WorkspaceService>();
        builder.Services.AddScoped<AuthService>();
        builder.Services.AddScoped<OrderService>();
        builder.Services.AddScoped<CustomerService>();
        builder.Services.AddScoped<CatalogService>();
        builder.Services.AddScoped<InventoryService>();
        builder.Services.AddScoped<PaymentService>();
        builder.Services.AddScoped<ExpenseService>();
        builder.Services.AddScoped<StaffService>();
        builder.Services.AddScoped<BranchService>();
        builder.Services.AddScoped<ReportService>();

        // Register MVC Controllers (Orchestrating View actions & Services)
        builder.Services.AddScoped<AppController>();
        builder.Services.AddScoped<AuthController>();
        builder.Services.AddScoped<OrdersController>();
        builder.Services.AddScoped<CustomersController>();
        builder.Services.AddScoped<CatalogController>();
        builder.Services.AddScoped<InventoryController>();
        builder.Services.AddScoped<PaymentsController>();
        builder.Services.AddScoped<ExpensesController>();
        builder.Services.AddScoped<TeamController>();
        builder.Services.AddScoped<BranchesController>();
        builder.Services.AddScoped<ReportsController>();

        var app = builder.Build();

        // =========================================================================
        // 2. Database Schema Initialization & Auto-Migration
        // =========================================================================
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<LaundryDatabase>();
            await database.InitializeAsync();
        }

        // =========================================================================
        // 3. HTTP Request Pipeline & Middleware Configuration
        // =========================================================================

        // Bind to loopback ephemeral port if requested by desktop host
        if (useEphemeralLocalPort)
        {
            app.Urls.Add("http://127.0.0.1:0");
        }

        // Configure error handling for non-development environments
        if (!app.Environment.IsDevelopment())
        {
            app.UseExceptionHandler("/Error", createScopeForErrors: true);
            app.UseHsts();
        }

        // Re-execute 404s and client errors through the custom NotFound view
        app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
        app.UseHttpsRedirection();
        app.UseAntiforgery();

        // Map static assets (CSS, images, icons, scripts)
        app.MapStaticAssets();

        // Map root Razor component hierarchy with interactive server render mode
        app.MapRazorComponents<App>()
            .AddInteractiveServerRenderMode();

        return app;
    }

    /// <summary>
    /// Application entrypoint.
    /// </summary>
    public static async Task Main(string[] args)
    {
        var app = await CreateAppAsync(args);
        await app.RunAsync();
    }
}
