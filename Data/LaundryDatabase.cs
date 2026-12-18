using System.Security.Cryptography;
using LaundryTrack.Models.Requests;
using MySqlConnector;

namespace LaundryTrack.Data;

/// <summary>
/// Core database access and persistence layer for LaundryTrack.
/// Manages MySQL relational storage, connection pooling, schema migrations,
/// secure authentication, transaction integrity, and financial rollups.
/// </summary>
public sealed class LaundryDatabase
{
    private const int PasswordIterations = 310_000;
    private readonly string _connectionString;
    private readonly string _serverConnectionString;
    private readonly string _databaseName;

    /// <summary>
    /// Initializes a new instance of LaundryDatabase with the provided connection string.
    /// Parses and separates the server-level and database-level connection strings.
    /// </summary>
    /// <param name="connectionString">Full MySQL connection string containing server, credentials, and database name.</param>
    public LaundryDatabase(string connectionString)
    {
        var configured = new MySqlConnectionStringBuilder(NormalizeConnectionString(connectionString));
        _databaseName = configured.Database;
        if (string.IsNullOrWhiteSpace(_databaseName) || _databaseName.Any(c => !char.IsLetterOrDigit(c) && c != '_'))
            throw new InvalidOperationException("The LaundryTrack MySQL connection string must specify a simple database name.");

        // Keep pool size compact for hosted MySQL tiers (e.g. Clever Cloud 5-connection cap)
        var isLocal = configured.Server is "127.0.0.1" or "localhost" or "::1";
        if (!isLocal)
        {
            if (configured.MaximumPoolSize > 4) configured.MaximumPoolSize = 4;
            if (configured.ConnectionTimeout > 15) configured.ConnectionTimeout = 15;
        }

        // Build server-level connection string (without specific database) for local auto-creation fallback
        configured.Database = "";
        _serverConnectionString = configured.ConnectionString;

        // Target database connection string
        configured.Database = _databaseName;
        _connectionString = configured.ConnectionString;
    }

    /// <summary>
    /// Converts a <c>mysql://user:password@host:port/database</c> URI into a standard
    /// MySqlConnector key-value connection string, or returns standard connection strings unchanged.
    /// </summary>
    private static string NormalizeConnectionString(string connectionString)
    {
        if (!connectionString.StartsWith("mysql://", StringComparison.OrdinalIgnoreCase))
            return connectionString;

        var uri = new Uri(connectionString);
        var userInfo = uri.UserInfo.Split(':', 2);
        var builder = new MySqlConnectionStringBuilder
        {
            Server = uri.Host,
            Port = uri.Port > 0 ? (uint)uri.Port : 3306,
            Database = uri.AbsolutePath.TrimStart('/'),
            UserID = userInfo.Length > 0 ? Uri.UnescapeDataString(userInfo[0]) : "",
            Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : "",
            SslMode = MySqlSslMode.Preferred
        };
        return builder.ConnectionString;
    }

    #region 1. Schema Initialization & Migrations

    /// <summary>
    /// Ensures the database exists, runs all DDL schema statements, applies missing column migrations,
    /// and populates starter system accounts and inventory items.
    /// </summary>
    public async Task InitializeAsync()
    {
        // Step 1: Connect directly to the configured database when it already exists (standard on hosted MySQL),
        // and only fall back to CREATE DATABASE if the server reports UnknownDatabase (e.g. fresh local MySQL).
        MySqlConnection connection;
        try
        {
            connection = await OpenConnectionAsync();
        }
        catch (MySqlException ex) when (ex.ErrorCode == MySqlErrorCode.UnknownDatabase)
        {
            await using (var server = new MySqlConnection(_serverConnectionString))
            {
                await server.OpenAsync();
                await using var createDatabase = new MySqlCommand(
                    $"CREATE DATABASE IF NOT EXISTS `{_databaseName}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;", server);
                await createDatabase.ExecuteNonQueryAsync();
            }

            connection = await OpenConnectionAsync();
        }

        await using var ownedConnection = connection;

        // Step 2: Inspect existing tables and columns in ONE query instead of 30+ individual roundtrips
        var existingColumns = await GetExistingColumnsAsync(connection);
        var expectedTables = new[]
        {
            "users", "branches", "customers", "services", "inventory_items",
            "inventory_transactions", "discounts", "job_orders", "job_order_details",
            "status_trackings", "payments", "daily_sales_summaries", "pos_transactions", "expenses"
        };

        if (expectedTables.Any(table => !existingColumns.ContainsKey(table)))
        {
            await using var schemaCommand = new MySqlCommand(string.Join("\n", Schema), connection);
            await schemaCommand.ExecuteNonQueryAsync();
            existingColumns = await GetExistingColumnsAsync(connection);
        }

        var migrateLegacyBranchName =
            existingColumns.TryGetValue("branches", out var existingBranchColumns) &&
            existingBranchColumns.Contains("branch_name") &&
            !existingBranchColumns.Contains("name");
        var migrateBranchType =
            existingColumns.TryGetValue("branches", out var branchTypeColumns) &&
            !branchTypeColumns.Contains("branch_type");
        if (migrateLegacyBranchName)
        {
            await using var addBranchName = new MySqlCommand(
                "ALTER TABLE branches ADD COLUMN name VARCHAR(100) NULL;",
                connection);
            await addBranchName.ExecuteNonQueryAsync();
            existingBranchColumns!.Add("name");
        }

        // Step 3: Collect any missing migration columns in memory and apply in ONE batch
        var alterStatements = new List<string>();
        foreach (var table in new[] { "users", "branches", "customers", "discounts", "payments", "pos_transactions", "inventory_items" })
        {
            if (existingColumns.TryGetValue(table, out var cols) && !cols.Contains("deleted_at"))
                alterStatements.Add($"ALTER TABLE `{table}` ADD COLUMN deleted_at DATETIME(6) NULL;");
        }

        var extensions = new (string Table, string Column, string Definition)[]
        {
            ("services", "description", "LONGTEXT NULL"),
            ("users", "location", "LONGTEXT NULL"),
            ("users", "branch_id", "BIGINT NULL"),
            ("users", "permission_keys", "LONGTEXT NULL"),
            ("branches", "address", "LONGTEXT NULL"),
            ("branches", "phone", "VARCHAR(40) NOT NULL DEFAULT ''"),
            ("branches", "manager_name", "VARCHAR(100) NOT NULL DEFAULT ''"),
            ("branches", "manager_user_id", "BIGINT NULL"),
            ("branches", "branch_type", "VARCHAR(30) NOT NULL DEFAULT 'Sub-branch'"),
            ("branches", "status", "VARCHAR(20) NOT NULL DEFAULT 'Active'"),
            ("branches", "latitude", "DOUBLE NULL"),
            ("branches", "longitude", "DOUBLE NULL"),
            ("branches", "place_id", "VARCHAR(255) NULL"),
            ("customers", "latitude", "DOUBLE NULL"),
            ("customers", "longitude", "DOUBLE NULL"),
            ("customers", "unit_number", "VARCHAR(100) NOT NULL DEFAULT ''"),
            ("customers", "landmark", "VARCHAR(255) NOT NULL DEFAULT ''"),
            ("customers", "place_id", "VARCHAR(255) NULL"),
            ("customers", "date_of_birth", "DATE NULL"),
            ("customers", "gender", "VARCHAR(40) NOT NULL DEFAULT ''"),
            ("customers", "civil_status", "VARCHAR(40) NOT NULL DEFAULT ''"),
            ("customers", "occupation", "VARCHAR(100) NOT NULL DEFAULT ''"),
            ("job_orders", "discount_code", "VARCHAR(40) NULL"),
            ("job_orders", "discount_amount", "DECIMAL(10,2) NOT NULL DEFAULT 0"),
            ("discounts", "minimum_order_amount", "DECIMAL(10,2) NOT NULL DEFAULT 0"),
            ("discounts", "minimum_quantity", "DECIMAL(10,2) NOT NULL DEFAULT 0"),
            ("discounts", "first_order_only", "TINYINT(1) NOT NULL DEFAULT 0"),
            ("discounts", "eligible_service", "VARCHAR(40) NULL"),
            ("discounts", "starts_at", "DATE NULL"),
            ("discounts", "ends_at", "DATE NULL"),
            ("discounts", "usage_limit", "INT NULL"),
            ("discounts", "category", "VARCHAR(30) NOT NULL DEFAULT 'Promotion'"),
            ("discounts", "requires_verification", "TINYINT(1) NOT NULL DEFAULT 0"),
            ("discounts", "verification_id_type", "VARCHAR(20) NULL"),
            ("discounts", "maximum_discount_amount", "DECIMAL(10,2) NULL"),
            ("discounts", "minimum_weight_kg", "DECIMAL(7,2) NOT NULL DEFAULT 0"),
            ("discounts", "uses_per_customer", "INT NULL"),
            ("discounts", "excludes_add_ons", "TINYINT(1) NOT NULL DEFAULT 1"),
            ("discounts", "valid_days_mask", "TINYINT UNSIGNED NOT NULL DEFAULT 0"),
            ("job_orders", "discount_eligibility_verified", "TINYINT(1) NOT NULL DEFAULT 0"),
            ("customers", "branch_id", "BIGINT NULL"),
            ("inventory_items", "branch_id", "BIGINT NULL"),
            ("inventory_items", "unit_cost", "DECIMAL(12,2) NOT NULL DEFAULT 0"),
            ("expenses", "inventory_transaction_id", "BIGINT NULL"),
            ("job_orders", "branch_id", "BIGINT NULL")
        };
        foreach (var (table, column, definition) in extensions)
        {
            if (existingColumns.TryGetValue(table, out var cols) && !cols.Contains(column))
                alterStatements.Add($"ALTER TABLE `{table}` ADD COLUMN `{column}` {definition};");
        }

        if (alterStatements.Count > 0)
        {
            await using var alterCommand = new MySqlCommand(string.Join("\n", alterStatements), connection);
            await alterCommand.ExecuteNonQueryAsync();
        }

        if (migrateBranchType)
        {
            await using var markMainBranch = new MySqlCommand(
                "UPDATE branches SET branch_type = 'Main branch' " +
                "WHERE Id = (SELECT MIN(Id) FROM (SELECT Id FROM branches WHERE deleted_at IS NULL AND status = 'Active') AS active_branches);",
                connection);
            await markMainBranch.ExecuteNonQueryAsync();
        }

        await EnsureInventoryBranchIndexAsync(connection);
        await EnsureExpenseInventoryLinkIndexAsync(connection);

        // Backfill legacy branch columns (branch_name/location/contact_no -> name/address/phone) once if present
        if (migrateLegacyBranchName)
        {
            const string legacyBranchMigration =
                """
                UPDATE branches
                SET name = COALESCE(NULLIF(name, ''), branch_name),
                    address = COALESCE(NULLIF(address, ''), location),
                    phone = COALESCE(NULLIF(phone, ''), contact_no)
                WHERE name IS NULL OR name = '';
                """;
            await using var backfill = new MySqlCommand(legacyBranchMigration, connection);
            await backfill.ExecuteNonQueryAsync();
        }

        // Step 4: Check starter seed counts in ONE roundtrip and only seed missing groups
        var (accountCount, inventoryCount, branchCount) = await GetSeedCountsAsync(connection);
        if (accountCount < 2) await SeedAccountsAsync(connection);
        if (inventoryCount == 0) await SeedInventoryItemsAsync(connection);
        if (branchCount == 0) await SeedBranchesAsync(connection);

        await BackfillBranchAssignmentsAsync(connection);
    }

    private static async Task BackfillBranchAssignmentsAsync(MySqlConnection connection)
    {
        await using var command = new MySqlCommand(
            """
            UPDATE customers
            SET branch_id = (SELECT MIN(Id) FROM branches WHERE deleted_at IS NULL AND status = 'Active')
            WHERE branch_id IS NULL AND EXISTS (SELECT 1 FROM branches WHERE deleted_at IS NULL AND status = 'Active');
            UPDATE inventory_items
            SET branch_id = (SELECT MIN(Id) FROM branches WHERE deleted_at IS NULL AND status = 'Active')
            WHERE branch_id IS NULL AND EXISTS (SELECT 1 FROM branches WHERE deleted_at IS NULL AND status = 'Active');
            UPDATE job_orders
            SET branch_id = (SELECT MIN(Id) FROM branches WHERE deleted_at IS NULL AND status = 'Active')
            WHERE branch_id IS NULL AND EXISTS (SELECT 1 FROM branches WHERE deleted_at IS NULL AND status = 'Active');
            UPDATE users
            SET branch_id = (SELECT MIN(Id) FROM branches WHERE deleted_at IS NULL AND status = 'Active')
            WHERE branch_id IS NULL AND Role <> 'Owner / Admin' AND deleted_at IS NULL
              AND EXISTS (SELECT 1 FROM branches WHERE deleted_at IS NULL AND status = 'Active');
            UPDATE users SET permission_keys = '["overview","orders","customers","payments","expenses","inventory","services","discounts","pos","reports"]'
            WHERE permission_keys IS NULL AND Role = 'Manager';
            UPDATE users SET permission_keys = '["overview","orders","customers","payments","expenses","inventory","services","discounts","pos","reports"]'
            WHERE Role = 'Manager' AND permission_keys IN (
              '["overview","orders","customers","payments","inventory","services","discounts","pos","reports","branches"]',
              '["overview","orders","customers","payments","expenses","inventory","services","discounts","pos","reports","branches"]'
            );
            UPDATE users SET permission_keys = '["overview","orders","payments","inventory"]'
            WHERE permission_keys IS NULL AND Role = 'Front desk staff';
            """,
            connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task EnsureInventoryBranchIndexAsync(MySqlConnection connection)
    {
        var indexNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var indexes = new MySqlCommand("SHOW INDEX FROM inventory_items WHERE Non_unique = 0;", connection))
        await using (var reader = await indexes.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
                indexNames.Add(reader.GetString("Key_name"));
        }

        if (indexNames.Contains("name"))
        {
            await using var dropLegacyIndex = new MySqlCommand("ALTER TABLE inventory_items DROP INDEX name;", connection);
            await dropLegacyIndex.ExecuteNonQueryAsync();
        }

        if (!indexNames.Contains("UQ_inventory_branch_name"))
        {
            await using var addBranchIndex = new MySqlCommand(
                "ALTER TABLE inventory_items ADD UNIQUE KEY UQ_inventory_branch_name (branch_id, name);",
                connection);
            await addBranchIndex.ExecuteNonQueryAsync();
        }
    }

    private static async Task EnsureExpenseInventoryLinkIndexAsync(MySqlConnection connection)
    {
        var indexNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var indexes = new MySqlCommand("SHOW INDEX FROM expenses WHERE Non_unique = 0;", connection))
        await using (var reader = await indexes.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
                indexNames.Add(reader.GetString("Key_name"));
        }

        if (!indexNames.Contains("UQ_expenses_inventory_transaction"))
        {
            await using var addLinkIndex = new MySqlCommand(
                "ALTER TABLE expenses ADD UNIQUE KEY UQ_expenses_inventory_transaction (inventory_transaction_id);",
                connection);
            await addLinkIndex.ExecuteNonQueryAsync();
        }
    }

