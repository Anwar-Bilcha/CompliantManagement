using System.Text.Json;
using Gcmp.Application.Abstractions;
using Gcmp.Application.Administration;
using Gcmp.Application.Common;
using Gcmp.Application.Identity;
using Gcmp.Application.Localization;
using Gcmp.Application.Notifications;
using Gcmp.Configuration;
using Gcmp.Configuration.Model;
using Gcmp.Configuration.Rules;
using Gcmp.Domain;
using Gcmp.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Gcmp.Application.Workflow;

public sealed record ChecklistAnswer(string Answer, string? Comment);

public sealed record WorkflowActionRequest(
    string ExpectedStage,
    Dictionary<string, JsonElement>? Values,
    Dictionary<string, ChecklistAnswer>? Checklist);

/// <summary>Creates tasks for the responsible party of a stage, with SLA deadlines.</summary>
public static class StageTasks
{
    public static CaseTask? Create(Complaint c, StageDef stage, TenantConfiguration config, DateTimeOffset now, Guid? userOverride = null, string? userNameOverride = null)
    {
        if (stage.Final || !stage.CreateTask || stage.ResponsibleRole is null) return null;
        string? unit = null;
        Guid? user = null;
        string? userName = null;
        switch (stage.ResponsibleUnit)
        {
            case "routing": unit = c.RoutingUnitCode; break;
            case "assigned":
                user = userOverride ?? c.AssignedUserId;
                userName = userNameOverride ?? c.AssignedUserName;
                if (user is null) unit = c.AssignedUnitCode ?? c.RoutingUnitCode;
                break;
            case null or "any": break;
            default: unit = stage.ResponsibleUnit; break;
        }
        var sla = SlaCalculator.Compute(config, stage.Sla, c.PriorityCode, now);
        return new CaseTask
        {
            ComplaintId = c.Id,
            StageCode = stage.Code,
            AssignedRoleCode = stage.ResponsibleRole,
            AssignedUnitCode = unit,
            AssignedUserId = user,
            AssignedUserName = userName,
            CreatedAt = now,
            DueAt = sla?.DueAt,
            WarnAt = sla?.WarnAt,
            SlaCode = sla?.RuleCode
        };
    }
}

