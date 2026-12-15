using System.Data.Common;
using Gcmp.Application.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace Gcmp.Infrastructure.Persistence;

/// <summary>
/// Brings a platform or tenant database to the latest migration, or (when migrations are applied out of band)
/// verifies that it is up to date. Databases created before migrations were introduced are adopted in place.
/// </summary>
public sealed class DatabaseMigrator(ILogger<DatabaseMigrator> logger)
{
    public async Task MigrateAsync(DbContext db, string label, bool apply, CancellationToken ct)
    {
        await AdoptUnversionedDatabaseAsync(db, label, ct);

        var pending = (await db.Database.GetPendingMigrationsAsync(ct)).ToList();
        if (pending.Count == 0) return;
        if (!apply)
            throw new InvalidOperationException(
                $"The {label} database is not up to date: {pending.Count} migration(s) are pending ({string.Join(", ", pending)}). " +
                "Run 'Gcmp.Api --migrate', apply the SQL migration scripts, or set Database:AutoMigrate to true.");

        TenantDatabaseManager.EnsureSqliteDirectory(db.Database.GetConnectionString() ?? "");
        logger.LogInformation("Applying {Count} migration(s) to the {Database} database: {Migrations}", pending.Count, label, string.Join(", ", pending));
        await db.Database.MigrateAsync(ct);
    }

    /// <summary>
    /// Databases created by earlier builds (EnsureCreated) have the schema of the first migration but no history table.
    /// When every table and column of the first migration is present, the first migration is recorded as applied so
    /// later migrations run on top of it. A database whose schema does not match is refused rather than guessed at.
    /// </summary>
    private async Task AdoptUnversionedDatabaseAsync(DbContext db, string label, CancellationToken ct)
    {
        var creator = db.GetService<IRelationalDatabaseCreator>();
        if (!await creator.ExistsAsync(ct)) return;
        var history = db.GetService<IHistoryRepository>();
        if (await history.ExistsAsync(ct)) return;
        if (!await creator.HasTablesAsync(ct)) return;

        var migrations = db.GetService<IMigrationsAssembly>();
        var (firstId, firstType) = migrations.Migrations.OrderBy(m => m.Key, StringComparer.Ordinal).First();
        var migration = migrations.CreateMigration(firstType, db.Database.ProviderName!);
        var model = db.GetService<IModelRuntimeInitializer>().Initialize(migration.TargetModel!, designTime: true);
        var sql = db.GetService<ISqlGenerationHelper>();

        var connection = db.Database.GetDbConnection();
        var opened = connection.State != System.Data.ConnectionState.Open;
        if (opened) await connection.OpenAsync(ct);
        try
        {
            var missing = new List<string>();
            var present = 0;
            foreach (var table in model.GetRelationalModel().Tables)
            {
                var name = sql.DelimitIdentifier(table.Name, table.Schema);
                if (!await SucceedsAsync(connection, $"SELECT 1 FROM {name} WHERE 1 = 0", ct)) { missing.Add(table.Name); continue; }
                present++;
                var columns = string.Join(", ", table.Columns.Select(c => sql.DelimitIdentifier(c.Name)));
                if (!await SucceedsAsync(connection, $"SELECT {columns} FROM {name} WHERE 1 = 0", ct)) missing.Add($"{table.Name} (columns)");
            }
            // None of this schema's tables: a fresh database, or one that holds only the other schema.
            if (present == 0) return;
            if (missing.Count > 0)
                throw new InvalidOperationException(
                    $"The {label} database was created by an earlier build without migrations and its schema does not match migration " +
                    $"{firstId} (missing: {string.Join(", ", missing)}). Back it up and recreate it, or migrate its data manually.");

            await ExecuteAsync(connection, history.GetCreateIfNotExistsScript(), ct);
            await ExecuteAsync(connection, history.GetInsertScript(new HistoryRow(firstId, ProductInfo.GetVersion())), ct);
            logger.LogWarning("The {Database} database had no migration history; its schema matches {Migration}, which was recorded as applied.", label, firstId);
        }
        finally
        {
            if (opened) await connection.CloseAsync();
        }
    }

    // Raw commands keep expected probe failures out of the EF Core command error log.
    private static async Task<bool> SucceedsAsync(DbConnection connection, string commandText, CancellationToken ct)
    {
        try { await ExecuteAsync(connection, commandText, ct); return true; }
        catch (DbException) { return false; }
    }

    private static async Task ExecuteAsync(DbConnection connection, string commandText, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = commandText;
        await command.ExecuteNonQueryAsync(ct);
    }
}

/// <summary>Creates contexts for a given provider and connection string, outside the per-request tenant pipeline.</summary>
public static class DatabaseContexts
{
    public static PlatformDbContext Platform(string provider, string connectionString)
    {
        var builder = new DbContextOptionsBuilder<PlatformDbContext>();
        DatabaseProvider.Configure(builder, provider, connectionString, DatabaseKind.Platform);
        return new PlatformDbContext(builder.Options, new DatabaseOptions { Provider = DatabaseProvider.Normalize(provider) });
    }

    /// <summary>A tenant context without a current tenant: for schema work only (it cannot save tenant records).</summary>
    public static TenantDbContext Tenant(string provider, string connectionString)
    {
        var builder = new DbContextOptionsBuilder<TenantDbContext>();
        DatabaseProvider.Configure(builder, provider, connectionString, DatabaseKind.Tenant);
        return new TenantDbContext(builder.Options, new TenantContext(), DatabaseProvider.Normalize(provider));
    }

    /// <summary>
    /// For the EF Core tools (dotnet ef). Adding migrations and generating scripts needs no server; commands that do
    /// (database update, migrations remove) read the connection string from GCMP_DESIGN_CONNECTION.
    /// </summary>
    public static string DesignTimeConnection(string provider) =>
        Environment.GetEnvironmentVariable("GCMP_DESIGN_CONNECTION") is { Length: > 0 } cs ? cs : DatabaseProvider.Normalize(provider) switch
        {
            "SqlServer" => "Server=localhost;Database=gcmp_design;Integrated Security=true;TrustServerCertificate=true",
            "PostgreSQL" => "Host=localhost;Database=gcmp_design",
            _ => "Data Source=gcmp-design.db"
        };
}
