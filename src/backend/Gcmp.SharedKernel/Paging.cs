namespace Gcmp.SharedKernel;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}

public sealed record SortSpec(string Field, bool Descending);

/// <summary>Common listing parameters: search, multi-column sort and server-side paging.</summary>
public class ListQuery
{
    public string? Search { get; set; }
    public string? Sort { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; }

    /// <summary>Parses "field:asc,other:desc" keeping only whitelisted fields.</summary>
    public IReadOnlyList<SortSpec> ParseSort(IReadOnlyCollection<string> allowedFields)
    {
        if (string.IsNullOrWhiteSpace(Sort)) return [];
        var result = new List<SortSpec>();
        foreach (var part in Sort.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var bits = part.Split(':', 2, StringSplitOptions.TrimEntries);
            var field = allowedFields.FirstOrDefault(f => string.Equals(f, bits[0], StringComparison.OrdinalIgnoreCase));
            if (field is null || result.Any(r => r.Field == field)) continue;
            var desc = bits.Length > 1 && bits[1].Equals("desc", StringComparison.OrdinalIgnoreCase);
            result.Add(new SortSpec(field, desc));
        }
        return result;
    }

    public (int Page, int PageSize) Normalize(int defaultPageSize, int maxPageSize)
    {
        var size = PageSize <= 0 ? defaultPageSize : Math.Min(PageSize, maxPageSize);
        var page = Page <= 0 ? 1 : Page;
        return (page, size);
    }
}
