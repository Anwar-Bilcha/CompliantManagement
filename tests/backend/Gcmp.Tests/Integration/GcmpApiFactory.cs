using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Gcmp.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Gcmp.Tests.Integration;

/// <summary>
/// Boots the real API (Development settings) against temporary databases: SQLite files by default, or SQL Server /
/// PostgreSQL when GCMP_TEST_PROVIDER (SqlServer | PostgreSQL) and GCMP_TEST_CONNECTION (a connection string whose
/// database name is the placeholder {database}) are set. Temporary server databases are dropped afterwards.
/// </summary>
public sealed class GcmpApiFactory : WebApplicationFactory<Program>
{
    public const string Password = "Gcmp!Dev2026";
    private static readonly string Provider = DatabaseProvider.Normalize(Environment.GetEnvironmentVariable("GCMP_TEST_PROVIDER") is { Length: > 0 } p ? p : "Sqlite");
    private static readonly string[] Databases = ["platform", "shared", "demo"];
    private readonly string _id = Guid.NewGuid().ToString("N");
    private readonly string _data;
    private readonly string _environment;
    private readonly bool _bootstrapAdminEnabled;
    private readonly string? _bootstrapAdminUserName;
    private readonly string? _bootstrapAdminFullName;
    private readonly string? _bootstrapAdminEmail;
    private readonly string? _bootstrapAdminPassword;
    private readonly IReadOnlyDictionary<string, string>? _settings;

    public GcmpApiFactory() : this("Development") { }

    internal GcmpApiFactory(string environment, bool bootstrapAdminEnabled = false, string? bootstrapAdminUserName = null,
        string? bootstrapAdminFullName = null, string? bootstrapAdminEmail = null, string? bootstrapAdminPassword = null,
        IReadOnlyDictionary<string, string>? settings = null)
    {
        _data = Path.Combine(Path.GetTempPath(), "gcmp-tests", _id);
        _environment = environment;
        _bootstrapAdminEnabled = bootstrapAdminEnabled;
        _bootstrapAdminUserName = bootstrapAdminUserName;
        _bootstrapAdminFullName = bootstrapAdminFullName;
        _bootstrapAdminEmail = bootstrapAdminEmail;
        _bootstrapAdminPassword = bootstrapAdminPassword;
        _settings = settings;
    }

    private string Connection(string database)
    {
        if (Provider == "Sqlite") return $"Data Source={Path.Combine(_data, database + ".db")}";
        var template = Environment.GetEnvironmentVariable("GCMP_TEST_CONNECTION");
        if (template is null || !template.Contains("{database}"))
            throw new InvalidOperationException("Set GCMP_TEST_CONNECTION to a connection string containing {database}.");
        return template.Replace("{database}", $"gcmp_test_{_id[..12]}_{database}");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Directory.CreateDirectory(_data);
        builder.UseEnvironment(_environment);
        builder.UseContentRoot(Path.Combine(TestPaths.RepositoryRoot, "src", "backend", "Gcmp.Api"));
        builder.UseSetting("Platform:ConfigurationRoot", TestPaths.ConfigurationRoot);
        builder.UseSetting("Database:Provider", Provider);
        builder.UseSetting("ConnectionStrings:Platform", Connection("platform"));
        builder.UseSetting("ConnectionStrings:TenantShared", Connection("shared"));
        builder.UseSetting("ConnectionStrings:DemoMunicipalityDb", Connection("demo"));
        builder.UseSetting("Storage:Root", Path.Combine(_data, "storage"));
        builder.UseSetting("DataProtection:KeysPath", Path.Combine(_data, "keys"));
        builder.UseSetting("BackgroundWorkers", "false");
        builder.UseSetting("Seed:SampleData", "false");
        builder.UseSetting("Jwt:SigningKey", "Integration-test-signing-key-10x-longer");
        builder.UseSetting("Bootstrap:PlatformAdmin:Enabled", _bootstrapAdminEnabled.ToString());
        if (_bootstrapAdminUserName is not null) builder.UseSetting("Bootstrap:PlatformAdmin:UserName", _bootstrapAdminUserName);
        if (_bootstrapAdminFullName is not null) builder.UseSetting("Bootstrap:PlatformAdmin:FullName", _bootstrapAdminFullName);
        if (_bootstrapAdminEmail is not null) builder.UseSetting("Bootstrap:PlatformAdmin:Email", _bootstrapAdminEmail);
        if (_bootstrapAdminPassword is not null) builder.UseSetting("Bootstrap:PlatformAdmin:Password", _bootstrapAdminPassword);
        builder.UseSetting("RateLimitOverrides:LoginAttemptsPerMinute", "1000");
        builder.UseSetting("RateLimitOverrides:PublicSubmissionsPerHour", "1000");
        builder.UseSetting("RateLimitOverrides:TrackingRequestsPerMinute", "1000");
        foreach (var (key, value) in _settings ?? new Dictionary<string, string>()) builder.UseSetting(key, value);
    }

    public HttpClient Client(string tenant, string? token = null, string language = "en")
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-Tenant-Id", tenant);
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(language);
        if (token is not null) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public async Task<HttpClient> LoginAsync(string tenant, string userName, string language = "en")
    {
        var response = await Client(tenant).PostAsJsonAsync("/api/v1/auth/login", new { userName, password = Password });
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        return Client(tenant, json.GetProperty("accessToken").GetString(), language);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (Provider != "Sqlite")
            foreach (var database in Databases)
            {
                using var db = DatabaseContexts.Platform(Provider, Connection(database));
                db.Database.EnsureDeleted();
            }
        try { Directory.Delete(_data, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

public static class HttpJson
{
    public static async Task<JsonElement> JsonAsync(this HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    public static Task<HttpResponseMessage> ActAsync(this HttpClient client, string id, string action, string stage, object values, object? checklist = null) =>
        client.PostAsJsonAsync($"/api/v1/complaints/{id}/actions/{action}", new { expectedStage = stage, values, checklist });
}
