using Gcmp.Application.Administration;
using Gcmp.Application.Identity;
using Gcmp.Domain;
using Gcmp.Infrastructure.Export;
using Gcmp.Infrastructure.Security;
using QuestPDF.Fluent;

namespace Gcmp.Tests.Domain;

public class SecurityUnitTests
{
    // RFC 6238 test secret "12345678901234567890" (ASCII), Base32-encoded.
    private const string RfcSecret = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";

    [Theory]
    [InlineData(59L, "287082")]
    [InlineData(1111111109L, "081804")]
    [InlineData(1234567890L, "005924")]
    [InlineData(2000000000L, "279037")]
    public void Totp_matches_the_rfc_6238_test_vectors(long unixTime, string expected) =>
        Assert.Equal(expected, Totp.Code(RfcSecret, Totp.Step(DateTimeOffset.FromUnixTimeSeconds(unixTime))));

    [Fact]
    public void Totp_accepts_neighbouring_steps_once_and_rejects_replays()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var step = Totp.Step(now);
        Assert.Equal(step - 1, Totp.Verify(RfcSecret, Totp.Code(RfcSecret, step - 1), now, null));
        Assert.Null(Totp.Verify(RfcSecret, Totp.Code(RfcSecret, step - 1), now, lastUsedStep: step - 1));
        Assert.Null(Totp.Verify(RfcSecret, Totp.Code(RfcSecret, step - 2), now, null));
        Assert.Null(Totp.Verify(RfcSecret, "12345", now, null));
        Assert.Contains("secret=" + RfcSecret, Totp.Uri("Harari AG", "investigator2", RfcSecret));
    }

    [Fact]
    public void Audit_chain_detects_changed_missing_and_truncated_records()
    {
        var records = Enumerable.Range(0, 5).Select(i => new AuditRecord
        {
            TenantId = "t", OccurredAt = DateTimeOffset.UnixEpoch.AddMinutes(i), Action = $"a{i}", EntityType = "X", UserName = "u"
        }).ToList();
        string previous = "";
        long seq = 0;
        foreach (var r in records)
        {
            (r.Sequence, r.PreviousHash) = (++seq, previous);
            r.Hash = AuditChain.Compute(r);
            previous = r.Hash;
        }
        AuditChain.Verification Check(IEnumerable<AuditRecord> rows, long headSeq, string headHash)
        {
            var v = new AuditChain.Verifier();
            foreach (var r in rows) if (!v.Add(r.Sequence, r.PreviousHash, r.Hash, AuditChain.Compute(r))) break;
            return v.Result(0, headSeq, headHash);
        }

        Assert.True(Check(records, 5, previous).Intact);
        Assert.True(Check(records.Skip(2), 5, previous).Intact); // purged oldest records keep the rest verifiable

        records[2].Details = "edited";
        Assert.Equal(3, Check(records, 5, previous).BrokenAtSequence);
        records[2].Details = null;

        Assert.False(Check(records.Where(r => r.Sequence != 3), 5, previous).Intact);
        Assert.False(Check(records.Take(4), 5, previous).Intact); // newest record removed
    }

    [Fact]
    public void Watermarked_copies_keep_pdf_pages_and_wrap_images()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var pdf = Document.Create(d =>
        {
            d.Page(p => p.Content().Text("First page"));
            d.Page(p => p.Content().Text("Second page"));
        }).GeneratePdf();
        var watermarker = new EvidenceWatermarker();

        var copy = watermarker.Watermark(pdf, "application/pdf", "HRAG-2026-AD-00001 · መሮን አለሙ · 2026-12-16 10:00");
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(copy[..4]));
        Assert.NotEqual(pdf, copy);
        // Both original pages are kept: merging the copy with itself gives four pages' worth of page objects.
        Assert.Equal(2, PageCount(copy));

        var png = new QrCodeRenderer().Png("https://example.org", 4);
        var imageCopy = watermarker.Watermark(png, "image/png", "ሀ-0001 · መሮን · 2026-12-16");
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(imageCopy[..4]));

        Assert.False(watermarker.Supports("video/mp4"));
    }

    /// <summary>Counts page objects in an uncompressed page tree ("/Type /Page" not followed by "s").</summary>
    private static int PageCount(byte[] pdf) =>
        System.Text.RegularExpressions.Regex.Matches(System.Text.Encoding.Latin1.GetString(pdf), @"/Type\s*/Page(?![s\w])").Count;
}
