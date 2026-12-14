using System.Text.Json;
using Gcmp.Application.Abstractions;
using Gcmp.Application.Administration;
using Gcmp.Application.Common;
using Gcmp.Application.Identity;
using Gcmp.Configuration.Model;
using Gcmp.Domain;
using Gcmp.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Gcmp.Application.Workflow;

public sealed record ConflictRequest(bool HasConflict, string? Statement);
public sealed record VoteRequest(string Option, string? Opinion);

/// <summary>
/// Review panels: conflict-of-interest declarations, independent votes (immutable once cast),
/// configurable majority rules, tie-breaking and dissenting opinions.
/// </summary>
public sealed class PanelService(ITenantDbContext db, IUserContextAccessor users, CaseAccessService access, AuditService audit, IClock clock)
{
    public const string NoMajority = "no-majority";

    public async Task<Guid> DeclareConflictAsync(Guid panelId, ConflictRequest request, CancellationToken ct)
    {
        var (u, panel, member) = await LoadAsync(panelId, ct);
        if (member.Conflict != ConflictStatus.Pending)
            throw new BusinessRuleException("panel.alreadyDeclared", "You have already made your declaration.");
        var statement = request.Statement is null ? null : FieldValidator.Sanitize(request.Statement, multiline: true);
        if (request.HasConflict && string.IsNullOrWhiteSpace(statement))
            throw new ValidationFailedException([new FieldError("statement", "required", "Describe the conflict of interest.")]);
        if (statement is { Length: > 2000 })
            throw new ValidationFailedException([new FieldError("statement", "maxLength", "Enter no more than 2000 characters.")]);

        var now = clock.UtcNow;
        member.Conflict = request.HasConflict ? ConflictStatus.Conflict : ConflictStatus.Cleared;
        member.ConflictStatement = statement;
        member.DeclaredAt = now;
        if (request.HasConflict) await CompleteVoteTaskAsync(panel.ComplaintId, u.UserId, cancel: true, ct);
        AddEvent(panel.ComplaintId, u, request.HasConflict ? "panel.conflict-declared" : "panel.no-conflict", request.HasConflict ? statement : null);
        await TryConcludeAsync(panel, u.Config.AppealRules.Panels, ct);
        audit.Record("panel.conflict", "Panel", panel.Id.ToString(), new { request.HasConflict });
        await db.SaveChangesAsync(ct);
        return panel.ComplaintId;
    }

    public async Task<Guid> VoteAsync(Guid panelId, VoteRequest request, CancellationToken ct)
    {
        var (u, panel, member) = await LoadAsync(panelId, ct);
        var rules = u.Config.AppealRules.Panels;
        if (member.Conflict == ConflictStatus.Conflict)
            throw new BusinessRuleException("panel.conflicted", "Members with a declared conflict of interest cannot vote.");
        if (member.Conflict == ConflictStatus.Pending)
        {
            if (rules.RequireConflictOfInterestDeclaration)
                throw new BusinessRuleException("panel.declarationRequired", "Declare whether you have a conflict of interest before voting.");
            member.Conflict = ConflictStatus.Cleared;
        }
        if (member.VoteOption is not null)
            throw new BusinessRuleException("panel.alreadyVoted", "Your vote has already been recorded and cannot be changed.");
        if (rules.VoteOptions.All(o => o.Code != request.Option))
            throw new ValidationFailedException([new FieldError("option", "invalidOption", "Select a value from the list.")]);
        var opinion = request.Opinion is null ? null : FieldValidator.Sanitize(request.Opinion, multiline: true);
        if (opinion is { Length: > 5000 })
            throw new ValidationFailedException([new FieldError("opinion", "maxLength", "Enter no more than 5000 characters.")]);

        member.VoteOption = request.Option;
        member.VoteOpinion = string.IsNullOrWhiteSpace(opinion) ? null : opinion;
        member.VotedAt = clock.UtcNow;
        await CompleteVoteTaskAsync(panel.ComplaintId, u.UserId, cancel: false, ct);
        AddEvent(panel.ComplaintId, u, "panel.vote-recorded", null);
        await TryConcludeAsync(panel, rules, ct);
        audit.Record("panel.vote", "Panel", panel.Id.ToString());
        await db.SaveChangesAsync(ct);
        return panel.ComplaintId;
    }

