using Gcmp.Application.Abstractions;
using Gcmp.Application.Identity;
using Gcmp.Domain;
using Gcmp.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Gcmp.Application.Workflow;

/// <summary>
/// Case-level access policy (need-to-know), applied as a query filter on top of tenant isolation:
/// tenant-scoped roles see all cases; unit-scoped roles see cases routed or assigned to their units;
/// everyone sees cases assigned to them, tasks pooled for their role/unit, cases they acted on and
/// panels they sit on. Confidential cases additionally require a permission unless directly assigned.
/// </summary>
public sealed class CaseAccessService(ITenantDbContext db)
{
    public IQueryable<Complaint> Accessible(UserContext u)
    {
        var q = db.Complaints.AsQueryable();
        if (!u.Has("complaints.view")) return q.Where(_ => false);
        var userId = u.UserId;
        if (!u.Has("complaints.view.confidential"))
            q = q.Where(c => c.Confidentiality != Confidentiality.Confidential || c.AssignedUserId == userId
                             || db.Tasks.Any(t => t.ComplaintId == c.Id && t.AssignedUserId == userId));
        if (u.HasScope("tenant")) return q;

        var visibleUnits = u.HasScope("unit") ? u.UnitSubtree.ToList() : [];
        var poolUnits = u.UnitSubtree.ToList();
        var roles = u.Roles.ToList();
        var own = u.HasScope("own");
        return q.Where(c =>
            visibleUnits.Contains(c.RoutingUnitCode)
            || (c.AssignedUnitCode != null && visibleUnits.Contains(c.AssignedUnitCode))
            || c.AssignedUserId == userId
            || db.Tasks.Any(t => t.ComplaintId == c.Id && (t.AssignedUserId == userId || t.CompletedByUserId == userId
                || (t.State == TaskState.Open && t.AssignedUserId == null && t.AssignedRoleCode != null && roles.Contains(t.AssignedRoleCode)
                    && (t.AssignedUnitCode == null || poolUnits.Contains(t.AssignedUnitCode)))))
            || db.PanelMembers.Any(m => m.UserId == userId && db.Panels.Any(p => p.Id == m.PanelId && p.ComplaintId == c.Id))
            || (own && c.Complainant != null && c.Complainant.UserId == userId));
    }

    public async Task<Complaint> GetAccessibleAsync(UserContext u, Guid id, CancellationToken ct, bool track = false)
    {
        var q = Accessible(u).Include(c => c.Complainant).Where(c => c.Id == id);
        if (!track) q = q.AsNoTracking();
        return await q.FirstOrDefaultAsync(ct) ?? throw new NotFoundException();
    }
}
