using System.Linq.Expressions;
using Gcmp.Application.Abstractions;
using Gcmp.Domain;
using Gcmp.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Gcmp.Infrastructure.Persistence;

public sealed class DatabaseOptions
{
    /// <summary>Sqlite | SqlServer | PostgreSQL</summary>
    public string Provider { get; set; } = "Sqlite";

    /// <summary>
    /// Apply pending migrations whenever the application opens a database: at start-up and when a tenant is onboarded.
    /// When false, migrations are applied out of band (<c>Gcmp.Api --migrate</c> or SQL scripts) and the application
    /// refuses to use a database that is not up to date.
    /// </summary>
    public bool AutoMigrate { get; set; } = true;
}

/// <summary>Which of the two schemas a database holds. Each has its own migrations and its own history table.</summary>
public enum DatabaseKind { Platform, Tenant }

public static class DatabaseProvider
{
    public static readonly string[] Supported = ["Sqlite", "SqlServer", "PostgreSQL"];

    /// <summary>Migrations are provider-specific, so each provider has its own migrations assembly.</summary>
    public static string MigrationsAssembly(string provider) => $"Gcmp.Migrations.{Normalize(provider)}";

    /// <summary>Separate history tables let the platform and tenant schemas share one physical database if an operator chooses to.</summary>
    public static string HistoryTable(DatabaseKind kind) => kind == DatabaseKind.Platform ? "__PlatformMigrationsHistory" : "__TenantMigrationsHistory";

    public static void Configure(DbContextOptionsBuilder builder, string provider, string connectionString, DatabaseKind kind)
    {
        var assembly = MigrationsAssembly(provider);
        var history = HistoryTable(kind);
        switch (Normalize(provider))
        {
            case "SqlServer": builder.UseSqlServer(connectionString, o => o.MigrationsAssembly(assembly).MigrationsHistoryTable(history)); break;
            case "PostgreSQL": builder.UseNpgsql(connectionString, o => o.MigrationsAssembly(assembly).MigrationsHistoryTable(history)); break;
            default: builder.UseSqlite(connectionString, o => o.MigrationsAssembly(assembly).MigrationsHistoryTable(history)); break;
        }
    }

    public static string Normalize(string provider) =>
        Supported.FirstOrDefault(p => string.Equals(p, provider, StringComparison.OrdinalIgnoreCase))
        ?? throw new InvalidOperationException($"Database:Provider '{provider}' is not supported. Use one of: {string.Join(", ", Supported)}.");

    public static void ConfigureConventions(ModelConfigurationBuilder builder, string provider)
    {
        // SQLite has no native DateTimeOffset: store UTC ticks so that filtering and ordering stay server-side.
        if (Normalize(provider) == "Sqlite")
            builder.Properties<DateTimeOffset>().HaveConversion<DateTimeOffsetToBinaryConverter>();
    }
}

/// <summary>
/// Tenant operational data. Isolation is enforced here, not in the UI: every tenant-owned entity has a global
/// query filter on TenantId, new records are stamped with the current tenant, and any attempt to modify a
/// record of another tenant aborts the unit of work. Dedicated-database tenants get the same protection.
/// </summary>
public sealed class TenantDbContext : DbContext, ITenantDbContext
{
    private readonly ITenantContext _tenant;
    private readonly TenantConnectionResolver? _resolver;
    private readonly string _provider;

    public TenantDbContext(ITenantContext tenant, TenantConnectionResolver resolver, DatabaseOptions options)
    {
        _tenant = tenant;
        _resolver = resolver;
        _provider = options.Provider;
    }

    /// <summary>For tests and tooling with pre-built options.</summary>
    public TenantDbContext(DbContextOptions<TenantDbContext> options, ITenantContext tenant, string provider) : base(options)
    {
        _tenant = tenant;
        _provider = provider;
    }

    public string CurrentTenantId => _tenant.TenantId ?? "";

