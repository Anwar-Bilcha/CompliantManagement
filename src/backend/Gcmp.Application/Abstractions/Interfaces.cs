using Gcmp.Configuration;
using Gcmp.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Gcmp.Application.Abstractions;

/// <summary>The tenant the current request or job operates on. Resolved by middleware; never taken from user input alone.</summary>
public interface ITenantContext
{
    string? TenantId { get; }
    bool HasTenant { get; }
    void Set(string tenantId);
}

public sealed class TenantContext : ITenantContext
{
    public string? TenantId { get; private set; }
    public bool HasTenant => TenantId is not null;

    public void Set(string tenantId)
    {
        if (TenantId is not null && TenantId != tenantId)
            throw new InvalidOperationException("The tenant context cannot be changed once resolved.");
        TenantId = tenantId;
    }
}

/// <summary>Tenant operational data. All queries are automatically restricted to the current tenant.</summary>
public interface ITenantDbContext
{
    DbSet<User> Users { get; }
    DbSet<UserRole> UserRoles { get; }
    DbSet<Role> Roles { get; }
    DbSet<RolePermission> RolePermissions { get; }
    /// <summary>The seeded permission catalog. Not tenant-owned: the same rows serve every tenant in the database.</summary>
    DbSet<Permission> Permissions { get; }
    DbSet<Complainant> Complainants { get; }
    DbSet<Complaint> Complaints { get; }
    DbSet<CaseTask> Tasks { get; }
    DbSet<CaseEvent> CaseEvents { get; }
    DbSet<CaseNote> CaseNotes { get; }
    DbSet<EvidenceItem> Evidence { get; }
    DbSet<EvidenceAccessLog> EvidenceAccessLogs { get; }
    DbSet<ChecklistResponse> ChecklistResponses { get; }
    DbSet<Decision> Decisions { get; }
    DbSet<Appeal> Appeals { get; }
    DbSet<Panel> Panels { get; }
    DbSet<PanelMember> PanelMembers { get; }
    DbSet<NotificationTemplate> NotificationTemplates { get; }
    DbSet<NotificationTemplateVersion> NotificationTemplateVersions { get; }
    DbSet<NotificationMessage> NotificationMessages { get; }
    DbSet<AuditRecord> AuditRecords { get; }
    DbSet<NumberSequence> NumberSequences { get; }
    DbSet<IdempotencyRecord> IdempotencyRecords { get; }
    DbSet<AuditChainHead> AuditChainHeads { get; }
    DbSet<DisposalRequest> DisposalRequests { get; }
    DbSet<IssuedDocument> IssuedDocuments { get; }
    DbSet<OtpChallenge> OtpChallenges { get; }
    DbSet<StagedUpload> StagedUploads { get; }
    DbSet<SubmissionDraft> SubmissionDrafts { get; }
    DbSet<ServiceRating> ServiceRatings { get; }

    Task<int> SaveChangesAsync(CancellationToken ct = default);
    Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken ct = default);
    void ClearChanges();
}

/// <summary>Platform catalog: tenants, configuration versions, platform administrators.</summary>
public interface IPlatformDbContext
{
    DbSet<Tenant> Tenants { get; }
    DbSet<ConfigurationVersion> ConfigurationVersions { get; }
    DbSet<PlatformUser> PlatformUsers { get; }
    DbSet<RefreshToken> RefreshTokens { get; }
    DbSet<PlatformAuditRecord> PlatformAudit { get; }
    DbSet<IntegrationSetting> IntegrationSettings { get; }
    DbSet<PlatformAuditChainHead> PlatformAuditChainHeads { get; }
    Task<int> SaveChangesAsync(CancellationToken ct = default);
}

public interface ICurrentUser
{
    bool IsAuthenticated { get; }
    Guid? UserId { get; }
    string? UserName { get; }
    string? FullName { get; }
    string? TenantId { get; }
    bool IsPlatformAdmin { get; }
    /// <summary>A citizen account signed in on the public portal (no staff access).</summary>
    bool IsCitizen => false;
    string? IpAddress { get; }
}

/// <summary>Language requested by the client (Accept-Language).</summary>
public interface IRequestLanguage
{
    string? Requested { get; }
}

