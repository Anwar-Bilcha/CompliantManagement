using Gcmp.Application.Abstractions;
using Gcmp.Domain;
using Gcmp.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;

namespace Gcmp.Tests.Domain;

public class MigrationTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gcmp-tests", "migrations-" + Guid.NewGuid().ToString("N"));
    private readonly DatabaseMigrator _migrator = new(NullLogger<DatabaseMigrator>.Instance);

    public MigrationTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private string Sqlite(string name) => $"Data Source={Path.Combine(_dir, name + ".db")}";

    public static TheoryData<string> Providers => new(DatabaseProvider.Supported);

    /// <summary>Fails when an entity or mapping changed without a migration for every provider (scripts/add-migration.ps1).</summary>
    [Theory, MemberData(nameof(Providers))]
    public void Every_provider_has_migrations_matching_the_model(string provider)
    {
        var connection = provider switch
        {
            "SqlServer" => "Server=localhost;Database=unused",
            "PostgreSQL" => "Host=localhost;Database=unused",
            _ => "Data Source=:memory:"
        };
        using var platform = DatabaseContexts.Platform(provider, connection);
        using var tenant = DatabaseContexts.Tenant(provider, connection);
        Assert.NotEmpty(platform.Database.GetMigrations());
        Assert.NotEmpty(tenant.Database.GetMigrations());
        Assert.False(platform.Database.HasPendingModelChanges(), $"The platform model has changes without a {provider} migration.");
        Assert.False(tenant.Database.HasPendingModelChanges(), $"The tenant model has changes without a {provider} migration.");
    }

    [Fact]
    public async Task A_new_database_is_created_from_the_migrations()
    {
        await using var db = DatabaseContexts.Tenant("Sqlite", Sqlite("fresh"));
        await _migrator.MigrateAsync(db, "test", apply: true, CancellationToken.None);

        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.Equal(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync());
        Assert.Equal(0, await db.Permissions.CountAsync());
    }

    [Fact]
    public async Task Pending_migrations_are_refused_when_they_are_applied_out_of_band()
    {
        await using var db = DatabaseContexts.Platform("Sqlite", Sqlite("not-migrated"));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _migrator.MigrateAsync(db, "platform", apply: false, CancellationToken.None));
        Assert.Contains("--migrate", error.Message);
    }

    [Fact]
    public async Task A_database_created_before_migrations_is_adopted_with_its_data()
    {
        var connection = Sqlite("legacy");
        await CreateLegacyTenantDatabaseAsync(connection);
        // Written with SQL against the old schema: today's model has columns the legacy database does not.
        await using (var legacy = LegacyTenantContext(connection))
            await legacy.Database.ExecuteSqlRawAsync(
                "INSERT INTO \"Users\" (\"Id\", \"TenantId\", \"UserName\", \"FullName\", \"PasswordHash\", \"IsActive\", \"CreatedAt\", \"FailedLoginCount\") " +
                "VALUES ({0}, 'legacy-tenant', 'kept', 'Existing user', '', 1, 0, 0)", Guid.NewGuid().ToString().ToUpperInvariant());

        // The first migration is recorded as applied (running it again would fail on the existing tables); later ones run.
        await using var db = DatabaseContexts.Tenant("Sqlite", connection);
        await _migrator.MigrateAsync(db, "tenant", apply: true, CancellationToken.None);

        Assert.Equal(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync());
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.Equal(["kept"], await db.Users.IgnoreQueryFilters().Select(u => u.UserName).ToListAsync());
    }

    [Fact]
    public async Task A_database_created_before_migrations_with_a_different_schema_is_refused()
    {
        var connection = Sqlite("legacy-mismatch");
        await CreateLegacyTenantDatabaseAsync(connection);
        await using (var legacy = LegacyTenantContext(connection))
            await legacy.Database.ExecuteSqlRawAsync("DROP TABLE \"IdempotencyRecords\"");

        await using var db = DatabaseContexts.Tenant("Sqlite", connection);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _migrator.MigrateAsync(db, "tenant", apply: true, CancellationToken.None));
        Assert.Contains("IdempotencyRecords", error.Message);
        Assert.Empty(await db.Database.GetAppliedMigrationsAsync());
    }

    [Fact]
    public async Task Platform_and_tenant_schemas_can_share_one_database()
    {
        var connection = Sqlite("combined");
        for (var run = 0; run < 2; run++)
        {
            await using var platform = DatabaseContexts.Platform("Sqlite", connection);
            await _migrator.MigrateAsync(platform, "platform", apply: true, CancellationToken.None);
            await using var tenant = DatabaseContexts.Tenant("Sqlite", connection);
            await _migrator.MigrateAsync(tenant, "tenant", apply: true, CancellationToken.None);
        }

        await using var check = DatabaseContexts.Tenant("Sqlite", connection);
        Assert.Empty(await check.Database.GetPendingMigrationsAsync());
        await using var platformCheck = DatabaseContexts.Platform("Sqlite", connection);
        Assert.Empty(await platformCheck.Database.GetPendingMigrationsAsync());
        Assert.Equal(0, await platformCheck.Tenants.CountAsync());
    }

    /// <summary>
    /// How earlier builds created tenant databases: EnsureCreated with the model of that time (the first migration's
    /// schema) and no migrations history table.
    /// </summary>
    private static async Task CreateLegacyTenantDatabaseAsync(string connection)
    {
        await using var db = DatabaseContexts.Tenant("Sqlite", connection);
        await db.GetService<IMigrator>().MigrateAsync(db.Database.GetMigrations().First());
        await db.Database.ExecuteSqlRawAsync($"DROP TABLE \"{DatabaseProvider.HistoryTable(DatabaseKind.Tenant)}\"");
    }

    /// <summary>A context for writing rows into a legacy database.</summary>
    private static TenantDbContext LegacyTenantContext(string connection)
    {
        var tenant = new TenantContext();
        tenant.Set("legacy-tenant");
        return new TenantDbContext(new DbContextOptionsBuilder<TenantDbContext>().UseSqlite(connection).Options, tenant, "Sqlite");
    }
}
