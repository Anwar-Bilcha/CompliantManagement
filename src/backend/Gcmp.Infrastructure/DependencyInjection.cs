using Gcmp.Application.Abstractions;
using Gcmp.Application.Administration;
using Gcmp.Application.Common;
using Gcmp.Application.Complaints;
using Gcmp.Application.ConfigurationEngine;
using Gcmp.Application.Identity;
using Gcmp.Application.Lookups;
using Gcmp.Application.Notifications;
using Gcmp.Application.Platform;
using Gcmp.Application.Reporting;
using Gcmp.Application.Workflow;
using Gcmp.Configuration;
using Gcmp.Configuration.Validation;
using Gcmp.Infrastructure.Background;
using Gcmp.Infrastructure.Export;
using Gcmp.Infrastructure.Notifications;
using Gcmp.Infrastructure.Persistence;
using Gcmp.Infrastructure.Security;
using Gcmp.Infrastructure.Storage;
using Gcmp.SharedKernel;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Gcmp.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddGcmp(this IServiceCollection services, IConfiguration configuration, string contentRoot, bool backgroundWorkers = true)
    {
        // The QuestPDF licence tier is a deployment decision (Pdf:QuestPdfLicense = Community | Professional | Enterprise).
        QuestPDF.Settings.License = Enum.TryParse<QuestPDF.Infrastructure.LicenseType>(configuration["Pdf:QuestPdfLicense"], true, out var license)
            ? license : QuestPDF.Infrastructure.LicenseType.Community;
        ExportService.RegisterBundledFonts(Path.Combine(AppContext.BaseDirectory, "Fonts"));

        services.Configure<PlatformOptions>(configuration.GetSection("Platform"));
        services.PostConfigure<PlatformOptions>(o => o.ConfigurationRoot = Path.GetFullPath(Path.Combine(contentRoot, o.ConfigurationRoot)));
        services.Configure<SeedOptions>(configuration.GetSection("Seed"));
        services.Configure<PlatformAdminBootstrapOptions>(configuration.GetSection("Bootstrap:PlatformAdmin"));
        services.Configure<TenantAdminBootstrapOptions>(configuration.GetSection("Bootstrap:TenantAdmin"));
        services.Configure<JwtOptions>(configuration.GetSection("Jwt"));
        services.Configure<StorageOptions>(configuration.GetSection("Storage"));
        services.PostConfigure<StorageOptions>(o => o.Root = Path.GetFullPath(Path.Combine(contentRoot, o.Root)));
        services.Configure<AppOptions>(configuration.GetSection("App"));

        var dbOptions = configuration.GetSection("Database").Get<DatabaseOptions>() ?? new DatabaseOptions();
        dbOptions.Provider = DatabaseProvider.Normalize(dbOptions.Provider);
        services.AddSingleton(dbOptions);
        services.AddSingleton<DatabaseMigrator>();
        services.AddScoped<MigrateCommand>();

        var configRoot = Path.GetFullPath(Path.Combine(contentRoot, configuration["Platform:ConfigurationRoot"] ?? "configuration"));
        var platform = ConfigurationFileLoader.LoadPlatform(configRoot);
        services.AddSingleton(platform);
        services.AddSingleton<ConfigurationValidator>();

        services.AddMemoryCache();
        services.AddHttpClient();
        services.AddSingleton<IClock, SystemClock>();

        // persistence & tenancy
        services.AddDbContext<PlatformDbContext>(o => DatabaseProvider.Configure(o, dbOptions.Provider,
            ResolveSqlitePath(configuration.GetConnectionString("Platform") ?? throw new InvalidOperationException("ConnectionStrings:Platform is required."), contentRoot),
            DatabaseKind.Platform));
        services.AddScoped<IPlatformDbContext>(sp => sp.GetRequiredService<PlatformDbContext>());
        services.AddScoped<ITenantContext, TenantContext>();
        services.AddSingleton(new ContentRoot(contentRoot));
        services.AddSingleton<TenantConnectionResolver>();
        services.AddScoped<TenantDbContext>();
        services.AddScoped<ITenantDbContext>(sp => sp.GetRequiredService<TenantDbContext>());
        services.AddSingleton<ITenantScopeFactory, TenantScopeFactory>();
        services.AddSingleton<ITenantDatabaseManager, TenantDatabaseManager>();

        // infrastructure services
        services.AddSingleton<IPasswordHasher, PasswordHasherAdapter>();
        services.AddSingleton<ITokenService, TokenService>();
        services.AddSingleton<IFileStorage, LocalFileStorage>();
        services.AddSingleton<IExportService, ExportService>();
        services.AddSingleton<ISecretStore, ConfigurationSecretStore>();
        var keys = services.AddDataProtection().SetApplicationName("gcmp")
            .PersistKeysToFileSystem(new DirectoryInfo(Path.GetFullPath(Path.Combine(contentRoot, configuration["DataProtection:KeysPath"] ?? "data/keys"))));
        // Keys encrypt integration secrets and authenticator keys: protect them at rest in production.
        if (configuration["DataProtection:Certificate:Path"] is { Length: > 0 } certificatePath)
            keys.ProtectKeysWithCertificate(System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12FromFile(
                Path.GetFullPath(Path.Combine(contentRoot, certificatePath)), configuration["DataProtection:Certificate:Password"]));
        else if (configuration["DataProtection:Certificate:Thumbprint"] is { Length: > 0 } thumbprint)
            keys.ProtectKeysWithCertificate(thumbprint);
        else if (configuration.GetValue("DataProtection:UseWindowsDpapi", false) && OperatingSystem.IsWindows())
            keys.ProtectKeysWithDpapi();
        services.AddSingleton<ISecretProtector, DataProtectionSecretProtector>();
        services.AddSingleton<IDataSealer, DataProtectionSealer>();
        services.AddSingleton<IQrCodeRenderer, QrCodeRenderer>();
        services.AddScoped<OneTimeCodeSender>();
        services.AddScoped<MfaService>();
        services.AddScoped<CitizenService>();
        services.AddScoped<Gcmp.Application.Records.RecordsService>();
        services.AddScoped<Gcmp.Application.Documents.DocumentService>();
        services.AddScoped<DeliveryLogService>();
        services.AddSingleton<IDocumentRenderer, DocumentRenderer>();
        services.AddSingleton<IEvidenceWatermarker, EvidenceWatermarker>();
        services.AddHttpClient(HttpSmsGateway.ClientName, c => c.Timeout = TimeSpan.FromSeconds(30));
        services.AddSingleton<SmtpEmailSender>();
        services.AddSingleton<ISmsGateway, AfroMessageGateway>();
        services.AddSingleton<ISmsGateway, TwilioGateway>();
        services.AddSingleton<ISmsGateway, AfricasTalkingGateway>();
        services.AddSingleton<ISmsGateway, GenericHttpGateway>();
        services.AddSingleton<IMessageTransport, MessageTransport>();
        services.AddScoped<IntegrationResolver>();
        services.AddScoped<IntegrationAdminService>();
        services.AddScoped<ChannelDispatcher>();

        // application services
        services.AddScoped<ITenantConfigurationProvider, TenantConfigurationProvider>();
        services.AddScoped<IRoleDirectory, RoleDirectory>();
        services.AddScoped<IUserContextAccessor, UserContextAccessor>();
        services.AddScoped<LabelsFactory>();
        services.AddScoped<AuditService>();
        services.AddScoped<AuthService>();
        services.AddScoped<LookupService>();
        services.AddScoped<OptionValidator>();
        services.AddScoped<FieldValidator>();
        services.AddScoped<NumberGenerator>();
        services.AddScoped<CaseAccessService>();
        services.AddScoped<WorkflowEngine>();
        services.AddScoped<PanelService>();
        services.AddScoped<TaskService>();
        services.AddScoped<NotificationDispatcher>();
        services.AddScoped<IdempotencyService>();
        services.AddScoped<ComplaintFormService>();
        services.AddScoped<ComplaintSubmissionService>();
        services.AddScoped<ComplaintQueryService>();
        services.AddScoped<CaseService>();
        services.AddScoped<EvidenceService>();
        services.AddScoped<PublicTrackingService>();
        services.AddScoped<StagedUploadService>();
        services.AddScoped<SubmissionDraftService>();
        services.AddScoped<EscalationService>();
        services.AddScoped<MetricService>();
        services.AddScoped<DashboardService>();
        services.AddScoped<ReportService>();
        services.AddScoped<ClientConfigurationService>();
        services.AddScoped<InAppNotificationService>();
        services.AddScoped<UserAdminService>();
        services.AddScoped<RoleAdminService>();
        services.AddScoped<AuditQueryService>();
        services.AddScoped<ConfigurationAdminService>();
        services.AddScoped<NotificationTemplateAdminService>();
        services.AddScoped<TenantProvisioningService>();
        services.AddScoped<PlatformTenantService>();
        services.AddScoped<Bootstrapper>();
        services.AddSingleton<DemoDataSeeder>();

        if (backgroundWorkers)
        {
            services.AddHostedService<NotificationDeliveryWorker>();
            services.AddHostedService<SlaMonitorWorker>();
            services.AddHostedService<RetentionWorker>();
            services.AddHostedService<StagingCleanupWorker>();
        }
        return services;
    }

    /// <summary>Relative SQLite paths are resolved against the content root so data does not land in random working directories.</summary>
    public static string ResolveSqlitePath(string connectionString, string contentRoot)
    {
        if (!connectionString.Contains("Data Source=", StringComparison.OrdinalIgnoreCase) || connectionString.Contains(":memory:")) return connectionString;
        try
        {
            var builder = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(connectionString);
            if (!Path.IsPathRooted(builder.DataSource)) builder.DataSource = Path.GetFullPath(Path.Combine(contentRoot, builder.DataSource));
            return builder.ToString();
        }
        catch (ArgumentException)
        {
            return connectionString;
        }
    }
}

public sealed record ContentRoot(string Path);