    #endregion

    #region 2. Authentication & Account Provisioning

    /// <summary>
    /// Authenticates a staff or administrator user against their stored PBKDF2 password hash.
    /// </summary>
    /// <param name="username">Login username or email address.</param>
    /// <param name="password">Plain-text password provided by the user.</param>
    /// <returns>A StaffAccount object if credentials are valid; otherwise null.</returns>
    public async Task<StaffAccount?> AuthenticateAsync(string username, string password)
    {
        await using var connection = await OpenConnectionAsync();
        await using var command = new MySqlCommand(
            "SELECT u.Id, u.user_name, u.Name, u.Email, u.Role, u.Password, COALESCE(u.location, '') AS location, " +
            "u.branch_id, u.permission_keys " +
            "FROM users u " +
            "WHERE (LOWER(u.user_name) = LOWER(@username) OR LOWER(u.Email) = LOWER(@username)) " +
            "AND u.deleted_at IS NULL LIMIT 1;",
            connection);
        command.Parameters.AddWithValue("@username", username.Trim());

        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
            return null;

        var account = new StaffAccount(
            reader.GetInt64("Id"),
            reader.GetString("user_name"),
            reader.GetString("Name"),
            reader.GetString("Email"),
            reader.GetString("Role"),
            reader.GetString("Password"))
        {
            Location = reader.GetString("location"),
            BranchId = reader.IsDBNull(reader.GetOrdinal("branch_id")) ? null : reader.GetInt64("branch_id"),
            PermissionKeysJson = reader.IsDBNull(reader.GetOrdinal("permission_keys")) ? null : reader.GetString("permission_keys")
        };

        // Attendant accounts cannot access management features; verify password hash using fixed-time comparison
        return account.Role != "Laundry attendant" && VerifyPassword(password, account.PasswordHash) ? account : null;
    }

    /// <summary>
    /// Creates a new Owner / Admin account during initial shop setup or onboarding.
    /// </summary>
    /// <param name="name">Full display name.</param>
    /// <param name="email">Valid contact email.</param>
    /// <param name="username">Unique login username.</param>
    /// <param name="password">Plain-text password (minimum 8 characters).</param>
    /// <param name="location">Optional shop location or address.</param>
    /// <returns>The newly created StaffAccount object.</returns>
    public async Task<StaffAccount> CreateOwnerAccountAsync(string name, string email, string username, string password, string location = "")
    {
        name = name.Trim();
        location = location.Trim();
        email = email.Trim();
        username = username.Trim();

        // Validation checks
        if (name.Length is < 2 or > 100 || email.Length is < 3 or > 120 ||
            username.Length is < 3 or > 30 || password.Length < 8)
            throw new InvalidOperationException("Enter a valid name, email, username, and password of at least 8 characters.");

        try
        {
            if (new System.Net.Mail.MailAddress(email).Address != email)
                throw new InvalidOperationException("Enter a valid email address.");
        }
        catch (FormatException)
        {
            throw new InvalidOperationException("Enter a valid email address.");
        }

        await using var connection = await OpenConnectionAsync();

        // Check for duplicate username or email
        await using (var duplicate = new MySqlCommand(
            "SELECT CASE " +
            "WHEN EXISTS(SELECT 1 FROM users WHERE LOWER(user_name)=LOWER(@username) AND deleted_at IS NULL) THEN 'username' " +
            "WHEN EXISTS(SELECT 1 FROM users WHERE LOWER(Email)=LOWER(@email) AND deleted_at IS NULL) THEN 'email' " +
            "ELSE '' END;", connection))
        {
            duplicate.Parameters.AddWithValue("@username", username);
            duplicate.Parameters.AddWithValue("@email", email);
            var existing = Convert.ToString(await duplicate.ExecuteScalarAsync());
            if (existing == "username") throw new InvalidOperationException("That username is already taken.");
            if (existing == "email") throw new InvalidOperationException("An account with that email already exists.");
        }

        var parts = name.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        await using var insert = new MySqlCommand(
            "INSERT INTO users (Name, Email, Password, first_name, last_name, user_name, Role, location, created_at, updated_at) " +
            "VALUES (@name, @email, @password, @first, @last, @username, 'Owner / Admin', @location, @now, @now);", connection);
        insert.Parameters.AddWithValue("@name", name);
        insert.Parameters.AddWithValue("@email", email);
        insert.Parameters.AddWithValue("@password", HashPassword(password));
        insert.Parameters.AddWithValue("@first", parts[0]);
        insert.Parameters.AddWithValue("@last", parts.Length > 1 ? parts[1] : "");
        insert.Parameters.AddWithValue("@username", username);
        insert.Parameters.AddWithValue("@location", string.IsNullOrWhiteSpace(location) ? DBNull.Value : location);
        insert.Parameters.AddWithValue("@now", DateTime.Now);

        try
        {
            await insert.ExecuteNonQueryAsync();
        }
        catch (MySqlException ex) when (ex.Number == 1062)
        {
            throw new InvalidOperationException("That username is already taken.");
        }

        return await AuthenticateAsync(username, password)
            ?? throw new InvalidOperationException("The account was created, but sign-in failed. Please sign in with your new account.");
    }

    #endregion

    #region 3. Workspace Data Hydration

