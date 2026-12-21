using Gcmp.Application.Abstractions;
using Gcmp.Application.ConfigurationEngine;
using Gcmp.Domain;
using Gcmp.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Gcmp.Tests.Integration;

/// <summary>
/// Development sample data covers every active service and category, including services with document slots, restricted
/// identity modes and routing to the office the applicant chooses (the Harari AG tiers).
/// </summary>
public class DemoDataSeederTests(GcmpApiFactory factory) : IClassFixture<GcmpApiFactory>
{
    [Theory]
    [InlineData("harari-ag")]
    [InlineData("demo-municipality")]
    public async Task Every_active_category_gets_sample_complaints(string tenantId)
    {
        var ct = CancellationToken.None;
        await factory.Services.GetRequiredService<DemoDataSeeder>().SeedAsync(tenantId, ct);

        await using var scope = factory.Services.GetRequiredService<ITenantScopeFactory>().CreateScope(tenantId);
        var config = await scope.Services.GetRequiredService<ITenantConfigurationProvider>().GetActiveAsync(tenantId, ct);
        var db = scope.Services.GetRequiredService<ITenantDbContext>();
        var complaints = await db.Complaints.AsNoTracking().ToListAsync(ct);
        var evidence = await db.Evidence.AsNoTracking().ToListAsync(ct);

        var categories = config.ComplaintCategories.Categories.Where(c => c.Active && config.ComplaintType(c.ComplaintType) is { Active: true }).ToList();
        var missing = categories.Where(c => complaints.Count(x => x.CategoryCode == c.Code) != 2)
            .Select(c => $"{c.Code} ({complaints.Count(x => x.CategoryCode == c.Code)})").ToList();
        Assert.True(missing.Count == 0, "Categories without two sample complaints: " + string.Join(", ", missing));

        foreach (var category in categories)
        {
            var type = config.ComplaintType(category.ComplaintType)!;
            var samples = complaints.Where(x => x.CategoryCode == category.Code).ToList();
            var workflow = config.Workflow(type.Workflow)!;

            // Every required document slot holds a file, and each sample respects the service's identity modes.
            foreach (var slot in config.ComplaintCategories.CommonFields.Concat(category.Fields).Where(f => f.Type == "file" && f.Required && f.VisibleWhen is null))
                Assert.All(samples, s => Assert.Contains(evidence, e => e.ComplaintId == s.Id && e.FieldKey == slot.Key));
            if (type.IdentityModes is { } modes)
                Assert.All(samples, s => Assert.Contains(s.Confidentiality.ToString().ToLowerInvariant(), modes));

            // Services routed by a field reach the office chosen in the sample, and its head takes the first action.
            if (type.RoutingField is { } routingKey
                && config.ComplaintCategories.CommonFields.Concat(category.Fields).FirstOrDefault(f => f.Key == routingKey) is { Options.UnitTypes: { Count: > 0 } unitTypes })
            {
                Assert.All(samples, s => Assert.True(unitTypes.Contains(config.Unit(s.RoutingUnitCode)?.Type ?? ""), $"{s.ReferenceNumber} routed to {s.RoutingUnitCode}"));
                Assert.Contains(samples, s => s.StageCode != workflow.InitialStage);
            }
        }
    }
}