    public DbSet<User> Users => Set<User>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<Complainant> Complainants => Set<Complainant>();
    public DbSet<Complaint> Complaints => Set<Complaint>();
    public DbSet<CaseTask> Tasks => Set<CaseTask>();
    public DbSet<CaseEvent> CaseEvents => Set<CaseEvent>();
    public DbSet<CaseNote> CaseNotes => Set<CaseNote>();
    public DbSet<EvidenceItem> Evidence => Set<EvidenceItem>();
    public DbSet<EvidenceAccessLog> EvidenceAccessLogs => Set<EvidenceAccessLog>();
    public DbSet<ChecklistResponse> ChecklistResponses => Set<ChecklistResponse>();
    public DbSet<Decision> Decisions => Set<Decision>();
    public DbSet<Appeal> Appeals => Set<Appeal>();
    public DbSet<Panel> Panels => Set<Panel>();
    public DbSet<PanelMember> PanelMembers => Set<PanelMember>();
    public DbSet<NotificationTemplate> NotificationTemplates => Set<NotificationTemplate>();
    public DbSet<NotificationTemplateVersion> NotificationTemplateVersions => Set<NotificationTemplateVersion>();
    public DbSet<NotificationMessage> NotificationMessages => Set<NotificationMessage>();
    public DbSet<AuditRecord> AuditRecords => Set<AuditRecord>();
    public DbSet<NumberSequence> NumberSequences => Set<NumberSequence>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        if (optionsBuilder.IsConfigured || _resolver is null) return;
        var tenantId = _tenant.TenantId ?? throw new InvalidOperationException("Tenant data accessed without a resolved tenant context.");
        DatabaseProvider.Configure(optionsBuilder, _provider, _resolver.Resolve(tenantId), DatabaseKind.Tenant);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        DatabaseProvider.ConfigureConventions(configurationBuilder, _provider);

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.UserName }).IsUnique();
            e.Property(x => x.UserName).HasMaxLength(100);
            e.HasMany(x => x.Roles).WithOne().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<UserRole>(e => { e.HasIndex(x => new { x.TenantId, x.UserId, x.RoleCode }).IsUnique(); e.Property(x => x.RoleCode).HasMaxLength(100); });
        b.Entity<Permission>(e =>
        {
            e.HasKey(x => x.Code);
            e.Property(x => x.Code).HasMaxLength(100);
            e.Property(x => x.Module).HasMaxLength(100);
            e.Property(x => x.Scope).HasMaxLength(20);
        });
        b.Entity<Role>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            e.Property(x => x.Code).HasMaxLength(100);
            e.Property(x => x.Scope).HasMaxLength(20);
            e.Property(x => x.CreatedBy).HasMaxLength(100);
            e.Property(x => x.ModifiedBy).HasMaxLength(100);
            e.Property(x => x.ConcurrencyStamp).HasMaxLength(64).IsConcurrencyToken();
            e.HasMany(x => x.Permissions).WithOne().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<RolePermission>(e =>
        {
            e.HasIndex(x => new { x.RoleId, x.PermissionCode }).IsUnique();
            e.Property(x => x.PermissionCode).HasMaxLength(100);
            e.HasOne<Permission>().WithMany().HasForeignKey(x => x.PermissionCode).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Complaint>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.ReferenceNumber }).IsUnique();
            e.Property(x => x.ReferenceNumber).HasMaxLength(100);
            e.Property(x => x.StatusCode).HasMaxLength(100);
            e.HasIndex(x => new { x.TenantId, x.StatusCode });
            e.HasIndex(x => new { x.TenantId, x.SubmittedAt });
            e.HasIndex(x => new { x.TenantId, x.AssignedUserId });
            e.Property(x => x.ConcurrencyStamp).IsConcurrencyToken();
            e.HasOne(x => x.Complainant).WithMany().HasForeignKey(x => x.ComplainantId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<CaseTask>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.State, x.AssignedUserId });
            e.HasIndex(x => new { x.TenantId, x.State, x.AssignedRoleCode });
            e.Property(x => x.AssignedRoleCode).HasMaxLength(100);
            e.HasIndex(x => x.ComplaintId);
            e.HasOne(x => x.Complaint).WithMany().HasForeignKey(x => x.ComplaintId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<CaseEvent>(e => { e.HasIndex(x => new { x.ComplaintId, x.OccurredAt }); });
        b.Entity<CaseNote>(e => { e.HasIndex(x => x.ComplaintId); });
        b.Entity<EvidenceItem>().HasIndex(x => x.ComplaintId);
        b.Entity<EvidenceAccessLog>().HasIndex(x => x.EvidenceId);
        b.Entity<ChecklistResponse>().HasIndex(x => x.ComplaintId);
        b.Entity<Decision>(e => { e.HasIndex(x => x.ComplaintId); e.HasIndex(x => new { x.TenantId, x.Number }).IsUnique(); e.Property(x => x.Number).HasMaxLength(100); });
        b.Entity<Appeal>(e => { e.HasIndex(x => x.ComplaintId); });
        b.Entity<Panel>(e =>
        {
            e.HasIndex(x => x.ComplaintId);
            e.HasMany(x => x.Members).WithOne().HasForeignKey(x => x.PanelId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<PanelMember>(e => { e.HasIndex(x => new { x.PanelId, x.UserId }).IsUnique(); });
        b.Entity<NotificationTemplate>(e => { e.HasIndex(x => new { x.TenantId, x.EventCode, x.Channel }); e.Property(x => x.EventCode).HasMaxLength(100); e.Property(x => x.Channel).HasMaxLength(50); });
        b.Entity<NotificationTemplateVersion>(e => { e.HasIndex(x => new { x.TemplateId, x.Version }).IsUnique(); });
        b.Entity<NotificationMessage>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.RecipientUserId, x.ReadAt });
            e.HasIndex(x => new { x.Status, x.NextAttemptAt });
            e.Property(x => x.Provider).HasMaxLength(40);
            e.Property(x => x.ProviderMessageId).HasMaxLength(200);
        });
        b.Entity<AuditRecord>(e => { e.HasIndex(x => new { x.TenantId, x.OccurredAt }); });
        b.Entity<NumberSequence>(e => { e.HasIndex(x => new { x.TenantId, x.Key }).IsUnique(); e.Property(x => x.Key).HasMaxLength(200); e.Property(x => x.ConcurrencyStamp).IsConcurrencyToken(); });
        b.Entity<IdempotencyRecord>(e => { e.HasIndex(x => new { x.TenantId, x.Key, x.Operation }).IsUnique(); e.Property(x => x.Key).HasMaxLength(100); e.Property(x => x.Operation).HasMaxLength(200); });

        foreach (var entity in b.Model.GetEntityTypes().Where(t => typeof(ITenantOwned).IsAssignableFrom(t.ClrType)))
        {
            b.Entity(entity.ClrType).Property(nameof(ITenantOwned.TenantId)).HasMaxLength(64).IsRequired();
            var method = typeof(TenantDbContext).GetMethod(nameof(ApplyTenantFilter), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .MakeGenericMethod(entity.ClrType);
            method.Invoke(this, [b]);
        }
    }

    private void ApplyTenantFilter<T>(ModelBuilder b) where T : class, ITenantOwned
    {
        Expression<Func<T, bool>> filter = e => e.TenantId == CurrentTenantId;
        b.Entity<T>().HasQueryFilter(filter);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        EnforceTenant();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        EnforceTenant();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void EnforceTenant()
    {
        var tenantId = _tenant.TenantId ?? throw new InvalidOperationException("No tenant context.");
        foreach (var entry in ChangeTracker.Entries<ITenantOwned>())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    if (string.IsNullOrEmpty(entry.Entity.TenantId)) entry.Entity.TenantId = tenantId;
                    else if (entry.Entity.TenantId != tenantId) throw new InvalidOperationException("Cross-tenant write blocked.");
                    break;
                case EntityState.Modified or EntityState.Deleted:
                    var original = (string?)entry.OriginalValues[nameof(ITenantOwned.TenantId)];
                    if (original != tenantId || entry.Entity.TenantId != tenantId) throw new InvalidOperationException("Cross-tenant write blocked.");
                    break;
            }
        }
    }

    public Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken ct = default) => Database.BeginTransactionAsync(ct);
    public void ClearChanges() => ChangeTracker.Clear();
    Task<int> ITenantDbContext.SaveChangesAsync(CancellationToken ct) => SaveChangesAsync(ct);
}