    /// <summary>
    /// Loads all active staff accounts excluding attendants.
    /// </summary>
    public async Task<List<StaffMember>> LoadStaffAsync()
    {
        var staff = new List<StaffMember>();
        await using var connection = await OpenConnectionAsync();
        await using var command = new MySqlCommand(
            "SELECT Id, user_name, Name, Email, Role, branch_id, permission_keys " +
            "FROM users WHERE Role <> 'Laundry attendant' AND deleted_at IS NULL ORDER BY Id;",
            connection);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            staff.Add(new StaffMember(reader.GetString("Name"), reader.GetString("Email"), reader.GetString("Role"), "Active")
            {
                Id = reader.GetInt64("Id"),
                Username = reader.GetString("user_name"),
                BranchId = reader.IsDBNull(reader.GetOrdinal("branch_id")) ? null : reader.GetInt64("branch_id"),
                PermissionKeysJson = reader.IsDBNull(reader.GetOrdinal("permission_keys")) ? null : reader.GetString("permission_keys")
            });
        }
        return staff;
    }

    public async Task<List<Branch>> LoadBranchesAsync()
    {
        var branches = new List<Branch>();
        await using var connection = await OpenConnectionAsync();
        await using var command = new MySqlCommand(
            "SELECT b.Id, COALESCE(b.name, '') AS name, COALESCE(b.address, '') AS address, " +
            "COALESCE(b.phone, '') AS phone, COALESCE(u.Name, b.manager_name, '') AS manager_name, " +
            "COALESCE(b.status, 'Active') AS status, COALESCE(b.branch_type, 'Sub-branch') AS branch_type, " +
            "b.manager_user_id, b.latitude, b.longitude, b.place_id, b.created_at " +
            "FROM branches b LEFT JOIN users u ON u.Id = b.manager_user_id " +
            "WHERE b.deleted_at IS NULL ORDER BY b.Id;",
            connection);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            branches.Add(new Branch(
                reader.GetString("name"),
                reader.GetString("address"),
                reader.GetString("phone"),
                reader.GetString("manager_name"),
                reader.GetString("status"))
            {
                Id = reader.GetInt64("Id"),
                BranchType = reader.GetString("branch_type"),
                ManagerId = reader.IsDBNull(reader.GetOrdinal("manager_user_id")) ? null : reader.GetInt64("manager_user_id"),
                Latitude = reader.IsDBNull(reader.GetOrdinal("latitude")) ? null : reader.GetDouble("latitude"),
                Longitude = reader.IsDBNull(reader.GetOrdinal("longitude")) ? null : reader.GetDouble("longitude"),
                PlaceId = reader.IsDBNull(reader.GetOrdinal("place_id")) ? null : reader.GetString("place_id"),
                CreatedAt = reader.GetDateTime("created_at")
            });
        }
        return branches;
    }

    /// <summary>
    /// Loads sales and expense totals for every active branch across two date ranges.
    /// </summary>
    public async Task<List<BranchFinancialComparison>> LoadBranchFinancialComparisonAsync(
        DateTime currentFrom,
        DateTime currentTo,
        DateTime previousFrom,
        DateTime previousTo)
    {
        var comparisons = new List<BranchFinancialComparison>();
        await using var connection = await OpenConnectionAsync();
        await using var command = new MySqlCommand(
            """
            SELECT b.Id, COALESCE(b.name, '') AS name,
                   COALESCE(s.current_sales, 0) AS current_sales,
                   COALESCE(s.previous_sales, 0) AS previous_sales,
                   COALESCE(e.current_expenses, 0) AS current_expenses,
                   COALESCE(e.previous_expenses, 0) AS previous_expenses
            FROM branches b
            LEFT JOIN (
                SELECT o.branch_id,
                       SUM(CASE WHEN p.payment_date >= @currentFrom AND p.payment_date < @currentTo
                                THEN p.amount_paid ELSE 0 END) AS current_sales,
                       SUM(CASE WHEN p.payment_date >= @previousFrom AND p.payment_date < @previousTo
                                THEN p.amount_paid ELSE 0 END) AS previous_sales
                FROM payments p
                INNER JOIN job_orders o ON o.Id = p.job_order_id
                WHERE p.deleted_at IS NULL
                    AND p.payment_date >= @previousFrom AND p.payment_date < @currentTo
                GROUP BY o.branch_id
            ) s ON s.branch_id = b.Id
            LEFT JOIN (
                SELECT branch_id,
                       SUM(CASE WHEN expense_date >= @currentFrom AND expense_date < @currentTo
                                THEN amount ELSE 0 END) AS current_expenses,
                       SUM(CASE WHEN expense_date >= @previousFrom AND expense_date < @previousTo
                                THEN amount ELSE 0 END) AS previous_expenses
                FROM expenses
                WHERE deleted_at IS NULL
                    AND expense_date >= @previousFrom AND expense_date < @currentTo
                GROUP BY branch_id
            ) e ON e.branch_id = b.Id
            WHERE b.deleted_at IS NULL AND b.status = 'Active'
            ORDER BY b.name, b.Id;
            """,
            connection);
        command.Parameters.AddWithValue("@currentFrom", currentFrom);
        command.Parameters.AddWithValue("@currentTo", currentTo);
        command.Parameters.AddWithValue("@previousFrom", previousFrom);
        command.Parameters.AddWithValue("@previousTo", previousTo);

        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            comparisons.Add(new BranchFinancialComparison(
                reader.GetInt64("Id"),
                reader.GetString("name"),
                reader.GetDecimal("current_sales"),
                reader.GetDecimal("previous_sales"),
                reader.GetDecimal("current_expenses"),
                reader.GetDecimal("previous_expenses")));
        }

        return comparisons;
    }

    /// <summary>
    /// Hydrates the complete workspace data package (customers, services, discounts, orders, payments, inventory, branches).
    /// </summary>
    public async Task<WorkspaceData> LoadWorkspaceAsync() => (await LoadStartupSnapshotAsync()).Workspace;

    /// <summary>
    /// Hydrates both the full workspace snapshot and active staff list in a single multi-result-set
    /// database roundtrip, minimizing startup latency over remote hosted MySQL connections.
    /// </summary>
    public async Task<(WorkspaceData Workspace, List<StaffMember> Staff)> LoadStartupSnapshotAsync(
        long? branchId = null,
        bool allBranches = true,
        bool includeAllBranches = true)
    {
        var data = new WorkspaceData();
        var staff = new List<StaffMember>();
        var customers = new Dictionary<long, Customer>();
        var services = new Dictionary<long, Service>();
        var orders = new Dictionary<long, Order>();

        await using var connection = await OpenConnectionAsync();

        const string batchQuery =
            """
            SELECT Id, first_name, last_name, contact_no, Address, date_registered,
                   latitude, longitude, unit_number, landmark, place_id,
                   date_of_birth, gender, civil_status, occupation
            FROM customers
            WHERE deleted_at IS NULL AND (@allBranches = 1 OR branch_id = @branchId) ORDER BY Id;
            SELECT Id, name, category, unit, quantity, reorder_level, unit_cost, Status FROM inventory_items
            WHERE deleted_at IS NULL AND (@allBranches = 1 OR branch_id = @branchId) ORDER BY name;
            SELECT t.Id, t.item_id, i.name, t.movement_type, t.quantity, t.reason, COALESCE(u.Name, 'System') AS changed_by, t.created_at
            FROM inventory_transactions t
            INNER JOIN inventory_items i ON i.Id = t.item_id
            LEFT JOIN users u ON u.Id = t.user_id
            WHERE @allBranches = 1 OR i.branch_id = @branchId
            ORDER BY t.created_at DESC, t.Id DESC;
            SELECT Id, service_name, Unit, Price, load_capacity_kg, Status, COALESCE(description, '') AS description FROM services WHERE deleted_at IS NULL ORDER BY Id;
            SELECT Id, name, code, discount_type, discount_value, Status, minimum_order_amount, minimum_quantity, first_order_only, eligible_service, starts_at, ends_at, usage_limit, category, requires_verification, verification_id_type, maximum_discount_amount, minimum_weight_kg, uses_per_customer, excludes_add_ons, valid_days_mask FROM discounts WHERE deleted_at IS NULL ORDER BY name;
            SELECT o.Id AS order_id, o.claim_tag_no, o.date_received, o.total_amount,
                   o.order_status, o.date_released, COALESCE(o.Remarks, '') AS Remarks,
                   o.customer_id, c.first_name, c.last_name, COALESCE(c.contact_no, '') AS customer_phone,
                   COALESCE(o.discount_code, '') AS discount_code, COALESCE(o.discount_amount, 0) AS discount_amount,
                   COALESCE(o.discount_eligibility_verified, 0) AS discount_eligibility_verified,
                   d.Quantity, d.weight_kg, d.unit_price, d.service_id
            FROM job_orders o
            INNER JOIN customers c ON c.Id = o.customer_id
            LEFT JOIN job_order_details d ON d.job_order_id = o.Id
            WHERE @allBranches = 1 OR o.branch_id = @branchId
            ORDER BY o.date_received DESC, d.Id;
            SELECT t.job_order_id, t.Status, t.date_updated, COALESCE(u.Name, 'System') AS changed_by
            FROM status_trackings t
            INNER JOIN job_orders o ON o.Id = t.job_order_id
            LEFT JOIN users u ON u.Id = t.user_id
            WHERE @allBranches = 1 OR o.branch_id = @branchId
            ORDER BY t.date_updated;
            SELECT p.Id, o.claim_tag_no, p.amount_paid, p.payment_method, p.payment_date
            FROM payments p
            INNER JOIN job_orders o ON o.Id = p.job_order_id
            WHERE p.deleted_at IS NULL AND (@allBranches = 1 OR o.branch_id = @branchId)
            ORDER BY p.payment_date DESC, p.Id DESC;
            SELECT branches.Id,
                   COALESCE(branches.name, '') AS name,
                   COALESCE(branches.address, '') AS address,
                   COALESCE(branches.phone, '') AS phone,
                   COALESCE(u.Name, branches.manager_name, '') AS manager_name,
                   branches.manager_user_id, COALESCE(branches.branch_type, 'Sub-branch') AS branch_type,
                   COALESCE(branches.status, 'Active') AS status,
                   branches.latitude, branches.longitude, branches.place_id, branches.created_at
            FROM branches
            LEFT JOIN users u ON u.Id = branches.manager_user_id
            WHERE branches.deleted_at IS NULL AND (@includeAllBranches = 1 OR branches.Id = @branchId)
            ORDER BY branches.Id;
            SELECT Id, user_name, Name, Email, Role, branch_id, permission_keys FROM users
            WHERE @includeAllBranches = 1 AND Role <> 'Laundry attendant' AND deleted_at IS NULL ORDER BY Id;
            SELECT Id, category, description, amount, expense_date, payee, payment_method, reference, recorded_by, inventory_transaction_id
            FROM expenses WHERE deleted_at IS NULL
                AND (@allBranches = 1 OR branch_id = @branchId)
            ORDER BY expense_date DESC, created_at DESC, Id DESC;
            """;

        await using var command = new MySqlCommand(batchQuery, connection);
        command.Parameters.AddWithValue("@allBranches", allBranches);
        command.Parameters.AddWithValue("@includeAllBranches", includeAllBranches);
        command.Parameters.AddWithValue("@branchId", (object?)branchId ?? DBNull.Value);
        await using var reader = await command.ExecuteReaderAsync();

        // 1. Active customers
        while (await reader.ReadAsync())
        {
            var customer = new Customer(
                reader.GetString("first_name"),
                reader.GetString("last_name"),
                reader.GetString("contact_no"),
                reader.GetString("Address"),
                reader.GetDateTime("date_registered"))
            {
                Id = reader.GetInt64("Id"),
                Latitude = reader.IsDBNull(reader.GetOrdinal("latitude")) ? null : reader.GetDouble("latitude"),
                Longitude = reader.IsDBNull(reader.GetOrdinal("longitude")) ? null : reader.GetDouble("longitude"),
                UnitNumber = reader.GetString("unit_number"),
                Landmark = reader.GetString("landmark"),
                PlaceId = reader.IsDBNull(reader.GetOrdinal("place_id")) ? null : reader.GetString("place_id"),
                DateOfBirth = reader.IsDBNull(reader.GetOrdinal("date_of_birth")) ? null : reader.GetDateTime("date_of_birth"),
                Gender = reader.GetString("gender"),
                CivilStatus = reader.GetString("civil_status"),
                Occupation = reader.GetString("occupation")
            };
            customers.Add(customer.Id, customer);
            data.Customers.Add(customer);
        }

        // 2. Inventory items
        await reader.NextResultAsync();
        while (await reader.ReadAsync())
        {
            data.InventoryItems.Add(new InventoryItem(
                reader.GetString("name"),
                reader.GetString("category"),
                reader.GetString("unit"),
                reader.GetDecimal("quantity"),
                reader.GetDecimal("reorder_level"),
                reader.GetString("Status"))
            {
                Id = reader.GetInt64("Id"),
                UnitCost = reader.GetDecimal("unit_cost")
            });
        }

        // 3. Inventory movements
        await reader.NextResultAsync();
        while (await reader.ReadAsync())
        {
            data.InventoryMovements.Add(new InventoryMovement(
                reader.GetInt64("item_id"),
                reader.GetString("name"),
                reader.GetString("movement_type"),
                reader.GetDecimal("quantity"),
                reader.GetString("reason"),
                reader.GetString("changed_by"),
                reader.GetDateTime("created_at"))
            {
                Id = reader.GetInt64("Id")
            });
        }

        // 4. Services
        await reader.NextResultAsync();
        while (await reader.ReadAsync())
        {
            var service = new Service(
                reader.GetString("service_name"),
                reader.GetString("Unit"),
                reader.GetDecimal("Price"),
                reader.GetString("description"))
            {
                Id = reader.GetInt64("Id"),
                LoadCapacityKg = reader.IsDBNull(reader.GetOrdinal("load_capacity_kg")) ? null : reader.GetDecimal("load_capacity_kg"),
                Status = reader.GetString("Status")
            };
            services.Add(service.Id, service);
            data.Services.Add(service);
        }

        // 5. Discounts
        await reader.NextResultAsync();
        while (await reader.ReadAsync())
        {
            var category = reader.GetString("category");
            var verificationIdType = reader.IsDBNull(reader.GetOrdinal("verification_id_type"))
                ? category switch
                {
                    "Senior citizen" => "Senior Citizen",
                    "PWD" => "PWD",
                    "Student" => "Student",
                    _ => null
                }
                : reader.GetString("verification_id_type");
            data.Discounts.Add(new Discount(
                reader.GetString("name"),
                reader.GetString("code"),
                reader.GetString("discount_type"),
                reader.GetDecimal("discount_value"),
                reader.GetString("Status"))
            {
                Id = reader.GetInt64("Id"),
                MinimumOrderAmount = reader.GetDecimal("minimum_order_amount"),
                MinimumQuantity = reader.GetDecimal("minimum_quantity"),
                FirstOrderOnly = reader.GetBoolean("first_order_only"),
                EligibleService = reader.IsDBNull(reader.GetOrdinal("eligible_service")) ? null : reader.GetString("eligible_service"),
                StartsAt = reader.IsDBNull(reader.GetOrdinal("starts_at")) ? null : reader.GetDateTime("starts_at"),
                EndsAt = reader.IsDBNull(reader.GetOrdinal("ends_at")) ? null : reader.GetDateTime("ends_at"),
                UsageLimit = reader.IsDBNull(reader.GetOrdinal("usage_limit")) ? null : reader.GetInt32("usage_limit"),
                Category = category,
                RequiresVerification = reader.GetBoolean("requires_verification"),
                VerificationIdType = verificationIdType,
                MaximumDiscountAmount = reader.IsDBNull(reader.GetOrdinal("maximum_discount_amount")) ? null : reader.GetDecimal("maximum_discount_amount"),
                MinimumWeightKg = reader.GetDecimal("minimum_weight_kg"),
                UsesPerCustomer = reader.IsDBNull(reader.GetOrdinal("uses_per_customer")) ? null : reader.GetInt32("uses_per_customer"),
                ExcludeAddOns = reader.GetBoolean("excludes_add_ons"),
                ValidDaysMask = Convert.ToInt32(reader["valid_days_mask"])
            });
        }

        // 6. Job orders
        await reader.NextResultAsync();
        while (await reader.ReadAsync())
        {
            var id = reader.GetInt64("order_id");
            if (orders.ContainsKey(id))
                continue;

            var quantity = reader.IsDBNull(reader.GetOrdinal("weight_kg"))
                ? (reader.IsDBNull(reader.GetOrdinal("Quantity")) ? 0 : reader.GetDecimal("Quantity"))
                : reader.GetDecimal("weight_kg");
            var price = reader.IsDBNull(reader.GetOrdinal("unit_price")) ? 0 : reader.GetDecimal("unit_price");
            var serviceId = reader.IsDBNull(reader.GetOrdinal("service_id")) ? 0 : reader.GetInt64("service_id");
            var service = services.TryGetValue(serviceId, out var item) ? item : new Service("", "kg", 0, "");

            var order = new Order(
                reader.GetString("claim_tag_no"),
                $"{reader.GetString("first_name")} {reader.GetString("last_name")}",
                service.Name,
                quantity,
                price,
                reader.GetDateTime("date_received"),
                reader.GetString("order_status"),
                reader.GetString("Remarks"))
            {
                CustomerId = reader.GetInt64("customer_id"),
                CustomerPhone = reader.GetString("customer_phone"),
                DiscountCode = reader.GetString("discount_code"),
                DiscountAmount = reader.GetDecimal("discount_amount"),
                DiscountEligibilityVerified = reader.GetBoolean("discount_eligibility_verified"),
                PersistedTotal = reader.GetDecimal("total_amount"),
                Released = reader.IsDBNull(reader.GetOrdinal("date_released")) ? null : reader.GetDateTime("date_released"),
                StatusHistory = new()
            };
            orders.Add(id, order);
            data.Orders.Add(order);
        }

        // 7. Status trackings
        await reader.NextResultAsync();
        while (await reader.ReadAsync())
        {
            if (orders.TryGetValue(reader.GetInt64("job_order_id"), out var order))
            {
                order.StatusHistory.Add(new(reader.GetString("Status"), reader.GetString("changed_by"), reader.GetDateTime("date_updated")));
            }
        }
        foreach (var order in data.Orders.Where(x => x.StatusHistory.Count == 0))
        {
            order.StatusHistory.Add(new(order.Status, "System", order.Received));
        }

        // 8. Payments
        await reader.NextResultAsync();
        while (await reader.ReadAsync())
        {
            data.Payments.Add(new Payment(
                reader.GetString("claim_tag_no"),
                reader.GetDecimal("amount_paid"),
                reader.GetString("payment_method"),
                reader.GetDateTime("payment_date"))
            {
                Id = reader.GetInt64("Id")
            });
        }

        // 9. Active shop branches
        await reader.NextResultAsync();
        while (await reader.ReadAsync())
        {
            data.Branches.Add(new Branch(
                reader.GetString("name"),
                reader.GetString("address"),
                reader.GetString("phone"),
                reader.GetString("manager_name"),
                reader.GetString("status"))
            {
                Id = reader.GetInt64("Id"),
                BranchType = reader.GetString("branch_type"),
                Latitude = reader.IsDBNull(reader.GetOrdinal("latitude")) ? null : reader.GetDouble("latitude"),
                Longitude = reader.IsDBNull(reader.GetOrdinal("longitude")) ? null : reader.GetDouble("longitude"),
                PlaceId = reader.IsDBNull(reader.GetOrdinal("place_id")) ? null : reader.GetString("place_id"),
                ManagerId = reader.IsDBNull(reader.GetOrdinal("manager_user_id")) ? null : reader.GetInt64("manager_user_id"),
                CreatedAt = reader.GetDateTime("created_at")
            });
        }

        // 10. Active staff accounts
        await reader.NextResultAsync();
        while (await reader.ReadAsync())
        {
            staff.Add(new StaffMember(reader.GetString("Name"), reader.GetString("Email"), reader.GetString("Role"), "Active")
            {
                Id = reader.GetInt64("Id"),
                Username = reader.GetString("user_name"),
                BranchId = reader.IsDBNull(reader.GetOrdinal("branch_id")) ? null : reader.GetInt64("branch_id"),
                PermissionKeysJson = reader.IsDBNull(reader.GetOrdinal("permission_keys")) ? null : reader.GetString("permission_keys")
            });
        }

        // 11. Branch expenses
        await reader.NextResultAsync();
        while (await reader.ReadAsync())
        {
            data.Expenses.Add(new Expense(
                reader.GetString("category"),
                reader.GetString("description"),
                reader.GetDecimal("amount"),
                reader.GetDateTime("expense_date"),
                reader.GetString("payee"),
                reader.GetString("payment_method"),
                reader.GetString("reference"),
                reader.GetString("recorded_by"))
            {
                Id = reader.GetInt64("Id"),
                InventoryTransactionId = reader.IsDBNull(reader.GetOrdinal("inventory_transaction_id"))
                    ? null
                    : reader.GetInt64("inventory_transaction_id")
            });
        }

        return (data, staff);
    }

    #endregion

    #region 4a. Branch Management

    /// <summary>
    /// Inserts a new shop branch or updates an existing branch's details and Google Maps location.
    /// </summary>
    public async Task<long> SaveBranchAsync(long? id, Branch branch)
    {
        await using var connection = await OpenConnectionAsync();
        if (branch.ManagerId.HasValue)
        {
            if (!id.HasValue)
                throw new InvalidOperationException("Create the branch and assign the manager to it before linking the manager.");

            await using var managerCheck = new MySqlCommand(
                "SELECT EXISTS(SELECT 1 FROM users WHERE Id = @managerId AND Role = 'Manager' AND branch_id = @branchId AND deleted_at IS NULL);",
                connection);
            managerCheck.Parameters.AddWithValue("@managerId", branch.ManagerId.Value);
            managerCheck.Parameters.AddWithValue("@branchId", id.Value);
            if (Convert.ToInt32(await managerCheck.ExecuteScalarAsync()) == 0)
                throw new InvalidOperationException("The selected manager must be an active Manager assigned to this branch.");
        }

        var sql = id is null
            ? "INSERT INTO branches (name, address, phone, manager_name, manager_user_id, branch_type, status, latitude, longitude, place_id, created_at, updated_at) " +
              "VALUES (@name, @address, @phone, @manager, @managerId, @branchType, @status, @lat, @lng, @placeId, @now, @now);"
            : "UPDATE branches SET name = @name, address = @address, phone = @phone, manager_name = @manager, manager_user_id = @managerId, " +
              "branch_type = @branchType, status = @status, latitude = @lat, longitude = @lng, place_id = @placeId, updated_at = @now WHERE Id = @id;";

        await using var command = new MySqlCommand(sql, connection);
        command.Parameters.AddWithValue("@name", branch.Name);
        command.Parameters.AddWithValue("@address", branch.Address);
        command.Parameters.AddWithValue("@phone", branch.Phone);
        command.Parameters.AddWithValue("@manager", branch.ManagerName);
        command.Parameters.AddWithValue("@managerId", (object?)branch.ManagerId ?? DBNull.Value);
        command.Parameters.AddWithValue("@branchType", branch.BranchType);
        command.Parameters.AddWithValue("@status", branch.Status);
        command.Parameters.AddWithValue("@lat", (object?)branch.Latitude ?? DBNull.Value);
        command.Parameters.AddWithValue("@lng", (object?)branch.Longitude ?? DBNull.Value);
        command.Parameters.AddWithValue("@placeId", (object?)branch.PlaceId ?? DBNull.Value);
        command.Parameters.AddWithValue("@now", DateTime.Now);
        if (id is not null) command.Parameters.AddWithValue("@id", id.Value);

        await command.ExecuteNonQueryAsync();
        if (id.HasValue) return id.Value;

        await using var getId = new MySqlCommand("SELECT LAST_INSERT_ID();", connection);
        return Convert.ToInt64(await getId.ExecuteScalarAsync());
    }

    /// <summary>
    /// Soft-deletes a branch so it is hidden from active branch listings.
    /// </summary>
    public async Task ArchiveBranchAsync(long id)
    {
        await using var connection = await OpenConnectionAsync();
        await using (var activeBranches = new MySqlCommand(
            "SELECT COUNT(*) FROM branches WHERE deleted_at IS NULL AND status = 'Active' AND Id <> @id;",
            connection))
        {
            activeBranches.Parameters.AddWithValue("@id", id);
            if (Convert.ToInt32(await activeBranches.ExecuteScalarAsync()) == 0)
                throw new InvalidOperationException("Keep at least one active branch in LaundryTrack.");
        }

        await using (var assignedStaff = new MySqlCommand(
            "SELECT COUNT(*) FROM users WHERE branch_id = @id AND deleted_at IS NULL;",
            connection))
        {
            assignedStaff.Parameters.AddWithValue("@id", id);
            if (Convert.ToInt32(await assignedStaff.ExecuteScalarAsync()) > 0)
                throw new InvalidOperationException("Reassign or archive this branch's team accounts before archiving the branch.");
        }

        await using var command = new MySqlCommand(
            "UPDATE branches SET deleted_at = @now, updated_at = @now WHERE Id = @id AND deleted_at IS NULL;",
            connection);
        command.Parameters.AddWithValue("@now", DateTime.Now);
        command.Parameters.AddWithValue("@id", id);
        await command.ExecuteNonQueryAsync();
    }

    #endregion

    #region 4. Inventory Management

    /// <summary>
    /// Inserts a new inventory supply item or updates an existing item's definition.
    /// </summary>
    public async Task<long> SaveInventoryItemAsync(long? id, InventoryItem item, long? branchId)
    {
        var assignedBranchId = RequireBranchId(branchId);
        await using var connection = await OpenConnectionAsync();
        var sql = id is null
            ? "INSERT INTO inventory_items (name, category, unit, quantity, reorder_level, unit_cost, Status, branch_id, created_at, updated_at) " +
              "VALUES (@name, @category, @unit, 0, @reorder, @unitCost, @status, @branchId, @now, @now);"
            : "UPDATE inventory_items SET name = @name, category = @category, unit = @unit, reorder_level = @reorder, unit_cost = @unitCost, " +
              "Status = @status, updated_at = @now WHERE Id = @id AND (@branchId IS NULL OR branch_id = @branchId);";

        await using var command = new MySqlCommand(sql, connection);
        command.Parameters.AddWithValue("@name", item.Name);
        command.Parameters.AddWithValue("@category", item.Category);
        command.Parameters.AddWithValue("@unit", item.Unit);
        command.Parameters.AddWithValue("@reorder", item.ReorderLevel);
        command.Parameters.AddWithValue("@unitCost", item.UnitCost);
        command.Parameters.AddWithValue("@status", item.Status);
        command.Parameters.AddWithValue("@branchId", assignedBranchId);
        command.Parameters.AddWithValue("@now", DateTime.Now);
        if (id is not null) command.Parameters.AddWithValue("@id", id.Value);

        var affected = await command.ExecuteNonQueryAsync();
        if (affected == 0 && id.HasValue)
        {
            await using var exists = new MySqlCommand(
                "SELECT EXISTS(SELECT 1 FROM inventory_items WHERE Id = @id AND (@branchId IS NULL OR branch_id = @branchId));",
                connection);
            exists.Parameters.AddWithValue("@id", id.Value);
            exists.Parameters.AddWithValue("@branchId", assignedBranchId);
            if (Convert.ToInt32(await exists.ExecuteScalarAsync()) == 0)
                throw new InvalidOperationException("This inventory item is not available in the selected branch.");
        }
        if (id.HasValue) return id.Value;

        await using var getId = new MySqlCommand("SELECT LAST_INSERT_ID();", connection);
        return Convert.ToInt64(await getId.ExecuteScalarAsync());
    }

    /// <summary>
    /// Sets an inventory item status to Inactive without deleting its transaction history.
    /// </summary>
    public async Task DeactivateInventoryItemAsync(long id, long? branchId)
    {
        var assignedBranchId = RequireBranchId(branchId);
        await using var connection = await OpenConnectionAsync();
        await using var command = new MySqlCommand("UPDATE inventory_items SET Status = 'Inactive', updated_at = @now WHERE Id = @id AND (@branchId IS NULL OR branch_id = @branchId);", connection);
        command.Parameters.AddWithValue("@now", DateTime.Now);
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@branchId", assignedBranchId);
        if (await command.ExecuteNonQueryAsync() == 0)
            throw new InvalidOperationException("This inventory item is not available in the selected branch.");
    }

    /// <summary>
    /// Soft-deletes and archives an inventory item from the active supply list.
    /// </summary>
    public async Task ArchiveInventoryItemAsync(long id, long? branchId)
    {
        var assignedBranchId = RequireBranchId(branchId);
        await using var connection = await OpenConnectionAsync();
        await using var command = new MySqlCommand(
            "UPDATE inventory_items SET Status = 'Inactive', deleted_at = @now, updated_at = @now WHERE Id = @id AND deleted_at IS NULL AND (@branchId IS NULL OR branch_id = @branchId);",
            connection);
        command.Parameters.AddWithValue("@now", DateTime.Now);
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@branchId", assignedBranchId);
        if (await command.ExecuteNonQueryAsync() == 0)
            throw new InvalidOperationException("This inventory item was not found or is already archived.");
    }

    /// <summary>
    /// Records a stock movement transaction (Stock IN or Stock OUT), recalculates the item's on-hand quantity,
    /// ensures inventory counts never go below zero, and automatically records a Supplies expense on Stock IN
    /// when purchase cost is positive.
    /// </summary>
    public async Task<StockMovementOutcome> RecordInventoryMovementAsync(
        long itemId,
        string direction,
        decimal quantity,
        string reason,
        string username,
        long? branchId,
        decimal? totalPurchaseCost = null,
        string paymentMethod = "Cash")
    {
        var assignedBranchId = RequireBranchId(branchId);
        if (quantity <= 0 || direction is not ("IN" or "OUT"))
            throw new InvalidOperationException("Choose a stock movement and enter a quantity greater than zero.");

        await using var connection = await OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        string itemName;
        string itemUnit;
        decimal currentQuantity;
        decimal unitCost;

        // Lock row with FOR UPDATE to prevent race conditions during concurrent stock updates
        await using (var read = new MySqlCommand("SELECT name, unit, quantity, unit_cost, Status FROM inventory_items WHERE Id = @id AND (@branchId IS NULL OR branch_id = @branchId) FOR UPDATE;", connection, transaction))
        {
            read.Parameters.AddWithValue("@id", itemId);
            read.Parameters.AddWithValue("@branchId", assignedBranchId);
            await using var reader = await read.ExecuteReaderAsync();
            if (!await reader.ReadAsync()) throw new InvalidOperationException("The selected inventory item no longer exists.");
            if (reader.GetString("Status") != "Active") throw new InvalidOperationException("Inactive inventory items cannot receive stock movements.");
            itemName = reader.GetString("name");
            itemUnit = reader.GetString("unit");
            currentQuantity = reader.GetDecimal("quantity");
            unitCost = reader.GetDecimal("unit_cost");
        }

        // Prevent negative stock levels
        if (direction == "OUT" && quantity > currentQuantity)
            throw new InvalidOperationException($"Only {currentQuantity:0.##} units are currently in stock.");

        var userId = await GetUserIdAsync(connection, transaction, username);
        var newQuantity = direction == "IN" ? currentQuantity + quantity : currentQuantity - quantity;
        var at = DateTime.Now;

        // Update on-hand balance
        await using (var update = new MySqlCommand("UPDATE inventory_items SET quantity = @quantity, updated_at = @now WHERE Id = @id AND branch_id = @branchId;", connection, transaction))
        {
            update.Parameters.AddWithValue("@quantity", newQuantity);
            update.Parameters.AddWithValue("@now", at);
            update.Parameters.AddWithValue("@id", itemId);
            update.Parameters.AddWithValue("@branchId", assignedBranchId);
            await update.ExecuteNonQueryAsync();
        }

        // Insert audit trail record
        long movementId;
        await using (var insert = new MySqlCommand(
            "INSERT INTO inventory_transactions (item_id, movement_type, quantity, reason, user_id, created_at) " +
            "VALUES (@item, @direction, @quantity, @reason, @user, @now); SELECT LAST_INSERT_ID();", connection, transaction))
        {
            insert.Parameters.AddWithValue("@item", itemId);
            insert.Parameters.AddWithValue("@direction", direction);
            insert.Parameters.AddWithValue("@quantity", quantity);
            insert.Parameters.AddWithValue("@reason", reason.Trim());
            insert.Parameters.AddWithValue("@user", userId);
            insert.Parameters.AddWithValue("@now", at);
            movementId = Convert.ToInt64(await insert.ExecuteScalarAsync());
        }

        Expense? autoExpense = null;
        if (direction == "IN")
        {
            var effectiveCost = totalPurchaseCost ?? decimal.Round(quantity * unitCost, 2, MidpointRounding.AwayFromZero);
            if (effectiveCost > 0)
            {
                var safeMethod = ExpenseService.PaymentMethods.Contains(paymentMethod, StringComparer.Ordinal)
                    ? paymentMethod
                    : "Cash";
                var trimmedReason = reason.Trim();
                var description = string.IsNullOrWhiteSpace(trimmedReason) ||
                                  trimmedReason.Equals("Manual stock in", StringComparison.OrdinalIgnoreCase)
                    ? $"Stock in: {itemName} ({quantity:0.##} {itemUnit})"
                    : $"Stock in: {itemName} ({quantity:0.##} {itemUnit}) — {trimmedReason}";
                if (description.Length > 255)
                    description = description[..255];
                var reference = $"INV-{movementId}";

                long expenseId;
                await using (var insertExpense = new MySqlCommand(
                    "INSERT INTO expenses (branch_id, category, description, amount, expense_date, payee, payment_method, reference, recorded_by, inventory_transaction_id, created_at, updated_at) " +
                    "VALUES (@branchId, 'Supplies', @description, @amount, @date, '', @method, @reference, @recordedBy, @invTxId, @now, @now); SELECT LAST_INSERT_ID();",
                    connection, transaction))
                {
                    insertExpense.Parameters.AddWithValue("@branchId", assignedBranchId);
                    insertExpense.Parameters.AddWithValue("@description", description);
                    insertExpense.Parameters.AddWithValue("@amount", effectiveCost);
                    insertExpense.Parameters.AddWithValue("@date", at.Date);
                    insertExpense.Parameters.AddWithValue("@method", safeMethod);
                    insertExpense.Parameters.AddWithValue("@reference", reference);
                    insertExpense.Parameters.AddWithValue("@recordedBy", username);
                    insertExpense.Parameters.AddWithValue("@invTxId", movementId);
                    insertExpense.Parameters.AddWithValue("@now", at);
                    expenseId = Convert.ToInt64(await insertExpense.ExecuteScalarAsync());
                }

                autoExpense = new Expense("Supplies", description, effectiveCost, at.Date, "", safeMethod, reference, username)
                {
                    Id = expenseId,
                    InventoryTransactionId = movementId
                };
            }
        }

        await transaction.CommitAsync();
        var movement = new InventoryMovement(itemId, itemName, direction, quantity, reason.Trim(), username, at)
        {
            Id = movementId
        };
        return new StockMovementOutcome(movement, autoExpense);
    }

    #endregion

    #region 4a. Expense Tracking

    /// <summary>Creates or updates an expense within the selected branch.</summary>
    public async Task<long> SaveExpenseAsync(long? id, Expense expense, long? branchId)
    {
        var assignedBranchId = RequireBranchId(branchId);
        await using var connection = await OpenConnectionAsync();
        var now = DateTime.Now;
        var sql = id is null
            ? "INSERT INTO expenses (branch_id, category, description, amount, expense_date, payee, payment_method, reference, recorded_by, created_at, updated_at) " +
              "VALUES (@branchId, @category, @description, @amount, @date, @payee, @method, @reference, @recordedBy, @now, @now);"
            : "UPDATE expenses SET category = @category, description = @description, amount = @amount, expense_date = @date, " +
              "payee = @payee, payment_method = @method, reference = @reference, updated_at = @now " +
              "WHERE Id = @id AND branch_id = @branchId AND deleted_at IS NULL;";

        await using var command = new MySqlCommand(sql, connection);
        command.Parameters.AddWithValue("@branchId", assignedBranchId);
        command.Parameters.AddWithValue("@category", expense.Category);
        command.Parameters.AddWithValue("@description", expense.Description);
        command.Parameters.AddWithValue("@amount", expense.Amount);
        command.Parameters.AddWithValue("@date", expense.Date.Date);
        command.Parameters.AddWithValue("@payee", expense.Payee);
        command.Parameters.AddWithValue("@method", expense.Method);
        command.Parameters.AddWithValue("@reference", expense.Reference);
        command.Parameters.AddWithValue("@recordedBy", expense.RecordedBy);
        command.Parameters.AddWithValue("@now", now);
        if (id.HasValue)
            command.Parameters.AddWithValue("@id", id.Value);

        if (await command.ExecuteNonQueryAsync() == 0 && id.HasValue)
        {
            await using var exists = new MySqlCommand(
                "SELECT EXISTS(SELECT 1 FROM expenses WHERE Id = @id AND branch_id = @branchId AND deleted_at IS NULL);",
                connection);
            exists.Parameters.AddWithValue("@id", id.Value);
            exists.Parameters.AddWithValue("@branchId", assignedBranchId);
            if (Convert.ToInt32(await exists.ExecuteScalarAsync()) == 0)
                throw new InvalidOperationException("This expense is not available in the selected branch.");
        }
        if (id.HasValue)
            return id.Value;

        await using var getId = new MySqlCommand("SELECT LAST_INSERT_ID();", connection);
        return Convert.ToInt64(await getId.ExecuteScalarAsync());
    }

    /// <summary>Soft-archives an expense belonging to the selected branch.</summary>
    public async Task ArchiveExpenseAsync(long id, long? branchId)
    {
        var assignedBranchId = RequireBranchId(branchId);
        await using var connection = await OpenConnectionAsync();
        await using var command = new MySqlCommand(
            "UPDATE expenses SET deleted_at = @now, updated_at = @now " +
            "WHERE Id = @id AND branch_id = @branchId AND deleted_at IS NULL;",
            connection);
        command.Parameters.AddWithValue("@now", DateTime.Now);
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@branchId", assignedBranchId);
        if (await command.ExecuteNonQueryAsync() == 0)
            throw new InvalidOperationException("This expense is not available in the selected branch.");
    }

    #endregion

    #region 5. Customer Profile Operations

    /// <summary>
    /// Inserts a new customer profile.
    /// </summary>
    public async Task<long> AddCustomerAsync(Customer customer, string username, long? branchId)
    {
        var assignedBranchId = RequireBranchId(branchId);
        await using var connection = await OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var userId = await GetUserIdAsync(connection, transaction, username);
        var id = await InsertCustomerAsync(connection, transaction, customer, userId, assignedBranchId);
        await transaction.CommitAsync();
        return id;
    }

    /// <summary>
    /// Soft-deletes a customer profile without affecting past job orders.
    /// </summary>
    public async Task DeleteCustomerAsync(long customerId, long? branchId)
    {
        var assignedBranchId = RequireBranchId(branchId);
        await using var connection = await OpenConnectionAsync();
        await using var command = new MySqlCommand(
            "UPDATE customers SET deleted_at = @now, updated_at = @now WHERE Id = @id AND deleted_at IS NULL AND (@branchId IS NULL OR branch_id = @branchId);", connection);
        command.Parameters.AddWithValue("@now", DateTime.Now);
        command.Parameters.AddWithValue("@id", customerId);
        command.Parameters.AddWithValue("@branchId", assignedBranchId);
        if (await command.ExecuteNonQueryAsync() == 0)
            throw new InvalidOperationException("This customer was not found or is already archived.");
    }

    /// <summary>
    /// Updates customer demographic information.
    /// </summary>
    public async Task UpdateCustomerAsync(long customerId, Customer customer, long? branchId)
    {
        var assignedBranchId = RequireBranchId(branchId);
        await using var connection = await OpenConnectionAsync();
        await using var command = new MySqlCommand(
            "UPDATE customers SET first_name = @first, last_name = @last, contact_no = @phone, Address = @address, " +
            "latitude = @latitude, longitude = @longitude, unit_number = @unitNumber, landmark = @landmark, place_id = @placeId, " +
            "date_of_birth = @dateOfBirth, gender = @gender, civil_status = @civilStatus, occupation = @occupation, " +
            "updated_at = @updated WHERE Id = @id AND (@branchId IS NULL OR branch_id = @branchId);",
            connection);
        command.Parameters.AddWithValue("@first", customer.First);
        command.Parameters.AddWithValue("@last", customer.Last);
        command.Parameters.AddWithValue("@phone", customer.Phone);
        command.Parameters.AddWithValue("@address", customer.Address);
        command.Parameters.AddWithValue("@latitude", (object?)customer.Latitude ?? DBNull.Value);
        command.Parameters.AddWithValue("@longitude", (object?)customer.Longitude ?? DBNull.Value);
        command.Parameters.AddWithValue("@unitNumber", customer.UnitNumber);
        command.Parameters.AddWithValue("@landmark", customer.Landmark);
        command.Parameters.AddWithValue("@placeId", (object?)customer.PlaceId ?? DBNull.Value);
        command.Parameters.AddWithValue("@dateOfBirth", (object?)customer.DateOfBirth?.Date ?? DBNull.Value);
        command.Parameters.AddWithValue("@gender", customer.Gender);
        command.Parameters.AddWithValue("@civilStatus", customer.CivilStatus);
        command.Parameters.AddWithValue("@occupation", customer.Occupation);
        command.Parameters.AddWithValue("@updated", DateTime.Now);
        command.Parameters.AddWithValue("@id", customerId);
        command.Parameters.AddWithValue("@branchId", assignedBranchId);

        if (await command.ExecuteNonQueryAsync() == 0)
        {
            await using var exists = new MySqlCommand("SELECT EXISTS(SELECT 1 FROM customers WHERE Id = @id AND (@branchId IS NULL OR branch_id = @branchId));", connection);
            exists.Parameters.AddWithValue("@id", customerId);
            exists.Parameters.AddWithValue("@branchId", assignedBranchId);
            if (Convert.ToInt32(await exists.ExecuteScalarAsync()) == 0)
                throw new InvalidOperationException($"Customer {customerId} was not found in the LaundryTrack database.");
        }
    }

    #endregion

    #region 6. Services & Promotions

    /// <summary>
    /// Creates a new service offering or updates an existing service's pricing and details.
    /// </summary>
    public async Task SaveServiceAsync(string? oldName, Service service)
    {
        await using var connection = await OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        if (oldName is null)
        {
            await InsertServiceAsync(connection, transaction, service);
        }
        else
        {
            await using var command = new MySqlCommand(
                "UPDATE services SET service_name = @name, Unit = @unit, Price = @price, load_capacity_kg = @capacity, " +
                "Status = @status, description = @description, updated_at = @updated WHERE service_name = @oldName LIMIT 1;",
                connection, transaction);
            command.Parameters.AddWithValue("@name", service.Name);
            command.Parameters.AddWithValue("@unit", service.Unit);
            command.Parameters.AddWithValue("@price", service.Price);
            command.Parameters.AddWithValue("@capacity", service.LoadCapacityKg is null ? DBNull.Value : service.LoadCapacityKg.Value);
            command.Parameters.AddWithValue("@status", service.Status);
            command.Parameters.AddWithValue("@description", service.Description);
            command.Parameters.AddWithValue("@updated", DateTime.Now);
            command.Parameters.AddWithValue("@oldName", oldName);

            if (await command.ExecuteNonQueryAsync() == 0)
            {
                await using var exists = new MySqlCommand("SELECT EXISTS(SELECT 1 FROM services WHERE service_name = @oldName AND deleted_at IS NULL);", connection, transaction);
                exists.Parameters.AddWithValue("@oldName", oldName);
                if (Convert.ToInt32(await exists.ExecuteScalarAsync()) == 0)
                    throw new InvalidOperationException($"Service '{oldName}' was not found in the LaundryTrack database.");
            }
        }
        await transaction.CommitAsync();
    }

    /// <summary>
    /// Soft-deletes a service offering by marking it Inactive and setting deleted_at.
    /// </summary>
    public async Task DeleteServiceAsync(string name)
    {
        await using var connection = await OpenConnectionAsync();
        await using var command = new MySqlCommand(
            "UPDATE services SET Status = 'Inactive', deleted_at = @now, updated_at = @now WHERE service_name = @name AND deleted_at IS NULL;", connection);
        command.Parameters.AddWithValue("@now", DateTime.Now);
        command.Parameters.AddWithValue("@name", name);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Creates a new discount coupon or updates an existing discount rule.
    /// </summary>
    public async Task SaveDiscountAsync(long? id, Discount discount)
    {
        await using var connection = await OpenConnectionAsync();
        var sql = id is null
            ? "INSERT INTO discounts (name, code, discount_type, discount_value, Status, minimum_order_amount, minimum_quantity, " +
              "first_order_only, eligible_service, starts_at, ends_at, usage_limit, category, requires_verification, verification_id_type, " +
              "maximum_discount_amount, minimum_weight_kg, uses_per_customer, excludes_add_ons, valid_days_mask, created_at, updated_at) " +
              "VALUES (@name, @code, @type, @value, @status, @minimum, @quantity, @firstOrder, @service, @starts, @ends, @limit, " +
              "@category, @requiresVerification, @verificationIdType, @maximumDiscount, @minimumWeight, @usesPerCustomer, @excludeAddOns, @validDays, @now, @now);"
            : "UPDATE discounts SET name = @name, code = @code, discount_type = @type, discount_value = @value, Status = @status, " +
              "minimum_order_amount = @minimum, minimum_quantity = @quantity, first_order_only = @firstOrder, eligible_service = @service, " +
              "starts_at = @starts, ends_at = @ends, usage_limit = @limit, category = @category, " +
              "requires_verification = @requiresVerification, verification_id_type = @verificationIdType, " +
              "maximum_discount_amount = @maximumDiscount, minimum_weight_kg = @minimumWeight, uses_per_customer = @usesPerCustomer, " +
              "excludes_add_ons = @excludeAddOns, valid_days_mask = @validDays, updated_at = @now WHERE Id = @id;";

        await using var command = new MySqlCommand(sql, connection);
        command.Parameters.AddWithValue("@name", discount.Name);
        command.Parameters.AddWithValue("@code", discount.Code);
        command.Parameters.AddWithValue("@type", discount.Type);
        command.Parameters.AddWithValue("@value", discount.Value);
        command.Parameters.AddWithValue("@status", discount.Status);
        command.Parameters.AddWithValue("@minimum", discount.MinimumOrderAmount);
        command.Parameters.AddWithValue("@quantity", discount.MinimumQuantity);
        command.Parameters.AddWithValue("@firstOrder", discount.FirstOrderOnly);
        command.Parameters.AddWithValue("@service", (object?)discount.EligibleService ?? DBNull.Value);
        command.Parameters.AddWithValue("@starts", discount.StartsAt is null ? DBNull.Value : discount.StartsAt.Value.Date);
        command.Parameters.AddWithValue("@ends", discount.EndsAt is null ? DBNull.Value : discount.EndsAt.Value.Date);
        command.Parameters.AddWithValue("@limit", (object?)discount.UsageLimit ?? DBNull.Value);
        command.Parameters.AddWithValue("@category", discount.Category);
        command.Parameters.AddWithValue("@requiresVerification", discount.RequiresVerification);
        command.Parameters.AddWithValue("@verificationIdType", (object?)discount.VerificationIdType ?? DBNull.Value);
        command.Parameters.AddWithValue("@maximumDiscount", (object?)discount.MaximumDiscountAmount ?? DBNull.Value);
        command.Parameters.AddWithValue("@minimumWeight", discount.MinimumWeightKg);
        command.Parameters.AddWithValue("@usesPerCustomer", (object?)discount.UsesPerCustomer ?? DBNull.Value);
        command.Parameters.AddWithValue("@excludeAddOns", discount.ExcludeAddOns);
        command.Parameters.AddWithValue("@validDays", discount.ValidDaysMask);
        command.Parameters.AddWithValue("@now", DateTime.Now);
        if (id is not null) command.Parameters.AddWithValue("@id", id.Value);

        await command.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Soft-deletes a discount coupon code.
    /// </summary>
    public async Task DeleteDiscountAsync(long id)
    {
        await using var connection = await OpenConnectionAsync();
        await using var command = new MySqlCommand(
            "UPDATE discounts SET deleted_at = @now, updated_at = @now WHERE Id = @id AND deleted_at IS NULL;", connection);
        command.Parameters.AddWithValue("@now", DateTime.Now);
        command.Parameters.AddWithValue("@id", id);
        await command.ExecuteNonQueryAsync();
    }

    #endregion

    #region 7. Orders & Payments Operations

    /// <summary>
    /// Adds a new job order, stores service line details, logs initial status progression,
    /// and assigns an accountable staff member.
    /// </summary>
    public async Task AddOrderAsync(Order order, string unit, string username, long? branchId)
    {
        var assignedBranchId = RequireBranchId(branchId);
        await using var connection = await OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        var customerId = order.CustomerId > 0
            ? order.CustomerId
            : await GetCustomerIdAsync(connection, transaction, order.Customer);
        var serviceId = await GetServiceIdAsync(connection, transaction, order.Service);
        var users = await GetUserIdsAsync(connection, transaction);
        await using (var customerCheck = new MySqlCommand(
            "SELECT EXISTS(SELECT 1 FROM customers WHERE Id = @customerId AND branch_id = @branchId);",
            connection,
            transaction))
        {
            customerCheck.Parameters.AddWithValue("@customerId", customerId);
            customerCheck.Parameters.AddWithValue("@branchId", assignedBranchId);
            if (Convert.ToInt32(await customerCheck.ExecuteScalarAsync()) == 0)
                throw new InvalidOperationException("The selected customer is not available in this branch.");
        }

        await InsertOrderAsync(connection, transaction, order, customerId, serviceId, unit, users, username, assignedBranchId);
        await transaction.CommitAsync();
    }

    /// <summary>
    /// Advances or updates an order's lifecycle status, records timestamps (including release date),
    /// and appends an audit record to status_trackings.
    /// </summary>
    public async Task UpdateOrderStatusAsync(string tag, string status, string username, DateTime updatedAt, long? branchId)
    {
        var assignedBranchId = RequireBranchId(branchId);
        await using var connection = await OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        long orderId;
        await using (var find = new MySqlCommand(
            "SELECT Id FROM job_orders WHERE claim_tag_no = @tag AND (@branchId IS NULL OR branch_id = @branchId) FOR UPDATE;",
            connection, transaction))
        {
            find.Parameters.AddWithValue("@tag", tag);
            find.Parameters.AddWithValue("@branchId", assignedBranchId);
            var value = await find.ExecuteScalarAsync();
            if (value is null) throw new InvalidOperationException("This order is not available in the selected branch.");
            orderId = Convert.ToInt64(value);
        }
        var userId = await GetUserIdAsync(connection, transaction, username);

        // Update the primary order record
        await using (var update = new MySqlCommand(
            "UPDATE job_orders SET order_status = @status, date_released = @released, updated_at = @updated WHERE Id = @id;",
            connection, transaction))
        {
            update.Parameters.AddWithValue("@status", status);
            update.Parameters.AddWithValue("@released", status == "Released" ? updatedAt : DBNull.Value);
            update.Parameters.AddWithValue("@updated", updatedAt);
            update.Parameters.AddWithValue("@id", orderId);
            await update.ExecuteNonQueryAsync();
        }

        // Append historical status change tracking
        await using (var history = new MySqlCommand(
            "INSERT INTO status_trackings (Status, date_updated, job_order_id, user_id, created_at, updated_at) " +
            "VALUES (@status, @updated, @orderId, @userId, @updated, @updated);",
            connection, transaction))
        {
            history.Parameters.AddWithValue("@status", status);
            history.Parameters.AddWithValue("@updated", updatedAt);
            history.Parameters.AddWithValue("@orderId", orderId);
            history.Parameters.AddWithValue("@userId", userId);
            await history.ExecuteNonQueryAsync();
        }

        await transaction.CommitAsync();
    }

    /// <summary>
    /// Records a payment transaction against a job order, increments the daily sales summary,
    /// and generates a POS transaction receipt record.
    /// </summary>
    public async Task AddPaymentAsync(Payment payment, string username, long? branchId)
    {
        var assignedBranchId = RequireBranchId(branchId);
        await using var connection = await OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        long orderId;
        await using (var find = new MySqlCommand(
            "SELECT Id FROM job_orders WHERE claim_tag_no = @tag AND (@branchId IS NULL OR branch_id = @branchId) FOR UPDATE;",
            connection, transaction))
        {
            find.Parameters.AddWithValue("@tag", payment.Tag);
            find.Parameters.AddWithValue("@branchId", assignedBranchId);
            var value = await find.ExecuteScalarAsync();
            if (value is null) throw new InvalidOperationException("This order is not available in the selected branch.");
            orderId = Convert.ToInt64(value);
        }
        var userId = await GetUserIdAsync(connection, transaction, username);

        await InsertPaymentAsync(connection, transaction, payment, orderId, userId);
        await transaction.CommitAsync();
    }

    /// <summary>
    /// Updates an existing payment transaction's amount, method, and date,
    /// ensuring POS records and daily sales totals across both affected dates are accurately re-summarized.
    /// </summary>
    public async Task UpdatePaymentAsync(long paymentId, decimal amount, string method, DateTime date, long? branchId)
    {
        var assignedBranchId = RequireBranchId(branchId);
        await using var connection = await OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        DateTime oldDate;
        decimal oldAmount;
        long orderId;

        // Fetch current transaction record with row lock
        await using (var find = new MySqlCommand(
            "SELECT p.payment_date, p.amount_paid, p.job_order_id FROM payments p " +
            "INNER JOIN job_orders o ON o.Id = p.job_order_id " +
            "WHERE p.Id = @id AND p.deleted_at IS NULL AND (@branchId IS NULL OR o.branch_id = @branchId) FOR UPDATE;",
            connection, transaction))
        {
            find.Parameters.AddWithValue("@id", paymentId);
            find.Parameters.AddWithValue("@branchId", assignedBranchId);
            await using var reader = await find.ExecuteReaderAsync();
            if (!await reader.ReadAsync()) throw new InvalidOperationException("Transaction not found.");
            oldDate = reader.GetDateTime("payment_date");
            oldAmount = reader.GetDecimal("amount_paid");
            orderId = reader.GetInt64("job_order_id");
        }

        // Update payment record
        await using (var update = new MySqlCommand(
            "UPDATE payments SET amount_paid = @amount, payment_method = @method, payment_date = @date, updated_at = @now WHERE Id = @id;",
            connection, transaction))
        {
            update.Parameters.AddWithValue("@amount", amount);
            update.Parameters.AddWithValue("@method", method);
            update.Parameters.AddWithValue("@date", date);
            update.Parameters.AddWithValue("@now", DateTime.Now);
            update.Parameters.AddWithValue("@id", paymentId);
            await update.ExecuteNonQueryAsync();
        }

        // Update corresponding POS transaction record
        await using (var pos = new MySqlCommand(
            "UPDATE pos_transactions SET total_charges = @amount, transaction_date = @date, updated_at = @now " +
            "WHERE job_order_id = @orderId AND transaction_date = @oldDate AND total_charges = @oldAmount AND deleted_at IS NULL " +
            "ORDER BY Id DESC LIMIT 1;", connection, transaction))
        {
            pos.Parameters.AddWithValue("@amount", amount);
            pos.Parameters.AddWithValue("@date", date);
            pos.Parameters.AddWithValue("@now", DateTime.Now);
            pos.Parameters.AddWithValue("@orderId", orderId);
            pos.Parameters.AddWithValue("@oldDate", oldDate);
            pos.Parameters.AddWithValue("@oldAmount", oldAmount);
            await pos.ExecuteNonQueryAsync();
        }

        // Recompute daily sales summaries for old and new date (if dates differed)
        foreach (var day in new[] { oldDate.Date, date.Date }.Distinct())
        {
            await using var recalc = new MySqlCommand(
                "UPDATE daily_sales_summaries s SET " +
                "s.total_transactions = (SELECT COUNT(*) FROM payments p WHERE DATE(p.payment_date) = s.summary_date AND p.deleted_at IS NULL), " +
                "s.total_sales = COALESCE((SELECT SUM(p.amount_paid) FROM payments p WHERE DATE(p.payment_date) = s.summary_date AND p.deleted_at IS NULL), 0), " +
                "s.updated_at = @now WHERE s.summary_date = @day;", connection, transaction);
            recalc.Parameters.AddWithValue("@now", DateTime.Now);
            recalc.Parameters.AddWithValue("@day", day);
            await recalc.ExecuteNonQueryAsync();
        }

        await transaction.CommitAsync();
    }

    /// <summary>
    /// Soft-deletes a payment transaction and updates the day's financial summary rollup.
    /// </summary>
    public async Task DeletePaymentAsync(long paymentId, long? branchId)
    {
        var assignedBranchId = RequireBranchId(branchId);
        await using var connection = await OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        DateTime paymentDate;
        decimal amount;
        long orderId;

        await using (var find = new MySqlCommand(
            "SELECT p.payment_date, p.amount_paid, p.job_order_id FROM payments p " +
            "INNER JOIN job_orders o ON o.Id = p.job_order_id " +
            "WHERE p.Id = @id AND p.deleted_at IS NULL AND (@branchId IS NULL OR o.branch_id = @branchId) FOR UPDATE;",
            connection, transaction))
        {
            find.Parameters.AddWithValue("@id", paymentId);
            find.Parameters.AddWithValue("@branchId", assignedBranchId);
            await using var reader = await find.ExecuteReaderAsync();
            if (!await reader.ReadAsync())
                throw new InvalidOperationException("This transaction is not available in the selected branch.");
            paymentDate = reader.GetDateTime("payment_date");
            amount = reader.GetDecimal("amount_paid");
            orderId = reader.GetInt64("job_order_id");
        }

        // Archive POS entry
        await using (var archivePos = new MySqlCommand(
            "UPDATE pos_transactions SET deleted_at = @now, updated_at = @now " +
            "WHERE job_order_id = @orderId AND transaction_date = @date AND total_charges = @amount AND deleted_at IS NULL " +
            "ORDER BY Id DESC LIMIT 1;", connection, transaction))
        {
            archivePos.Parameters.AddWithValue("@now", DateTime.Now);
            archivePos.Parameters.AddWithValue("@orderId", orderId);
            archivePos.Parameters.AddWithValue("@date", paymentDate);
            archivePos.Parameters.AddWithValue("@amount", amount);
            await archivePos.ExecuteNonQueryAsync();
        }

        // Archive payment entry
        await using (var archive = new MySqlCommand(
            "UPDATE payments SET deleted_at = @now, updated_at = @now WHERE Id = @id AND deleted_at IS NULL;", connection, transaction))
        {
            archive.Parameters.AddWithValue("@now", DateTime.Now);
            archive.Parameters.AddWithValue("@id", paymentId);
            await archive.ExecuteNonQueryAsync();
        }

        // Recalculate daily sales summary
        await using (var summary = new MySqlCommand(
            "UPDATE daily_sales_summaries SET " +
            "total_transactions = (SELECT COUNT(*) FROM payments WHERE DATE(payment_date) = @date AND deleted_at IS NULL), " +
            "total_sales = COALESCE((SELECT SUM(amount_paid) FROM payments WHERE DATE(payment_date) = @date AND deleted_at IS NULL), 0), " +
            "updated_at = @now WHERE summary_date = @date;", connection, transaction))
        {
            summary.Parameters.AddWithValue("@now", DateTime.Now);
            summary.Parameters.AddWithValue("@date", paymentDate.Date);
            await summary.ExecuteNonQueryAsync();
        }

        await transaction.CommitAsync();
    }

    #endregion

    #region 8. Staff Account Administration

    /// <summary>
    /// Creates or updates a staff user account with hashed password credentials.
    /// </summary>
    public async Task SaveStaffAccountAsync(
        long? id,
        string username,
        string name,
        string email,
        string role,
        string? password,
        long? branchId,
        string permissionKeysJson)
    {
        if (role is not ("Owner / Admin" or "Manager" or "Front desk staff"))
            throw new InvalidOperationException("Only Owner / Admin, Manager, and Front desk staff accounts can use LaundryTrack.");
        if (role != "Owner / Admin" && !branchId.HasValue)
            throw new InvalidOperationException("Assign each employee to an active branch.");

        await using var connection = await OpenConnectionAsync();
        var now = DateTime.Now;
        if (id.HasValue)
        {
            await using var managerAssignment = new MySqlCommand(
                "SELECT EXISTS(SELECT 1 FROM branches WHERE manager_user_id = @id AND " +
                "( @role <> 'Manager' OR Id <> @branchId ) AND deleted_at IS NULL);",
                connection);
            managerAssignment.Parameters.AddWithValue("@id", id.Value);
            managerAssignment.Parameters.AddWithValue("@role", role);
            managerAssignment.Parameters.AddWithValue("@branchId", (object?)branchId ?? DBNull.Value);
            if (Convert.ToInt32(await managerAssignment.ExecuteScalarAsync()) > 0)
                throw new InvalidOperationException("Reassign this account as the branch manager before changing its role or branch.");
        }
        if (role != "Owner / Admin")
        {
            await using var branchCheck = new MySqlCommand(
                "SELECT EXISTS(SELECT 1 FROM branches WHERE Id = @branchId AND status = 'Active' AND deleted_at IS NULL);",
                connection);
            branchCheck.Parameters.AddWithValue("@branchId", branchId!.Value);
            if (Convert.ToInt32(await branchCheck.ExecuteScalarAsync()) == 0)
                throw new InvalidOperationException("Assign this employee to an active branch.");
        }

        try
        {
            if (id is null)
            {
                if (string.IsNullOrWhiteSpace(password))
                    throw new InvalidOperationException("A password is required for a new account.");

                await using var insert = new MySqlCommand(
                    "INSERT INTO users (Name, Email, Password, first_name, last_name, user_name, Role, branch_id, permission_keys, created_at, updated_at) " +
                    "VALUES (@name, @email, @password, @first, @last, @username, @role, @branchId, @permissions, @now, @now);", connection);

                var parts = name.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                insert.Parameters.AddWithValue("@name", name.Trim());
                insert.Parameters.AddWithValue("@email", email.Trim());
                insert.Parameters.AddWithValue("@password", HashPassword(password));
                insert.Parameters.AddWithValue("@first", parts.FirstOrDefault() ?? "");
                insert.Parameters.AddWithValue("@last", parts.ElementAtOrDefault(1) ?? "");
                insert.Parameters.AddWithValue("@username", username.Trim());
                insert.Parameters.AddWithValue("@role", role);
                insert.Parameters.AddWithValue("@branchId", (object?)branchId ?? DBNull.Value);
                insert.Parameters.AddWithValue("@permissions", role == "Owner / Admin" ? DBNull.Value : permissionKeysJson);
                insert.Parameters.AddWithValue("@now", now);
                await insert.ExecuteNonQueryAsync();
            }
            else
            {
                var sql = string.IsNullOrWhiteSpace(password)
                    ? "UPDATE users SET user_name = @username, Name = @name, Email = @email, Role = @role, branch_id = @branchId, permission_keys = @permissions, updated_at = @now WHERE Id = @id;"
                    : "UPDATE users SET user_name = @username, Name = @name, Email = @email, Role = @role, branch_id = @branchId, permission_keys = @permissions, Password = @password, updated_at = @now WHERE Id = @id;";

                await using var update = new MySqlCommand(sql, connection);
                update.Parameters.AddWithValue("@username", username.Trim());
                update.Parameters.AddWithValue("@name", name.Trim());
                update.Parameters.AddWithValue("@email", email.Trim());
                update.Parameters.AddWithValue("@role", role);
                update.Parameters.AddWithValue("@branchId", (object?)branchId ?? DBNull.Value);
                update.Parameters.AddWithValue("@permissions", role == "Owner / Admin" ? DBNull.Value : permissionKeysJson);
                update.Parameters.AddWithValue("@now", now);
                update.Parameters.AddWithValue("@id", id.Value);
                if (!string.IsNullOrWhiteSpace(password))
                    update.Parameters.AddWithValue("@password", HashPassword(password));

                await update.ExecuteNonQueryAsync();
            }
        }
        catch (MySqlException ex) when (ex.Number == 1062)
        {
            throw new InvalidOperationException("That username or email is already in use.");
        }
    }

    /// <summary>
    /// Soft-deletes a staff account while preventing archiving the last active user in the system.
    /// </summary>
    public async Task DeleteStaffAccountAsync(long id)
    {
        await using var connection = await OpenConnectionAsync();
        await using (var managerAssignment = new MySqlCommand(
            "SELECT EXISTS(SELECT 1 FROM branches WHERE manager_user_id = @id AND deleted_at IS NULL);",
            connection))
        {
            managerAssignment.Parameters.AddWithValue("@id", id);
            if (Convert.ToInt32(await managerAssignment.ExecuteScalarAsync()) > 0)
                throw new InvalidOperationException("Assign another manager to this branch before archiving this account.");
        }

        await using var command = new MySqlCommand(
            "UPDATE users SET deleted_at = @now, updated_at = @now " +
            "WHERE Id = @id AND deleted_at IS NULL AND (SELECT COUNT(*) FROM (SELECT Id FROM users WHERE deleted_at IS NULL) AS active_users) > 1;",
            connection);
        command.Parameters.AddWithValue("@now", DateTime.Now);
        command.Parameters.AddWithValue("@id", id);

        if (await command.ExecuteNonQueryAsync() == 0)
            throw new InvalidOperationException("The account was not found, is already archived, or is the last active account.");
    }

    #endregion

    #region 9. Workspace Seeding & Demo Fixtures

    /// <summary>
    /// Seeds an initial workspace dataset (used when running the app for the first time on a fresh database).
    /// </summary>
    public async Task SeedWorkspaceAsync(WorkspaceData data)
    {
        await using var connection = await OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        var users = await GetUserIdsAsync(connection, transaction);
        var branchId = await GetPrimaryBranchIdAsync(connection, transaction);
        var customerIds = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var serviceIds = new Dictionary<string, (long Id, string Unit)>(StringComparer.OrdinalIgnoreCase);
        var orderIds = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        // 1. Seed customers
        foreach (var customer in data.Customers)
        {
            var id = await InsertCustomerAsync(connection, transaction, customer, users["admin"], branchId);
            customerIds.Add(customer.Name, id);
        }

        // 2. Seed services
        foreach (var service in data.Services)
        {
            var id = await InsertServiceAsync(connection, transaction, service);
            serviceIds.Add(service.Name, (id, service.Unit));
        }

        // 3. Seed orders
        foreach (var order in data.Orders)
        {
            var service = serviceIds[order.Service];
            var id = await InsertOrderAsync(connection, transaction, order, customerIds[order.Customer], service.Id, service.Unit, users, branchId: branchId);
            orderIds.Add(order.Tag, id);
        }

        // 4. Seed payments
        foreach (var payment in data.Payments)
        {
            await InsertPaymentAsync(connection, transaction, payment, orderIds[payment.Tag], users["admin"]);
        }

        await transaction.CommitAsync();
    }

    /// <summary>
    /// Populates default system accounts (admin and frontdesk) with initial credentials.
    /// </summary>
    private async Task SeedAccountsAsync(MySqlConnection connection)
    {
        var accounts = new[]
        {
            ("admin", "Jordan Miller", "jordan@laundrytrack.com", "Owner / Admin"),
            ("frontdesk", "Camille Santos", "camille@laundrytrack.com", "Front desk staff")
        };

        foreach (var (username, name, email, role) in accounts)
        {
            var names = name.Split(' ', 2);
            await using var command = new MySqlCommand(
                "INSERT IGNORE INTO users (Name, Email, Password, first_name, last_name, user_name, Role, created_at, updated_at) " +
                "VALUES (@name, @email, @password, @first, @last, @username, @role, @now, @now);",
                connection);
            command.Parameters.AddWithValue("@name", name);
            command.Parameters.AddWithValue("@email", email);
            command.Parameters.AddWithValue("@password", HashPassword("Laundry123!"));
            command.Parameters.AddWithValue("@first", names[0]);
            command.Parameters.AddWithValue("@last", names.Length > 1 ? names[1] : "");
            command.Parameters.AddWithValue("@username", username);
            command.Parameters.AddWithValue("@role", role);
            command.Parameters.AddWithValue("@now", DateTime.Now);
            await command.ExecuteNonQueryAsync();
        }
    }

    /// <summary>
    /// Seeds standard inventory consumable items for laundry operations.
    /// </summary>
    private async Task SeedInventoryItemsAsync(MySqlConnection connection)
    {
        var starterItems = new (string Name, string Category, string Unit, decimal ReorderLevel)[]
        {
            ("Detergent", "Cleaning supplies", "bottle", 10m),
            ("Fabric softener", "Cleaning supplies", "bottle", 10m),
            ("Bleach", "Cleaning supplies", "bottle", 5m),
            ("Stain remover", "Cleaning supplies", "bottle", 5m),
            ("Laundry bags", "Packaging", "piece", 100m),
            ("Packaging bags", "Packaging", "piece", 100m),
            ("Claim tags", "Front desk supplies", "piece", 100m)
        };

        foreach (var item in starterItems)
        {
            await using var command = new MySqlCommand(
                "INSERT IGNORE INTO inventory_items (name, category, unit, quantity, reorder_level, Status, created_at, updated_at) " +
                "VALUES (@name, @category, @unit, 0, @reorder, 'Active', @now, @now);",
                connection);
            command.Parameters.AddWithValue("@name", item.Name);
            command.Parameters.AddWithValue("@category", item.Category);
            command.Parameters.AddWithValue("@unit", item.Unit);
            command.Parameters.AddWithValue("@reorder", item.ReorderLevel);
            command.Parameters.AddWithValue("@now", DateTime.Now);
            await command.ExecuteNonQueryAsync();
        }
    }

    /// <summary>
    /// Seeds starter shop branches only when the branches table has no rows yet.
    /// </summary>
    private async Task SeedBranchesAsync(MySqlConnection connection)
    {
        foreach (var branch in SeedData.CreateInitialBranches())
        {
            await using var command = new MySqlCommand(
                "INSERT IGNORE INTO branches (name, address, phone, manager_name, branch_type, status, latitude, longitude, place_id, created_at, updated_at) " +
                "VALUES (@name, @address, @phone, @manager, @branchType, @status, @lat, @lng, @placeId, @now, @now);",
                connection);
            command.Parameters.AddWithValue("@name", branch.Name);
            command.Parameters.AddWithValue("@address", branch.Address);
            command.Parameters.AddWithValue("@phone", branch.Phone);
            command.Parameters.AddWithValue("@manager", branch.ManagerName);
            command.Parameters.AddWithValue("@branchType", branch.BranchType);
            command.Parameters.AddWithValue("@status", branch.Status);
            command.Parameters.AddWithValue("@lat", (object?)branch.Latitude ?? DBNull.Value);
            command.Parameters.AddWithValue("@lng", (object?)branch.Longitude ?? DBNull.Value);
            command.Parameters.AddWithValue("@placeId", (object?)branch.PlaceId ?? DBNull.Value);
            command.Parameters.AddWithValue("@now", DateTime.Now);
            await command.ExecuteNonQueryAsync();
        }
    }

    #endregion

    #region 10. Private Database Helper Routines

    private async Task<MySqlConnection> OpenConnectionAsync()
    {
        var connection = new MySqlConnection(_connectionString);
        await connection.OpenAsync();
        return connection;
    }

    private static async Task<long?> GetPrimaryBranchIdAsync(MySqlConnection connection, MySqlTransaction transaction)
    {
        await using var command = new MySqlCommand(
            "SELECT MIN(Id) FROM branches WHERE deleted_at IS NULL AND status = 'Active';",
            connection,
            transaction);
        var value = await command.ExecuteScalarAsync();
        return value is null or DBNull ? null : Convert.ToInt64(value);
    }

    private static long RequireBranchId(long? branchId) =>
        branchId ?? throw new InvalidOperationException("Select an active branch before changing branch data.");

    private static async Task<long> InsertCustomerAsync(MySqlConnection connection, MySqlTransaction transaction, Customer customer, long userId, long? branchId)
    {
        await using var command = new MySqlCommand(
            "INSERT INTO customers (first_name, last_name, contact_no, Address, latitude, longitude, unit_number, landmark, place_id, date_of_birth, gender, civil_status, occupation, date_registered, user_id, branch_id, created_at, updated_at) " +
            "VALUES (@first, @last, @phone, @address, @latitude, @longitude, @unitNumber, @landmark, @placeId, @dateOfBirth, @gender, @civilStatus, @occupation, @joined, @userId, @branchId, @now, @now);",
            connection, transaction);
        command.Parameters.AddWithValue("@first", customer.First);
        command.Parameters.AddWithValue("@last", customer.Last);
        command.Parameters.AddWithValue("@phone", customer.Phone);
        command.Parameters.AddWithValue("@address", customer.Address);
        command.Parameters.AddWithValue("@latitude", (object?)customer.Latitude ?? DBNull.Value);
        command.Parameters.AddWithValue("@longitude", (object?)customer.Longitude ?? DBNull.Value);
        command.Parameters.AddWithValue("@unitNumber", customer.UnitNumber);
        command.Parameters.AddWithValue("@landmark", customer.Landmark);
        command.Parameters.AddWithValue("@placeId", (object?)customer.PlaceId ?? DBNull.Value);
        command.Parameters.AddWithValue("@dateOfBirth", (object?)customer.DateOfBirth?.Date ?? DBNull.Value);
        command.Parameters.AddWithValue("@gender", customer.Gender);
        command.Parameters.AddWithValue("@civilStatus", customer.CivilStatus);
        command.Parameters.AddWithValue("@occupation", customer.Occupation);
        command.Parameters.AddWithValue("@joined", customer.Joined.Date);
        command.Parameters.AddWithValue("@userId", userId);
        command.Parameters.AddWithValue("@branchId", (object?)branchId ?? DBNull.Value);
        command.Parameters.AddWithValue("@now", DateTime.Now);
        await command.ExecuteNonQueryAsync();
        return command.LastInsertedId;
    }

    private static async Task<long> InsertServiceAsync(MySqlConnection connection, MySqlTransaction transaction, Service service)
    {
        await using var command = new MySqlCommand(
            "INSERT INTO services (service_name, Unit, Price, load_capacity_kg, Status, description, created_at, updated_at) " +
            "VALUES (@name, @unit, @price, @capacity, @status, @description, @now, @now);",
            connection, transaction);
        command.Parameters.AddWithValue("@name", service.Name);
        command.Parameters.AddWithValue("@unit", service.Unit);
        command.Parameters.AddWithValue("@price", service.Price);
        command.Parameters.AddWithValue("@capacity", service.LoadCapacityKg is null ? DBNull.Value : service.LoadCapacityKg.Value);
        command.Parameters.AddWithValue("@status", service.Status);
        command.Parameters.AddWithValue("@description", service.Description);
        command.Parameters.AddWithValue("@now", DateTime.Now);
        await command.ExecuteNonQueryAsync();
        return command.LastInsertedId;
    }

    private static async Task<long> InsertOrderAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        Order order,
        long customerId,
        long serviceId,
        string unit,
        IReadOnlyDictionary<string, long> users,
        string? defaultUsername = null,
        long? branchId = null)
    {
        var actor = string.IsNullOrWhiteSpace(defaultUsername)
            ? order.StatusHistory.LastOrDefault()?.By ?? "admin"
            : defaultUsername;
        if (!users.TryGetValue(actor, out var userId))
            userId = users["admin"];
        var now = DateTime.Now;

        long orderId;
        await using (var command = new MySqlCommand(
            "INSERT INTO job_orders (claim_tag_no, date_received, total_amount, order_status, date_released, Remarks, customer_id, user_id, branch_id, discount_code, discount_amount, discount_eligibility_verified, created_at, updated_at) " +
            "VALUES (@tag, @received, @total, @status, @released, @remarks, @customerId, @userId, @branchId, @discountCode, @discountAmount, @discountEligibilityVerified, @now, @now);",
            connection, transaction))
        {
            command.Parameters.AddWithValue("@tag", order.Tag);
            command.Parameters.AddWithValue("@received", order.Received);
            command.Parameters.AddWithValue("@total", order.Total);
            command.Parameters.AddWithValue("@status", order.Status);
            command.Parameters.AddWithValue("@released", (object?)order.Released ?? DBNull.Value);
            command.Parameters.AddWithValue("@remarks", order.Notes);
            command.Parameters.AddWithValue("@customerId", customerId);
            command.Parameters.AddWithValue("@userId", userId);
            command.Parameters.AddWithValue("@branchId", (object?)branchId ?? DBNull.Value);
            command.Parameters.AddWithValue("@discountCode", string.IsNullOrWhiteSpace(order.DiscountCode) ? DBNull.Value : order.DiscountCode);
            command.Parameters.AddWithValue("@discountAmount", order.DiscountAmount);
            command.Parameters.AddWithValue("@discountEligibilityVerified", order.DiscountEligibilityVerified);
            command.Parameters.AddWithValue("@now", now);
            await command.ExecuteNonQueryAsync();
            orderId = command.LastInsertedId;
        }

        await using (var detail = new MySqlCommand(
            "INSERT INTO job_order_details (Quantity, weight_kg, unit_price, sub_total, job_order_id, service_id, created_at, updated_at) " +
            "VALUES (@quantity, @weight, @price, @subtotal, @orderId, @serviceId, @now, @now);",
            connection, transaction))
        {
            detail.Parameters.AddWithValue("@quantity", order.Quantity);
            detail.Parameters.AddWithValue("@weight", unit.Equals("kg", StringComparison.OrdinalIgnoreCase) ? order.Quantity : DBNull.Value);
            detail.Parameters.AddWithValue("@price", order.Price);
            detail.Parameters.AddWithValue("@subtotal", order.Subtotal);
            detail.Parameters.AddWithValue("@orderId", orderId);
            detail.Parameters.AddWithValue("@serviceId", serviceId);
            detail.Parameters.AddWithValue("@now", now);
            await detail.ExecuteNonQueryAsync();
        }

        foreach (var status in order.StatusHistory)
        {
            var statusUserId = users.TryGetValue(status.By, out var mappedUserId) ? mappedUserId : userId;
            await using var history = new MySqlCommand(
                "INSERT INTO status_trackings (Status, date_updated, job_order_id, user_id, created_at, updated_at) " +
                "VALUES (@status, @at, @orderId, @userId, @now, @now);",
                connection, transaction);
            history.Parameters.AddWithValue("@status", status.Status);
            history.Parameters.AddWithValue("@at", status.At);
            history.Parameters.AddWithValue("@orderId", orderId);
            history.Parameters.AddWithValue("@userId", statusUserId);
            history.Parameters.AddWithValue("@now", now);
            await history.ExecuteNonQueryAsync();
        }

        return orderId;
    }

    private static async Task InsertPaymentAsync(MySqlConnection connection, MySqlTransaction transaction, Payment payment, long orderId, long userId)
    {
        var now = DateTime.Now;
        long paymentId;

        // 1. Insert into payments table
        await using (var command = new MySqlCommand(
            "INSERT INTO payments (amount_paid, payment_method, payment_date, job_order_id, user_id, created_at, updated_at) " +
            "VALUES (@amount, @method, @date, @orderId, @userId, @now, @now);",
            connection, transaction))
        {
            command.Parameters.AddWithValue("@amount", payment.Amount);
            command.Parameters.AddWithValue("@method", payment.Method);
            command.Parameters.AddWithValue("@date", payment.Date);
            command.Parameters.AddWithValue("@orderId", orderId);
            command.Parameters.AddWithValue("@userId", userId);
            command.Parameters.AddWithValue("@now", now);
            await command.ExecuteNonQueryAsync();
            paymentId = command.LastInsertedId;
        }

        // 2. Upsert daily sales summary
        await using (var summary = new MySqlCommand(
            """
            INSERT INTO daily_sales_summaries (summary_date, total_transactions, total_sales, Remarks, created_at, updated_at)
            VALUES (@date, 1, @amount, 'Daily collection', @now, @now)
            ON DUPLICATE KEY UPDATE total_transactions = total_transactions + 1,
                                    total_sales = total_sales + VALUES(total_sales),
                                    updated_at = VALUES(updated_at);
            """,
            connection, transaction))
        {
            summary.Parameters.AddWithValue("@date", payment.Date.Date);
            summary.Parameters.AddWithValue("@amount", payment.Amount);
            summary.Parameters.AddWithValue("@now", now);
            await summary.ExecuteNonQueryAsync();
        }

        // 3. Insert POS transaction receipt
        await using var getSummaryId = new MySqlCommand("SELECT Id FROM daily_sales_summaries WHERE summary_date = @date;", connection, transaction);
        getSummaryId.Parameters.AddWithValue("@date", payment.Date.Date);
        var summaryId = Convert.ToInt64(await getSummaryId.ExecuteScalarAsync());

        await using var pos = new MySqlCommand(
            "INSERT INTO pos_transactions (receipt_no, total_charges, transaction_date, summary_id, job_order_id, user_id, created_at, updated_at) " +
            "VALUES (@receipt, @amount, @date, @summaryId, @orderId, @userId, @now, @now);",
            connection, transaction);
        pos.Parameters.AddWithValue("@receipt", $"RC-{paymentId:D8}");
        pos.Parameters.AddWithValue("@amount", payment.Amount);
        pos.Parameters.AddWithValue("@date", payment.Date);
        pos.Parameters.AddWithValue("@summaryId", summaryId);
        pos.Parameters.AddWithValue("@orderId", orderId);
        pos.Parameters.AddWithValue("@userId", userId);
        pos.Parameters.AddWithValue("@now", now);
        await pos.ExecuteNonQueryAsync();
    }

    private static async Task<long> GetCustomerIdAsync(MySqlConnection connection, MySqlTransaction transaction, string name)
    {
        var names = name.Split(' ', 2);
        await using var command = new MySqlCommand(
            "SELECT Id FROM customers WHERE first_name = @first AND last_name = @last AND deleted_at IS NULL ORDER BY Id LIMIT 1;",
            connection, transaction);
        command.Parameters.AddWithValue("@first", names[0]);
        command.Parameters.AddWithValue("@last", names.ElementAtOrDefault(1) ?? "");
        return await ReadRequiredIdAsync(command, $"Customer '{name}' was not found.");
    }

    private static async Task<long> GetServiceIdAsync(MySqlConnection connection, MySqlTransaction transaction, string name)
    {
        await using var command = new MySqlCommand(
            "SELECT Id FROM services WHERE service_name = @name AND deleted_at IS NULL LIMIT 1;",
            connection, transaction);
        command.Parameters.AddWithValue("@name", name);
        return await ReadRequiredIdAsync(command, $"Service '{name}' was not found.");
    }

    private static async Task<long> GetOrderIdAsync(MySqlConnection connection, MySqlTransaction transaction, string tag)
    {
        await using var command = new MySqlCommand(
            "SELECT Id FROM job_orders WHERE claim_tag_no = @tag LIMIT 1;",
            connection, transaction);
        command.Parameters.AddWithValue("@tag", tag);
        return await ReadRequiredIdAsync(command, $"Job order '{tag}' was not found.");
    }

    private static async Task<long> GetUserIdAsync(MySqlConnection connection, MySqlTransaction transaction, string username)
    {
        await using var command = new MySqlCommand(
            "SELECT Id FROM users WHERE user_name = @username AND deleted_at IS NULL LIMIT 1;",
            connection, transaction);
        command.Parameters.AddWithValue("@username", username);
        return await ReadRequiredIdAsync(command, $"Staff account '{username}' was not found.");
    }

    private static async Task<Dictionary<string, long>> GetUserIdsAsync(MySqlConnection connection, MySqlTransaction transaction)
    {
        var users = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        await using var command = new MySqlCommand(
            "SELECT Id, user_name, Name FROM users WHERE user_name IS NOT NULL AND deleted_at IS NULL;",
            connection, transaction);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            users[reader.GetString("user_name")] = reader.GetInt64("Id");
            users[reader.GetString("Name")] = reader.GetInt64("Id");
        }
        return users;
    }

    private static async Task<long> ReadRequiredIdAsync(MySqlCommand command, string notFoundMessage)
    {
        var value = await command.ExecuteScalarAsync();
        if (value is null || value is DBNull)
            throw new InvalidOperationException(notFoundMessage);
        return Convert.ToInt64(value);
    }

    private async Task<Dictionary<string, HashSet<string>>> GetExistingColumnsAsync(MySqlConnection connection)
    {
        var tables = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        await using var command = new MySqlCommand(
            "SELECT TABLE_NAME, COLUMN_NAME FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = @database;",
            connection);
        command.Parameters.AddWithValue("@database", _databaseName);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var tableName = reader.GetString("TABLE_NAME");
            var columnName = reader.GetString("COLUMN_NAME");
            if (!tables.TryGetValue(tableName, out var cols))
            {
                cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                tables[tableName] = cols;
            }
            cols.Add(columnName);
        }
        return tables;
    }

    private static async Task<(int Accounts, int Inventory, int Branches)> GetSeedCountsAsync(MySqlConnection connection)
    {
        await using var command = new MySqlCommand(
            "SELECT " +
            "(SELECT COUNT(*) FROM users WHERE user_name IN ('admin', 'frontdesk')), " +
            "(SELECT COUNT(*) FROM inventory_items), " +
            "(SELECT COUNT(*) FROM branches);",
            connection);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return (0, 0, 0);
        return (reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2));
    }

    #endregion

    #region 11. Cryptographic Security & Password Hashing

    /// <summary>
    /// Creates a cryptographically secure, salted PBKDF2-SHA256 password hash.
    /// Format: pbkdf2$iterations$salt$hash
    /// </summary>
    private static string HashPassword(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, PasswordIterations, HashAlgorithmName.SHA256, 32);
        return $"pbkdf2${PasswordIterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    /// <summary>
    /// Verifies a user password against the stored PBKDF2 hash using constant-time comparison to prevent timing attacks.
    /// </summary>
    private static bool VerifyPassword(string password, string storedHash)
    {
        var parts = storedHash.Split('$');
        if (parts.Length != 4 || parts[0] != "pbkdf2" || !int.TryParse(parts[1], out var iterations))
            return false;
        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    #endregion

    #region 12. DDL Database Schema Definitions

    private static readonly string[] Schema =
    {
        """
        CREATE TABLE IF NOT EXISTS users (
            Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, Name LONGTEXT NOT NULL, Email VARCHAR(255) NOT NULL UNIQUE,
            Password LONGTEXT NOT NULL, first_name LONGTEXT NULL, last_name LONGTEXT NULL, user_name VARCHAR(30) NULL UNIQUE,
            Role LONGTEXT NOT NULL, location LONGTEXT NULL, branch_id BIGINT NULL, permission_keys LONGTEXT NULL,
            deleted_at DATETIME(6) NULL, created_at DATETIME(6) NOT NULL, updated_at DATETIME(6) NOT NULL
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
        """,
        """
        CREATE TABLE IF NOT EXISTS branches (
            Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, name VARCHAR(100) NOT NULL UNIQUE,
            address LONGTEXT NOT NULL, phone VARCHAR(40) NOT NULL, manager_name VARCHAR(100) NOT NULL, manager_user_id BIGINT NULL,
            branch_type VARCHAR(30) NOT NULL DEFAULT 'Sub-branch',
            status VARCHAR(20) NOT NULL, latitude DOUBLE NULL, longitude DOUBLE NULL, place_id VARCHAR(255) NULL,
            deleted_at DATETIME(6) NULL, created_at DATETIME(6) NOT NULL, updated_at DATETIME(6) NOT NULL
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
        """,
        """
        CREATE TABLE IF NOT EXISTS customers (
            Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, first_name LONGTEXT NOT NULL, last_name LONGTEXT NOT NULL,
            contact_no LONGTEXT NOT NULL, Address LONGTEXT NOT NULL, date_registered DATE NOT NULL, user_id BIGINT NOT NULL, branch_id BIGINT NULL,
            date_of_birth DATE NULL, gender VARCHAR(40) NOT NULL DEFAULT '', civil_status VARCHAR(40) NOT NULL DEFAULT '', occupation VARCHAR(100) NOT NULL DEFAULT '',
            deleted_at DATETIME(6) NULL, created_at DATETIME(6) NOT NULL, updated_at DATETIME(6) NOT NULL,
            CONSTRAINT FK_customers_users_user_id FOREIGN KEY (user_id) REFERENCES users (Id)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
        """,
        """
        CREATE TABLE IF NOT EXISTS services (
            Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, service_name VARCHAR(40) NOT NULL UNIQUE, Unit LONGTEXT NOT NULL,
            Price DECIMAL(5,2) NOT NULL, load_capacity_kg DECIMAL(5,2) NULL, Status LONGTEXT NOT NULL,
            description LONGTEXT NULL, deleted_at DATETIME(6) NULL, created_at DATETIME(6) NOT NULL, updated_at DATETIME(6) NOT NULL
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
        """,
        """
        CREATE TABLE IF NOT EXISTS inventory_items (
            Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, name VARCHAR(80) NOT NULL,
            category VARCHAR(50) NOT NULL, unit VARCHAR(24) NOT NULL, quantity DECIMAL(10,2) NOT NULL DEFAULT 0,
            reorder_level DECIMAL(10,2) NOT NULL DEFAULT 0, unit_cost DECIMAL(12,2) NOT NULL DEFAULT 0,
            Status VARCHAR(20) NOT NULL, branch_id BIGINT NULL, deleted_at DATETIME(6) NULL,
            created_at DATETIME(6) NOT NULL, updated_at DATETIME(6) NOT NULL,
            UNIQUE KEY UQ_inventory_branch_name (branch_id, name)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
        """,
        """
        CREATE TABLE IF NOT EXISTS inventory_transactions (
            Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, item_id BIGINT NOT NULL,
            movement_type VARCHAR(8) NOT NULL, quantity DECIMAL(10,2) NOT NULL, reason LONGTEXT NOT NULL,
            user_id BIGINT NOT NULL, created_at DATETIME(6) NOT NULL,
            CONSTRAINT FK_inventory_transactions_items FOREIGN KEY (item_id) REFERENCES inventory_items (Id),
            CONSTRAINT FK_inventory_transactions_users FOREIGN KEY (user_id) REFERENCES users (Id)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
        """,
        """
        CREATE TABLE IF NOT EXISTS discounts (
            Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, name VARCHAR(80) NOT NULL,
            code VARCHAR(40) NOT NULL UNIQUE, discount_type VARCHAR(20) NOT NULL,
            discount_value DECIMAL(10,2) NOT NULL, Status VARCHAR(20) NOT NULL,
            minimum_order_amount DECIMAL(10,2) NOT NULL DEFAULT 0, minimum_quantity DECIMAL(10,2) NOT NULL DEFAULT 0,
            first_order_only TINYINT(1) NOT NULL DEFAULT 0, eligible_service VARCHAR(40) NULL,
            starts_at DATE NULL, ends_at DATE NULL, usage_limit INT NULL,
            category VARCHAR(30) NOT NULL DEFAULT 'Promotion', requires_verification TINYINT(1) NOT NULL DEFAULT 0,
            verification_id_type VARCHAR(20) NULL, maximum_discount_amount DECIMAL(10,2) NULL,
            minimum_weight_kg DECIMAL(7,2) NOT NULL DEFAULT 0, uses_per_customer INT NULL,
            excludes_add_ons TINYINT(1) NOT NULL DEFAULT 1, valid_days_mask TINYINT UNSIGNED NOT NULL DEFAULT 0,
            deleted_at DATETIME(6) NULL,
            created_at DATETIME(6) NOT NULL, updated_at DATETIME(6) NOT NULL
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
        """,
        """
        CREATE TABLE IF NOT EXISTS job_orders (
            Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, claim_tag_no VARCHAR(255) NOT NULL UNIQUE, date_received DATETIME(6) NOT NULL,
            total_amount DECIMAL(10,2) NOT NULL, order_status VARCHAR(255) NOT NULL, date_released DATETIME(6) NULL,
            Remarks LONGTEXT NULL, customer_id BIGINT NOT NULL, user_id BIGINT NOT NULL, branch_id BIGINT NULL,
            discount_eligibility_verified TINYINT(1) NOT NULL DEFAULT 0,
            created_at DATETIME(6) NOT NULL,
            updated_at DATETIME(6) NOT NULL,
            CONSTRAINT FK_job_orders_customers_customer_id FOREIGN KEY (customer_id) REFERENCES customers (Id),
            CONSTRAINT FK_job_orders_users_user_id FOREIGN KEY (user_id) REFERENCES users (Id)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
        """,
        """
        CREATE TABLE IF NOT EXISTS job_order_details (
            Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, Quantity DECIMAL(5,2) NOT NULL, weight_kg DECIMAL(7,2) NULL,
            unit_price DECIMAL(5,2) NOT NULL, sub_total DECIMAL(10,2) NOT NULL, job_order_id BIGINT NOT NULL, service_id BIGINT NOT NULL,
            created_at DATETIME(6) NOT NULL, updated_at DATETIME(6) NOT NULL,
            CONSTRAINT FK_job_order_details_job_orders_job_order_id FOREIGN KEY (job_order_id) REFERENCES job_orders (Id),
            CONSTRAINT FK_job_order_details_services_service_id FOREIGN KEY (service_id) REFERENCES services (Id)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
        """,
        """
        CREATE TABLE IF NOT EXISTS status_trackings (
            Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, Status LONGTEXT NOT NULL, date_updated DATETIME(6) NOT NULL,
            job_order_id BIGINT NOT NULL, user_id BIGINT NOT NULL, created_at DATETIME(6) NOT NULL, updated_at DATETIME(6) NOT NULL,
            CONSTRAINT FK_status_trackings_job_orders_job_order_id FOREIGN KEY (job_order_id) REFERENCES job_orders (Id),
            CONSTRAINT FK_status_trackings_users_user_id FOREIGN KEY (user_id) REFERENCES users (Id)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
        """,
        """
        CREATE TABLE IF NOT EXISTS payments (
            Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, amount_paid DECIMAL(10,2) NOT NULL, payment_method LONGTEXT NOT NULL,
            payment_date DATETIME(6) NOT NULL, job_order_id BIGINT NOT NULL, user_id BIGINT NOT NULL,
            deleted_at DATETIME(6) NULL, created_at DATETIME(6) NOT NULL, updated_at DATETIME(6) NOT NULL,
            CONSTRAINT FK_payments_job_orders_job_order_id FOREIGN KEY (job_order_id) REFERENCES job_orders (Id),
            CONSTRAINT FK_payments_users_user_id FOREIGN KEY (user_id) REFERENCES users (Id)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
        """,
        """
        CREATE TABLE IF NOT EXISTS expenses (
            Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, branch_id BIGINT NOT NULL,
            category VARCHAR(40) NOT NULL, description VARCHAR(255) NOT NULL, amount DECIMAL(12,2) NOT NULL,
            expense_date DATE NOT NULL, payee VARCHAR(120) NOT NULL DEFAULT '',
            payment_method VARCHAR(30) NOT NULL, reference VARCHAR(80) NOT NULL DEFAULT '',
            recorded_by VARCHAR(80) NOT NULL, inventory_transaction_id BIGINT NULL, deleted_at DATETIME(6) NULL,
            created_at DATETIME(6) NOT NULL, updated_at DATETIME(6) NOT NULL,
            KEY IX_expenses_branch_date (branch_id, expense_date),
            UNIQUE KEY UQ_expenses_inventory_transaction (inventory_transaction_id),
            CONSTRAINT FK_expenses_branches_branch_id FOREIGN KEY (branch_id) REFERENCES branches (Id)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
        """,
        """
        CREATE TABLE IF NOT EXISTS daily_sales_summaries (
            Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, summary_date DATE NOT NULL UNIQUE, total_transactions INT NOT NULL,
            total_sales DECIMAL(12,2) NOT NULL, Remarks LONGTEXT NULL, created_at DATETIME(6) NOT NULL, updated_at DATETIME(6) NOT NULL
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
        """,
        """
        CREATE TABLE IF NOT EXISTS pos_transactions (
            Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, receipt_no VARCHAR(255) NOT NULL UNIQUE, total_charges DECIMAL(10,2) NOT NULL,
            transaction_date DATETIME(6) NOT NULL, summary_id BIGINT NULL, job_order_id BIGINT NOT NULL, user_id BIGINT NOT NULL,
            deleted_at DATETIME(6) NULL, created_at DATETIME(6) NOT NULL, updated_at DATETIME(6) NOT NULL,
            CONSTRAINT FK_pos_transactions_daily_sales_summaries_summary_id FOREIGN KEY (summary_id) REFERENCES daily_sales_summaries (Id),
            CONSTRAINT FK_pos_transactions_job_orders_job_order_id FOREIGN KEY (job_order_id) REFERENCES job_orders (Id),
            CONSTRAINT FK_pos_transactions_users_user_id FOREIGN KEY (user_id) REFERENCES users (Id)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
        """
    };

    #endregion
}