public interface IFileStorage
{
    Task<string> SaveAsync(string tenantId, string area, Stream content, string extension, CancellationToken ct);
    Task<Stream> OpenReadAsync(string path, CancellationToken ct);
    /// <summary>Deletes a stored file (records disposal); missing files are ignored.</summary>
    Task DeleteAsync(string path, CancellationToken ct);
}

/// <summary>A letter or receipt ready to be laid out as PDF.</summary>
public sealed record DocumentRenderModel(
    string Institution, string Title, IReadOnlyList<(string Heading, string Body)> Sections, string? SignatureLabel, string? Footer,
    bool PageNumbers, byte[]? QrPng, string? VerificationText, string IssuedLine, string PrimaryColor, string Language);

public interface IDocumentRenderer
{
    byte[] Render(DocumentRenderModel model);
}

/// <summary>Produces watermarked working copies of evidence (PDF output); originals are never modified.</summary>
public interface IEvidenceWatermarker
{
    bool Supports(string contentType);
    byte[] Watermark(byte[] original, string contentType, string text);
}

public interface IPasswordHasher
{
    string Hash(string password);
    bool Verify(string hash, string password);
}

public sealed record TokenSubject(Guid UserId, string UserName, string FullName, string? TenantId, bool IsPlatformAdmin, bool IsCitizen = false);

public interface ITokenService
{
    (string Token, DateTimeOffset ExpiresAt) CreateAccessToken(TokenSubject subject, int minutes);
    string CreateOpaqueToken();
    string Hash(string token);
    string CreateUploadToken(string tenantId, Guid complaintId, DateTimeOffset expiresAt);
    Guid? ValidateUploadToken(string tenantId, string token, DateTimeOffset now);
    /// <summary>A short-lived signed token for one purpose (e.g. a pending two-step sign-in).</summary>
    string CreatePurposeToken(string purpose, string subject, DateTimeOffset expiresAt);
    /// <summary>Returns the subject of a valid, unexpired token for the purpose, otherwise null.</summary>
    string? ReadPurposeToken(string purpose, string token, DateTimeOffset now);
}

/// <summary>Encrypts small secrets at rest for one purpose (authenticator keys, …).</summary>
public interface IDataSealer
{
    string Seal(string purpose, string plaintext);
    string? Unseal(string purpose, string sealedText);
}

/// <summary>Renders QR codes (authenticator set-up, document verification).</summary>
public interface IQrCodeRenderer
{
    /// <summary>A PNG image of the QR code.</summary>
    byte[] Png(string text, int pixelsPerModule = 8);
}

public sealed record ExportColumn(string Header, string Type = "text");
public sealed record ExportDocument(string Title, string Institution, IReadOnlyList<ExportColumn> Columns, IReadOnlyList<object?[]> Rows,
    IReadOnlyList<(string Label, string Value)> Metadata, string FontFamily);
public sealed record ExportFile(byte[] Content, string ContentType, string FileName);

public interface IExportService
{
    ExportFile Export(ExportDocument document, string format);
}

/// <summary>Delivers an already rendered notification over one channel (SMS, email…).</summary>
public interface INotificationSender
{
    string Channel { get; }
    Task SendAsync(NotificationMessage message, TenantConfiguration configuration, CancellationToken ct);
}

/// <summary>Resolves secret references from secure configuration; secrets never live in tenant JSON.</summary>
public interface ISecretStore
{
    string? Get(string? secretRef);
}

/// <summary>Database lifecycle per tenant (creation/migration) for shared and dedicated deployments.</summary>
public interface ITenantDatabaseManager
{
    Task EnsureDatabaseAsync(string tenantId, CancellationToken ct);
    bool HasConnectionString(string name);
}

/// <summary>Creates DI scopes bound to a specific tenant for background processing.</summary>
public interface ITenantScopeFactory
{
    AsyncServiceScopeWrapper CreateScope(string tenantId);
}

public sealed class AsyncServiceScopeWrapper(IServiceProvider services, IAsyncDisposable scope) : IAsyncDisposable
{
    public IServiceProvider Services { get; } = services;
    public ValueTask DisposeAsync() => scope.DisposeAsync();
}
