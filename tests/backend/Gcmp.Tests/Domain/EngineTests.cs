using System.Text.Json;
using Gcmp.Application.Complaints;
using Gcmp.Application.Notifications;
using Gcmp.Application.Workflow;
using Gcmp.Configuration;
using Gcmp.Configuration.Model;
using Gcmp.Configuration.Rules;
using Gcmp.Domain;
using Gcmp.SharedKernel;

namespace Gcmp.Tests.Domain;

public class RuleEngineTests
{
    private static RuleCondition Parse(string json) => JsonSerializer.Deserialize<RuleCondition>(json, JsonDefaults.Options)!;

    [Theory]
    [InlineData("""{ "field": "a", "op": "eq", "value": true }""", true)]
    [InlineData("""{ "field": "b", "op": "in", "value": ["x", "y"] }""", true)]
    [InlineData("""{ "field": "n", "op": "gte", "value": 5 }""", true)]
    [InlineData("""{ "field": "n", "op": "lt", "value": 5 }""", false)]
    [InlineData("""{ "field": "missing", "op": "notExists" }""", true)]
    [InlineData("""{ "all": [ { "field": "a", "op": "eq", "value": true }, { "not": { "field": "b", "op": "eq", "value": "y" } } ] }""", true)]
    [InlineData("""{ "any": [ { "field": "a", "op": "eq", "value": false }, { "field": "tags", "op": "contains", "value": "urgent" } ] }""", true)]
    public void Evaluates_conditions(string json, bool expected)
    {
        var facts = new Dictionary<string, object?> { ["a"] = true, ["b"] = "x", ["n"] = 7, ["tags"] = new[] { "urgent" } };
        Assert.Equal(expected, RuleEngine.Evaluate(Parse(json), k => facts.GetValueOrDefault(k)));
    }

    [Fact]
    public void Rejects_ambiguous_shapes()
    {
        var errors = RuleEngine.Validate(Parse("""{ "field": "a", "op": "eq", "value": 1, "all": [] }"""), _ => true).ToList();
        Assert.NotEmpty(errors);
    }
}

public class SlaCalculatorTests
{
    private static readonly TenantConfiguration Harari = TenantConfigurationFactory.Build(
        ConfigurationFileLoader.LoadPackage(TestPaths.TenantDirectory("harari-ag")), Guid.Empty, 0).Configuration;

    [Fact]
    public void Working_days_skip_weekends_and_holidays()
    {
        // Thursday 2026-09-10 + 1 working day: Friday 11 Sept is Ethiopian New Year (holiday) → Monday 14 Sept.
        var due = SlaCalculator.AddWorkingDays(new DateOnly(2026, 9, 10), 1, Harari.Calendars);
        Assert.Equal(new DateOnly(2026, 9, 14), due);
    }

    [Fact]
    public void Urgent_priority_shortens_the_deadline()
    {
        var start = new DateTimeOffset(2026, 3, 2, 6, 0, 0, TimeSpan.Zero);
        var normal = SlaCalculator.Compute(Harari, "investigation", "normal", start)!;
        var urgent = SlaCalculator.Compute(Harari, "investigation", "urgent", start)!;
        Assert.True(urgent.DueAt < normal.DueAt);
        Assert.True(normal.WarnAt < normal.DueAt);
    }
}

public class EthiopianCalendarTests
{
    [Theory]
    [InlineData(2024, 9, 11, 2017, 1, 1)]
    [InlineData(2026, 12, 13, 2019, 4, 4)]
    [InlineData(2023, 9, 12, 2016, 1, 1)]
    public void Converts_gregorian_to_ethiopian(int gy, int gm, int gd, int ey, int em, int ed)
    {
        Assert.Equal((ey, em, ed), EthiopianCalendar.FromGregorian(new DateOnly(gy, gm, gd)));
        Assert.Equal(new DateOnly(gy, gm, gd), EthiopianCalendar.ToGregorian(ey, em, ed));
    }
}

public class PanelOutcomeTests
{
    private static readonly PanelRulesDef Rules = new() { TieBreaker = "chair" };

