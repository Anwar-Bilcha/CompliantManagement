using Gcmp.Application.Abstractions;
using Gcmp.Domain;
using Gcmp.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Gcmp.Tests.Domain;

public class TenantIsolationTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public TenantIsolationTests() => _connection.Open();
    public void Dispose() => _connection.Dispose();

    private TenantDbContext Context(string tenant)
    {
        var ctx = new TenantContext();
        ctx.Set(tenant);
        var db = new TenantDbContext(new DbContextOptionsBuilder<TenantDbContext>().UseSqlite(_connection).Options, ctx, "Sqlite");
        db.Database.EnsureCreated();
        return db;
    }

    [Fact]
    public async Task Queries_only_return_the_current_tenants_rows()
    {
        await using (var a = Context("tenant-a")) { a.Users.Add(new User { UserName = "alice", FullName = "Alice" }); await a.SaveChangesAsync(); }
        await using (var b = Context("tenant-b")) { b.Users.Add(new User { UserName = "bob", FullName = "Bob" }); await b.SaveChangesAsync(); }

        await using var check = Context("tenant-a");
        var names = await check.Users.Select(u => u.UserName).ToListAsync();
        Assert.Equal(["alice"], names);
    }

    [Fact]
    public async Task New_rows_are_stamped_and_foreign_rows_cannot_be_written()
    {
        await using var a = Context("tenant-a");
        var user = new User { UserName = "carol", FullName = "Carol" };
        a.Users.Add(user);
        await a.SaveChangesAsync();
        Assert.Equal("tenant-a", user.TenantId);

        await using var b = Context("tenant-b");
        b.Users.Add(new User { UserName = "mallory", FullName = "Mallory", TenantId = "tenant-a" });
        await Assert.ThrowsAsync<InvalidOperationException>(() => b.SaveChangesAsync());

        b.ChangeTracker.Clear();
        b.Users.Attach(user);
        user.FullName = "Changed by another tenant";
        await Assert.ThrowsAsync<InvalidOperationException>(() => b.SaveChangesAsync());
    }
}