/// <summary>
/// Generic, configuration-driven workflow engine. Transitions, roles, conditions, required inputs,
/// checklists and effects all come from the case's pinned workflow definition; nothing is hardcoded
/// per tenant. Users can never bypass workflow rules by editing status fields.
/// </summary>
public sealed class WorkflowEngine(
    ITenantDbContext db, FieldValidator fieldValidator, NumberGenerator numbers, NotificationDispatcher notifications,
    AuditService audit, IClock clock, Gcmp.Application.Documents.DocumentService documents)
{
    public static Func<string, object?> Facts(Complaint c, Panel? panel, IReadOnlyDictionary<string, object?>? values = null)
    {
        Dictionary<string, JsonElement>? fields = null;
        return path =>
        {
            switch (path)
            {
                case "complaint.priority": return c.PriorityCode;
                case "complaint.category": return c.CategoryCode;
                case "complaint.subcategory": return c.SubcategoryCode;
                case "complaint.type": return c.ComplaintTypeCode;
                case "complaint.confidentiality": return c.Confidentiality.ToString().ToLowerInvariant();
                case "complaint.channel": return c.IntakeChannel;
                case "case.appealLevel": return c.AppealLevel;
                case "case.stage": return c.StageCode;
                case "panel.status": return panel?.Status.ToString().ToLowerInvariant();
                case "panel.outcome": return panel?.OutcomeCode;
            }
            if (path.StartsWith("fields."))
            {
                fields ??= JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(c.FieldsJson) ?? [];
                return fields.TryGetValue(path[7..], out var v) ? v : null;
            }
            if (path.StartsWith("values.") && values is not null) return values.GetValueOrDefault(path[7..]);
            return null;
        };
    }

    public async Task<(CaseTask? Task, Panel? Panel)> LoadStateAsync(Guid complaintId, CancellationToken ct)
    {
        var task = await db.Tasks.Where(t => t.ComplaintId == complaintId && t.State == TaskState.Open && t.Kind == "stage")
            .OrderByDescending(t => t.CreatedAt).FirstOrDefaultAsync(ct);
        var panel = await db.Panels.Include(p => p.Members).Where(p => p.ComplaintId == complaintId)
            .OrderByDescending(p => p.CreatedAt).FirstOrDefaultAsync(ct);
        return (task, panel);
    }

    /// <summary>Actions the user may perform now, honouring roles, permissions, conditions and task ownership.</summary>
    public static List<TransitionDef> AvailableActions(Complaint c, WorkflowDef wf, UserContext u, CaseTask? openTask, Panel? panel)
    {
        var result = new List<TransitionDef>();
        if (!u.Has("cases.act")) return result;
        var stage = wf.Stage(c.StageCode);
        var facts = Facts(c, panel);
        foreach (var t in wf.Transitions.Where(t => t.From.Contains(c.StageCode)))
        {
            var qualifying = t.Roles.Where(u.Roles.Contains).ToList();
            if (qualifying.Count == 0) continue;
            if (t.Permission is not null && !u.Has(t.Permission)) continue;
            if (!RuleEngine.Evaluate(t.Condition, facts)) continue;
            var onlyAsResponsible = stage?.ResponsibleRole is not null && qualifying.All(r => r == stage.ResponsibleRole);
            if (onlyAsResponsible && openTask is not null)
            {
                if (openTask.AssignedUserId is { } owner && owner != u.UserId) continue;
                if (openTask.AssignedUserId is null && openTask.AssignedUnitCode is { } unit && !u.HasScope("tenant") && !u.UnitSubtree.Contains(unit)) continue;
            }
            result.Add(t);
        }
        return result;
    }

    public async Task ExecuteAsync(Complaint c, string actionCode, WorkflowActionRequest request, UserContext u,
        TenantConfiguration config, Labels labels, CancellationToken ct)
    {
        var wf = config.Workflow(c.WorkflowCode) ?? throw new InvalidOperationException($"Workflow '{c.WorkflowCode}' missing in pinned configuration.");
        if (!string.Equals(request.ExpectedStage, c.StageCode, StringComparison.Ordinal))
            throw new ConflictException("workflow.stale", labels.Message("workflowStale"));

        var (openTask, panel) = await LoadStateAsync(c.Id, ct);
        var transition = AvailableActions(c, wf, u, openTask, panel).FirstOrDefault(t => t.Code == actionCode)
                         ?? throw new ForbiddenException(labels.Message("actionNotAllowed"), "workflow.notAllowed");

        var errors = new List<FieldError>();
        var input = request.Values ?? [];
        var values = await fieldValidator.ValidateAsync(transition.Fields, input, labels, "values.", "values.", Facts(c, panel), errors, ct);
        var checklist = ValidateChecklist(config.Checklist(transition.Checklist), request.Checklist, labels, errors);
        var now = clock.UtcNow;

        // effect-specific validation
        List<User> panelMembers = [];
        User? panelChair = null;
        if (transition.Panel is { } pe && errors.Count == 0)
        {
            var chairId = Guid.Parse((string)values[pe.ChairField]!);
            var memberIds = ((List<string>)values[pe.MembersField]!).Select(Guid.Parse).ToList();
            var sizes = config.AppealRules.Panels.AllowedSizes;
            if (memberIds.Contains(chairId)) errors.Add(labels.Error($"values.{pe.MembersField}", "panelChairMember"));
            else if (!sizes.Contains(memberIds.Count + 1))
                errors.Add(new FieldError($"values.{pe.MembersField}", "panelSize", labels.Message("panelSize", new Dictionary<string, object?> { ["sizes"] = string.Join("/", sizes) })));
            panelChair = await db.Users.FirstAsync(x => x.Id == chairId, ct);
            panelMembers = await db.Users.Where(x => memberIds.Contains(x.Id)).ToListAsync(ct);
        }
        AppealLevelDef? appealLevel = null;
        Decision? lastDecision = null;
        var exceptionalAppeal = false;
        if (transition.Appeal is not null)
        {
            appealLevel = config.AppealLevel(c.AppealLevel + 1);
            lastDecision = await db.Decisions.Where(d => d.ComplaintId == c.Id).OrderByDescending(d => d.DecidedAt).FirstOrDefaultAsync(ct);
            if (appealLevel is null || lastDecision is null)
                throw new BusinessRuleException("appeal.notAvailable", labels.Message("appealNotAvailable"));
            if (lastDecision.DecidedAt.AddDays(appealLevel.DeadlineDays) < now)
            {
                var ex = config.AppealRules.ExceptionalReview;
                if (ex.Enabled && ex.Permission is not null && u.Has(ex.Permission)) exceptionalAppeal = true;
                else throw new BusinessRuleException("appeal.deadline", labels.Message("appealDeadlinePassed"));
            }
            if (transition.Appeal.PetitionerField is { } pf && values.GetValueOrDefault(pf) is string petitioner
                && appealLevel.EligiblePetitioners.Count > 0 && !appealLevel.EligiblePetitioners.Contains(petitioner))
                errors.Add(labels.Error($"values.{pf}", "invalidOption"));
            // Documents the appeal level requires must already be on the case (e.g. a copy of the decision appealed against).
            if (appealLevel.RequiredAttachments.Count > 0)
            {
                var present = await db.Evidence.Where(e => e.ComplaintId == c.Id && e.PurgedAt == null).Select(e => e.EvidenceTypeCode).Distinct().ToListAsync(ct);
                var missing = appealLevel.RequiredAttachments.Where(a => !present.Contains(a)).ToList();
                if (missing.Count > 0)
                    throw new BusinessRuleException("appeal.attachments", labels.Message("appeal.attachments",
                        new Dictionary<string, object?> { ["type"] = string.Join(", ", missing.Select(m => labels.ListItem("evidence-type", m)?.Label ?? m)) }));
            }
        }
        // A decision on an appeal is taken by the level's review authority, with the decision types the level allows.
        if (transition.Decision is { } decisionEffect && c.AppealLevel > 0 && config.AppealLevel(c.AppealLevel) is { } level)
        {
            if (!string.IsNullOrEmpty(level.ReviewAuthorityRole) && !u.Roles.Contains(level.ReviewAuthorityRole))
                throw new ForbiddenException(labels.Message("appeal.authority"), "appeal.authority");
            if (level.DecisionTypes.Count > 0 && values.GetValueOrDefault(decisionEffect.TypeField) is string decisionType && !level.DecisionTypes.Contains(decisionType))
                errors.Add(labels.Error($"values.{decisionEffect.TypeField}", "appeal.decisionType"));
        }
        if (errors.Count > 0) throw new ValidationFailedException(errors, labels.Message("validationFailed"));

        // ---- apply effects -------------------------------------------------
        var fromStage = c.StageCode;
        var toCode = transition.To == TransitionDef.PreviousStage ? c.PreviousStageCode ?? wf.InitialStage : transition.To;
        var toStage = wf.Stage(toCode) ?? throw new InvalidOperationException($"Stage '{toCode}' missing.");
        var remarks = values.GetValueOrDefault("comment") as string;
        var kind = CaseEventKind.Transition;

        foreach (var f in transition.Fields.Where(f => f.Bind is not null && values.ContainsKey(f.Key)))
        {
            if (f.Bind == "priority") c.PriorityCode = (string)values[f.Key]!;
            if (f.Bind == "closureReason") c.ClosureReasonCode = (string)values[f.Key]!;
        }

        if (transition.Assignment is { } assignment)
        {
            kind = CaseEventKind.Assignment;
            switch (assignment.Mode)
            {
                case "user":
                    var assignee = await db.Users.FirstAsync(x => x.Id == Guid.Parse((string)values[assignment.Field]!), ct);
                    c.AssignedUserId = assignee.Id;
                    c.AssignedUserName = assignee.FullName;
                    c.AssignedUnitCode = assignee.UnitCode ?? c.AssignedUnitCode;
                    break;
                case "unit":
                    c.AssignedUnitCode = (string)values[assignment.Field]!;
                    c.AssignedUserId = null;
                    c.AssignedUserName = null;
                    break;
                case "clear":
                    c.AssignedUserId = null;
                    c.AssignedUserName = null;
                    break;
            }
        }

        if (toStage.WaitingOn == "complainant")
            c.RequestedInformation = values.GetValueOrDefault("requiredAction") as string ?? remarks;
        else if (wf.Stage(fromStage)?.WaitingOn is not null)
            c.RequestedInformation = null;

        Decision? decision = null;
        if (transition.Decision is { } de)
        {
            kind = CaseEventKind.Decision;
            var format = config.Tenant.DecisionNumber ?? new NumberFormatDef { Format = "DEC-{YEAR}-{SEQUENCE:5}", TenantPrefix = config.Tenant.ReferenceNumber.TenantPrefix };
            decision = new Decision
            {
                ComplaintId = c.Id,
                Number = await numbers.NextAsync(config, format, "decision", null, ct),
                TypeCode = (string)values[de.TypeField]!,
                Summary = (string)values[de.SummaryField]!,
                AppealLevel = c.AppealLevel,
                DecidedByUserId = u.UserId,
                DecidedByName = u.FullName,
                DecidedAt = now
            };
            db.Decisions.Add(decision);
            remarks ??= decision.Summary;
        }

        if (transition.Appeal is { } ae && appealLevel is not null)
        {
            kind = CaseEventKind.Appeal;
            c.AppealLevel = appealLevel.Level;
            db.Appeals.Add(new Appeal
            {
                ComplaintId = c.Id, Level = appealLevel.Level, TypeCode = (string)values[ae.TypeField]!,
                PetitionerCode = ae.PetitionerField is null ? null : values.GetValueOrDefault(ae.PetitionerField) as string,
                Grounds = (string)values[ae.GroundsField]!, AgainstDecisionId = lastDecision?.Id,
                IsExceptional = exceptionalAppeal, FiledByUserId = u.UserId, FiledAt = now
            });
            remarks ??= (string)values[ae.GroundsField]!;
        }

        Panel? newPanel = null;
        if (transition.Panel is not null && panelChair is not null)
        {
            kind = CaseEventKind.Panel;
            var rules = config.AppealRules.Panels;
            newPanel = new Panel { ComplaintId = c.Id, Size = panelMembers.Count + 1, MajorityRule = rules.Majority, CreatedAt = now };
            newPanel.Members.Add(new PanelMember { PanelId = newPanel.Id, UserId = panelChair.Id, Name = panelChair.FullName, Role = PanelRole.Chair });
            newPanel.Members.AddRange(panelMembers.Select(m => new PanelMember { PanelId = newPanel.Id, UserId = m.Id, Name = m.FullName, Role = PanelRole.Member }));
            if (!rules.RequireConflictOfInterestDeclaration)
                newPanel.Members.ForEach(m => m.Conflict = ConflictStatus.Cleared);
            db.Panels.Add(newPanel);
        }

        // stage change, tasks and deadlines
        foreach (var task in await db.Tasks.Where(t => t.ComplaintId == c.Id && t.State == TaskState.Open).ToListAsync(ct))
        {
            task.State = task.Kind == "stage" ? TaskState.Completed : TaskState.Cancelled;
            task.CompletedAt = now;
            task.CompletedByUserId = task.Kind == "stage" ? u.UserId : null;
        }
        if (fromStage != toCode) c.PreviousStageCode = fromStage;
        if (fromStage == wf.InitialStage && c.RegisteredAt is null && !toStage.Final) c.RegisteredAt = now;
        c.StageCode = toCode;
        c.StatusCode = toStage.Status;
        c.StageEnteredAt = now;
        if (toStage.Final) c.ClosedAt = now;
        else if (wf.Stage(fromStage)?.Final == true) { c.ClosedAt = null; c.ClosureReasonCode = null; }

        var stageTask = StageTasks.Create(c, toStage, config, now, panelChair?.Id, panelChair?.FullName);
        if (stageTask is not null) db.Tasks.Add(stageTask);
        c.DueAt = stageTask?.DueAt;
        if (newPanel is not null)
            foreach (var m in newPanel.Members.Where(m => m.Role == PanelRole.Member))
                db.Tasks.Add(new CaseTask
                {
                    Kind = "panel-vote", ComplaintId = c.Id, StageCode = toCode, AssignedRoleCode = config.AppealRules.Panels.MemberRole,
                    AssignedUserId = m.UserId, AssignedUserName = m.Name, CreatedAt = now, DueAt = stageTask?.DueAt, WarnAt = stageTask?.WarnAt, SlaCode = stageTask?.SlaCode
                });

        var data = values.Where(kv => kv.Key != "comment").ToDictionary(kv => kv.Key, kv => kv.Value);
        db.CaseEvents.Add(new CaseEvent
        {
            ComplaintId = c.Id, Kind = kind, ActionCode = transition.Code, FromStage = fromStage, ToStage = toCode,
            ActorUserId = u.UserId, ActorName = u.FullName, OccurredAt = now, Remarks = remarks,
            DataJson = data.Count == 0 && checklist is null ? null : JsonSerializer.Serialize(new { values = data, checklist }, JsonDefaults.Options),
            IsPublic = fromStage != toCode
        });
        if (checklist is not null)
            db.ChecklistResponses.Add(new ChecklistResponse
            {
                ComplaintId = c.Id, ChecklistCode = transition.Checklist!, TransitionCode = transition.Code,
                ResponsesJson = JsonSerializer.Serialize(checklist, JsonDefaults.Options),
                CompletedByUserId = u.UserId, CompletedByName = u.FullName, CompletedAt = now
            });

        c.LastUpdatedAt = now;
        c.ConcurrencyStamp = Guid.NewGuid();
        audit.Record($"workflow.{transition.Code}", "Complaint", c.Id.ToString(), new { c.ReferenceNumber, fromStage, toStage = toCode });

        // The document this action produces (e.g. the decision letter), issued in the same unit of work.
        if (transition.IssueDocument is { } docCode && config.IsModuleEnabled("documents")
            && config.DocumentTemplates.Templates.FirstOrDefault(t => t.Code == docCode) is { } template)
            await documents.IssueForAsync(c, template, config, decision, u.UserId, u.FullName, null, ct);

        if (transition.Notify.Count > 0)
        {
            var referral = values.GetValueOrDefault("referralInstitution") as string;
            var context = new NotificationContext
            {
                Remarks = remarks, Decision = decision, PanelId = newPanel?.Id,
                ReferralInstitution = referral is null ? null : labels.ListItem("referral-institution", referral)?.Label
            };
            foreach (var eventCode in transition.Notify.Distinct())
                await notifications.RaiseAsync(eventCode, c, config, context, ct);
        }
    }

    private static Dictionary<string, ChecklistAnswer>? ValidateChecklist(ChecklistDef? checklist, Dictionary<string, ChecklistAnswer>? answers,
        Labels labels, List<FieldError> errors)
    {
        if (checklist is null) return null;
        answers ??= [];
        var result = new Dictionary<string, ChecklistAnswer>();
        foreach (var q in checklist.Questions)
        {
            var name = $"checklist.{q.Code}";
            answers.TryGetValue(q.Code, out var a);
            var answer = a?.Answer?.Trim();
            var comment = a?.Comment is null ? null : FieldValidator.Sanitize(a.Comment, multiline: true);
            if (string.IsNullOrEmpty(answer))
            {
                if (q.Required) errors.Add(labels.Error(name, "answerRequired"));
                continue;
            }
            var allowed = q.ResponseType switch { "yes-no" => new[] { "yes", "no" }, "yes-no-na" => ["yes", "no", "na"], _ => null };
            if (allowed is not null && !allowed.Contains(answer)) { errors.Add(labels.Error(name, "invalidOption")); continue; }
            if (q.ResponseType == "text" && answer.Length > 2000) { errors.Add(labels.Error(name, "maxLength", new Dictionary<string, object?> { ["max"] = 2000 })); continue; }
            var needsComment = q.CommentRequired == "always" || (q.CommentRequired == "when-no" && answer == "no");
            if (needsComment && string.IsNullOrWhiteSpace(comment)) errors.Add(labels.Error($"{name}.comment", "commentRequired"));
            if (comment is { Length: > 2000 }) errors.Add(labels.Error($"{name}.comment", "maxLength", new Dictionary<string, object?> { ["max"] = 2000 }));
            result[q.Code] = new ChecklistAnswer(answer, string.IsNullOrWhiteSpace(comment) ? null : comment);
        }
        return result;
    }
}