    private static PanelMember M(PanelRole role, string? vote, ConflictStatus conflict = ConflictStatus.Cleared) =>
        new() { Role = role, VoteOption = vote, Conflict = conflict };

    [Fact]
    public void Simple_majority_wins()
    {
        var outcome = PanelService.ComputeOutcome([M(PanelRole.Chair, "uphold"), M(PanelRole.Member, "uphold"), M(PanelRole.Member, "dismiss")], Rules, "simple");
        Assert.Equal("uphold", outcome);
    }

    [Fact]
    public void Outcome_waits_for_all_eligible_votes()
    {
        Assert.Null(PanelService.ComputeOutcome([M(PanelRole.Chair, "uphold"), M(PanelRole.Member, null)], Rules, "simple"));
    }

    [Fact]
    public void Conflicted_members_are_excluded_and_chair_breaks_ties()
    {
        var outcome = PanelService.ComputeOutcome(
            [M(PanelRole.Chair, "remand"), M(PanelRole.Member, "uphold"), M(PanelRole.Member, null, ConflictStatus.Conflict)], Rules, "simple");
        Assert.Equal("remand", outcome);
    }

    [Fact]
    public void Unanimity_rule_without_tiebreak_yields_no_majority()
    {
        var outcome = PanelService.ComputeOutcome([M(PanelRole.Chair, "uphold"), M(PanelRole.Member, "uphold"), M(PanelRole.Member, "dismiss")],
            new PanelRulesDef { TieBreaker = "none" }, "unanimous");
        Assert.Equal(PanelService.NoMajority, outcome);
    }
}

public class NotificationRenderingTests
{
    [Fact]
    public void Renders_placeholders_and_blanks_unknown_ones()
    {
        var text = TemplateRenderer.Render("Ref {ReferenceNumber} {Unknown}.", new Dictionary<string, string?> { ["ReferenceNumber"] = "HRAG-1" });
        Assert.Equal("Ref HRAG-1 .", text);
    }

    [Fact]
    public void Ethiopic_sms_uses_ucs2_segments()
    {
        var m = SmsCalculator.Measure(new string('ሀ', 71), new SmsLimits());
        Assert.Equal("UCS-2", m.Encoding);
        Assert.Equal(2, m.Segments);
        Assert.Equal("GSM-7", SmsCalculator.Measure("Hello", new SmsLimits()).Encoding);
    }

    [Fact]
    public void Email_layout_encodes_user_text()
    {
        var html = EmailLayout.Render("S", "<b>bold</b>\nline", new EmailBranding("Inst", "#123456", null, null), "en");
        Assert.Contains("&lt;b&gt;bold&lt;/b&gt;<br>line", html);
        Assert.DoesNotContain("<b>bold", html);
    }
}

public class EvidenceValidationTests
{
    [Fact]
    public void Content_signature_must_match_extension()
    {
        var pdf = new AllowedFileType { Extension = ".pdf", Signatures = ["25504446"] };
        var mp4 = new AllowedFileType { Extension = ".mp4", Signatures = ["@4:66747970"] };
        Assert.True(EvidenceService.MatchesSignature("%PDF-1.7"u8.ToArray(), pdf));
        Assert.False(EvidenceService.MatchesSignature("MZ\x90\0"u8.ToArray(), pdf));
        Assert.True(EvidenceService.MatchesSignature([0, 0, 0, 0x18, 0x66, 0x74, 0x79, 0x70], mp4));
    }

    [Theory]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("C:\\temp\\report.pdf", "report.pdf")]
    [InlineData("", "file")]
    public void File_names_are_sanitised(string input, string expected) => Assert.Equal(expected, EvidenceService.SafeFileName(input));

    [Fact]
    public void Tracking_codes_are_hashed_per_tenant_and_reference()
    {
        var a = ComplaintSubmissionService.HashTrackingCode("t1", "REF-1", "abcd-efgh");
        Assert.Equal(a, ComplaintSubmissionService.HashTrackingCode("t1", "REF-1", "ABCD-EFGH"));
        Assert.NotEqual(a, ComplaintSubmissionService.HashTrackingCode("t2", "REF-1", "ABCD-EFGH"));
    }
}
