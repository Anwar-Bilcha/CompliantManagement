using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Gcmp.Domain;

namespace Gcmp.Application.Administration;

/// <summary>
/// Tamper evidence for audit trails: every record stores the SHA-256 of its own content and of the previous record, so
/// changing, inserting or deleting a record in the middle breaks the chain from that point on.
/// </summary>
public static class AuditChain
{
    public static string Compute(AuditRecord r) => Hash(string.Join('\u001f',
        r.Sequence.ToString(CultureInfo.InvariantCulture), r.TenantId, Stamp(r.OccurredAt), r.UserId?.ToString() ?? "", r.UserName ?? "",
        r.Action, r.EntityType, r.EntityId ?? "", r.Details ?? "", r.IpAddress ?? "", r.PreviousHash ?? ""));

    public static string Compute(PlatformAuditRecord r) => Hash(string.Join('\u001f',
        r.Sequence.ToString(CultureInfo.InvariantCulture), Stamp(r.OccurredAt), r.UserName ?? "", r.Action, r.TenantId ?? "",
        r.Details ?? "", r.IpAddress ?? "", r.PreviousHash ?? ""));

    /// <summary>
    /// Timestamps are stored and hashed in UTC at millisecond precision, which every supported database keeps exactly
    /// (SQLite's DateTimeOffset storage keeps 0.1 ms, PostgreSQL 1 µs).
    /// </summary>
    public static DateTimeOffset Normalize(DateTimeOffset value)
    {
        var utc = value.ToUniversalTime();
        return new DateTimeOffset(utc.Ticks - utc.Ticks % TimeSpan.TicksPerMillisecond, TimeSpan.Zero);
    }

    private static string Stamp(DateTimeOffset value) => Normalize(value).ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>Result of walking a chain from its oldest remaining record.</summary>
    public sealed record Verification(bool Intact, long Checked, long Unchained, long? FirstSequence, long? LastSequence, long? BrokenAtSequence, string? Problem);

    /// <summary>
    /// Walks records in sequence order (feed it in batches). The oldest remaining record anchors the chain, so purging old
    /// records under the retention policy keeps the rest verifiable. The last record must match the chain head, so removing
    /// the newest records is detected too. Records written before the chain existed (sequence 0) are counted, not checked.
    /// </summary>
    public sealed class Verifier
    {
        private long? _first, _last;
        private string? _expectedPrevious;
        private long _count;
        private string? _problem;
        private long? _brokenAt;

        public bool Add(long sequence, string? previous, string? hash, string computed)
        {
            if (_problem is not null) return false;
            if (_first is null) _first = sequence;
            else if (sequence != _last + 1) return Fail(sequence, $"Record {_last + 1} is missing.");
            else if (previous != _expectedPrevious) return Fail(sequence, $"Record {sequence} does not follow record {_last}.");
            if (computed != hash) return Fail(sequence, $"Record {sequence} was changed after it was written.");
            _expectedPrevious = hash;
            _last = sequence;
            _count++;
            return true;
        }

        public Verification Result(long unchained, long headSequence, string? headHash)
        {
            if (_problem is null && headSequence > 0 && (_last != headSequence || _expectedPrevious != headHash))
                Fail(headSequence, _last is null ? "All chained records are missing." : $"Records after {_last} are missing (the chain ends at {headSequence}).");
            return new(_problem is null, _count, unchained, _first, _last, _brokenAt, _problem);
        }

        private bool Fail(long sequence, string problem)
        {
            _problem = problem;
            _brokenAt = sequence;
            return false;
        }
    }
}
