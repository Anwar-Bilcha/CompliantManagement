using System.Text;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using System.Threading.RateLimiting;
using Gcmp.Api.Infrastructure;
using Gcmp.Application.Abstractions;
using Gcmp.Configuration.Model;
using Gcmp.Infrastructure;
using Gcmp.Infrastructure.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;
// `Gcmp.Api --migrate`: apply database migrations to the platform and every tenant database, then exit.
var migrateOnly = args.Contains("--migrate", StringComparer.OrdinalIgnoreCase);

builder.Services.AddGcmp(config, builder.Environment.ContentRootPath, backgroundWorkers: config.GetValue("BackgroundWorkers", true));
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddScoped<IRequestLanguage, HttpRequestLanguage>();
builder.Services.Configure<TenancyOptions>(config.GetSection("Tenancy"));
builder.Services.AddExceptionHandler<ProblemExceptionHandler>();
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddControllers().AddJsonOptions(o =>
{
    o.JsonSerializerOptions.Encoder = JavaScriptEncoder.Create(UnicodeRanges.All);
    o.JsonSerializerOptions.DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never;
});

var jwt = config.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
if (!migrateOnly && Encoding.UTF8.GetByteCount(jwt.SigningKey) < 32)
    throw new InvalidOperationException("Jwt:SigningKey must be configured with at least 32 bytes (use user secrets or environment variables).");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.MapInboundClaims = false;
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = jwt.Issuer,
        ValidAudience = jwt.Audience,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
        ValidateIssuerSigningKey = true,
        ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = "name"
    };
});
builder.Services.AddAuthorization(o => o.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

builder.Services.AddRateLimiter(_ => { });
builder.Services.AddOptions<Microsoft.AspNetCore.RateLimiting.RateLimiterOptions>().Configure<PlatformConfiguration>((o, platform) =>
{
    var security = platform.Security.RateLimits;
    // Environment-specific override (e.g. automated tests); production uses the platform security defaults.
    config.GetSection("RateLimitOverrides").Bind(security);
    o.RejectionStatusCode = 429;
    static string Key(HttpContext h) => h.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    o.AddPolicy("public-submit", h => RateLimitPartition.GetFixedWindowLimiter(Key(h), _ => new FixedWindowRateLimiterOptions
        { PermitLimit = security.PublicSubmissionsPerHour, Window = TimeSpan.FromHours(1) }));
    o.AddPolicy("login", h => RateLimitPartition.GetFixedWindowLimiter(Key(h), _ => new FixedWindowRateLimiterOptions
        { PermitLimit = security.LoginAttemptsPerMinute, Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("tracking", h => RateLimitPartition.GetFixedWindowLimiter(Key(h), _ => new FixedWindowRateLimiterOptions
        { PermitLimit = security.TrackingRequestsPerMinute, Window = TimeSpan.FromMinutes(1) }));
    o.OnRejected = async (ctx, ct) =>
    {
        ctx.HttpContext.Response.ContentType = "application/problem+json";
        await ctx.HttpContext.Response.WriteAsJsonAsync(new { type = "about:blank", title = "Too many requests. Please wait a moment and try again.", status = 429, code = "rate.limited" }, ct);
    };
});

var origins = config.GetSection("Cors:Origins").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod().AllowCredentials()
    .WithExposedHeaders("Content-Disposition")));
builder.Services.Configure<ForwardedHeadersOptions>(o => o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto);

var app = builder.Build();

if (migrateOnly)
{
    await using var migrateScope = app.Services.CreateAsyncScope();
    var migrated = await migrateScope.ServiceProvider.GetRequiredService<Gcmp.Infrastructure.Persistence.MigrateCommand>().RunAsync(CancellationToken.None);
    Environment.ExitCode = migrated ? 0 : 1;
    return;
}

await using (var scope = app.Services.CreateAsyncScope())
    await scope.ServiceProvider.GetRequiredService<Bootstrapper>().RunAsync(app.Lifetime.ApplicationStopping);

app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseSecurityHeaders();
if (!app.Environment.IsDevelopment()) app.UseHsts();
if (app.Environment.IsDevelopment()) app.MapOpenApi().AllowAnonymous();

var spa = Path.Combine(app.Environment.ContentRootPath, "wwwroot", "index.html");
if (File.Exists(spa))
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
}
app.UseCors();
app.UseAuthentication();
app.UseMiddleware<TenantResolutionMiddleware>();
app.UseRateLimiter();
app.UseAuthorization();
app.MapControllers();
app.MapGet("/api/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();
if (File.Exists(spa)) app.MapFallbackToFile("index.html").AllowAnonymous();

app.Run();

public partial class Program;