    /// <summary>Computes the outcome once every eligible (non-conflicted) member has voted.</summary>
    public static string? ComputeOutcome(IReadOnlyCollection<PanelMember> members, PanelRulesDef rules, string majorityRule)
    {
        var eligible = members.Where(m => m.Conflict != ConflictStatus.Conflict).ToList();
        if (eligible.Count == 0 || eligible.Any(m => m.VoteOption is null)) return null;
        var votes = eligible.Count;
        var tally = eligible.GroupBy(m => m.VoteOption!).Select(g => (Option: g.Key, Count: g.Count())).OrderByDescending(x => x.Count).ToList();
        var top = tally[0];
        var threshold = majorityRule switch
        {
            "unanimous" => votes,
            "two-thirds" => (int)Math.Ceiling(votes * 2 / 3.0),
            _ => votes / 2 + 1
        };
        if (top.Count >= threshold) return top.Option;
        if (rules.TieBreaker == "chair" && eligible.FirstOrDefault(m => m.Role == PanelRole.Chair)?.VoteOption is { } chairVote
            && tally.Where(t => t.Count == top.Count).Any(t => t.Option == chairVote))
            return chairVote;
        return NoMajority;
    }

    private async Task TryConcludeAsync(Panel panel, PanelRulesDef rules, CancellationToken ct)
    {
        var outcome = ComputeOutcome(panel.Members, rules, panel.MajorityRule);
        if (outcome is null) return;
        panel.Status = PanelStatus.Concluded;
        panel.OutcomeCode = outcome;
        panel.ConcludedAt = clock.UtcNow;
        db.CaseEvents.Add(new CaseEvent
        {
            ComplaintId = panel.ComplaintId, Kind = CaseEventKind.Panel, ActionCode = "panel.concluded", ActorName = "System",
            OccurredAt = clock.UtcNow, DataJson = JsonSerializer.Serialize(new { outcome }, JsonDefaults.Options)
        });
        await Task.CompletedTask;
    }

    private async Task<(UserContext User, Panel Panel, PanelMember Member)> LoadAsync(Guid panelId, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        u.Require("panels.participate");
        var panel = await db.Panels.Include(p => p.Members).FirstOrDefaultAsync(p => p.Id == panelId, ct) ?? throw new NotFoundException();
        await access.GetAccessibleAsync(u, panel.ComplaintId, ct);
        if (panel.Status != PanelStatus.Voting) throw new BusinessRuleException("panel.concluded", "The panel has already concluded.");
        var member = panel.Members.FirstOrDefault(m => m.UserId == u.UserId) ?? throw new ForbiddenException("You are not a member of this panel.");
        return (u, panel, member);
    }

    private async Task CompleteVoteTaskAsync(Guid complaintId, Guid userId, bool cancel, CancellationToken ct)
    {
        var task = await db.Tasks.FirstOrDefaultAsync(t => t.ComplaintId == complaintId && t.Kind == "panel-vote" && t.AssignedUserId == userId && t.State == TaskState.Open, ct);
        if (task is null) return;
        task.State = cancel ? TaskState.Cancelled : TaskState.Completed;
        task.CompletedAt = clock.UtcNow;
        task.CompletedByUserId = cancel ? null : userId;
    }

    private void AddEvent(Guid complaintId, UserContext u, string action, string? remarks) =>
        db.CaseEvents.Add(new CaseEvent
        {
            ComplaintId = complaintId, Kind = CaseEventKind.Panel, ActionCode = action, ActorUserId = u.UserId,
            ActorName = u.FullName, OccurredAt = clock.UtcNow, Remarks = remarks
        });
}
