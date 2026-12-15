using System.Text.RegularExpressions;
using Gcmp.Application.Abstractions;
using Microsoft.Extensions.Options;

namespace Gcmp.Infrastructure.Storage;

public sealed class StorageOptions
{
    public string Root { get; set; } = "data/storage";
}

/// <summary>
/// Tenant-namespaced local file storage. Originals are written once and marked read-only (immutable);
/// paths are generated server-side and confined to the storage root.
/// </summary>
public sealed partial class LocalFileStorage(IOptions<StorageOptions> options) : IFileStorage
{
    [GeneratedRegex("^[a-z0-9-]{1,64}$")]
    private static partial Regex SafeSegment();

    private string Root => Path.GetFullPath(options.Value.Root);

    public async Task<string> SaveAsync(string tenantId, string area, Stream content, string extension, CancellationToken ct)
    {
        if (!SafeSegment().IsMatch(tenantId) || !SafeSegment().IsMatch(area)) throw new ArgumentException("Invalid storage namespace.");
        if (!Regex.IsMatch(extension, "^\\.[a-z0-9]{1,8}$")) throw new ArgumentException("Invalid extension.");
        var now = DateTime.UtcNow;
        var relative = Path.Combine(tenantId, area, now.ToString("yyyy"), now.ToString("MM"), $"{Guid.NewGuid():N}{extension}");
        var full = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await using (var file = new FileStream(full, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            await content.CopyToAsync(file, ct);
        File.SetAttributes(full, FileAttributes.ReadOnly);
        return relative.Replace('\\', '/');
    }

    public Task<Stream> OpenReadAsync(string path, CancellationToken ct)
    {
        var full = Path.GetFullPath(Path.Combine(Root, path));
        if (!full.StartsWith(Root, StringComparison.OrdinalIgnoreCase)) throw new UnauthorizedAccessException("Invalid storage path.");
        return Task.FromResult<Stream>(new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read));
    }

    public Task DeleteAsync(string path, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(path)) return Task.CompletedTask;
        var full = Path.GetFullPath(Path.Combine(Root, path));
        if (!full.StartsWith(Root, StringComparison.OrdinalIgnoreCase)) throw new UnauthorizedAccessException("Invalid storage path.");
        if (File.Exists(full))
        {
            File.SetAttributes(full, FileAttributes.Normal);
            File.Delete(full);
        }
        return Task.CompletedTask;
    }
}