/// <summary>Platform catalog database: tenants, configuration versions, platform administrators, refresh tokens.</summary>
public sealed class PlatformDbContext(DbContextOptions<PlatformDbContext> options, DatabaseOptions db) : DbContext(options), IPlatformDbContext
{
    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<ConfigurationVersion> ConfigurationVersions => Set<ConfigurationVersion>();
    public DbSet<PlatformUser> PlatformUsers => Set<PlatformUser>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<PlatformAuditRecord> PlatformAudit => Set<PlatformAuditRecord>();
    public DbSet<IntegrationSetting> IntegrationSettings => Set<IntegrationSetting>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        DatabaseProvider.ConfigureConventions(configurationBuilder, db.Provider);

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Tenant>(e => { e.HasKey(x => x.Id); e.Property(x => x.Id).HasMaxLength(64); });
        b.Entity<ConfigurationVersion>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.VersionNumber }).IsUnique();
        });
        b.Entity<PlatformUser>(e => { e.HasIndex(x => x.UserName).IsUnique(); e.Property(x => x.UserName).HasMaxLength(100); });
        b.Entity<RefreshToken>(e => { e.HasIndex(x => x.TokenHash).IsUnique(); e.Property(x => x.TokenHash).HasMaxLength(128); });
        b.Entity<ConfigurationVersion>().Property(x => x.TenantId).HasMaxLength(64);
        b.Entity<IntegrationSetting>(e =>
        {
            e.HasIndex(x => new { x.Scope, x.Channel }).IsUnique();
            e.Property(x => x.Scope).HasMaxLength(64);
            e.Property(x => x.Channel).HasMaxLength(16);
            e.Property(x => x.Provider).HasMaxLength(40);
            e.Property(x => x.UpdatedBy).HasMaxLength(100);
            e.Property(x => x.LastTestMessage).HasMaxLength(1000);
        });
    }

    Task<int> IPlatformDbContext.SaveChangesAsync(CancellationToken ct) => SaveChangesAsync(ct);
}
