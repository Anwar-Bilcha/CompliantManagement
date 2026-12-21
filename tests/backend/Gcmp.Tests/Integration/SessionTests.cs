using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Gcmp.Tests.Integration;

public class SessionTests(GcmpApiFactory factory) : IClassFixture<GcmpApiFactory>
{
    private async Task<string> LoginCookieAsync()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        client.DefaultRequestHeaders.Add("X-Tenant-Id", "harari-ag");
        var response = await client.PostAsJsonAsync("/api/v1/auth/login", new { userName = "registry", password = GcmpApiFactory.Password });
        response.EnsureSuccessStatusCode();
        return response.Headers.GetValues("Set-Cookie").First(c => c.StartsWith("gcmp_rt=")).Split(';')[0];
    }

    private Task<HttpResponseMessage> PostWithCookie(string path, string cookie)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Add("X-Tenant-Id", "harari-ag");
        request.Headers.Add("Cookie", cookie);
        return client.SendAsync(request);
    }

    [Fact]
    public async Task Parallel_refreshes_with_the_same_token_both_succeed()
    {
        var cookie = await LoginCookieAsync();
        var results = await Task.WhenAll(PostWithCookie("/api/v1/auth/refresh", cookie), PostWithCookie("/api/v1/auth/refresh", cookie));
        Assert.All(results, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
    }

    [Fact]
    public async Task Refresh_after_logout_is_rejected()
    {
        var cookie = await LoginCookieAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await PostWithCookie("/api/v1/auth/logout", cookie)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostWithCookie("/api/v1/auth/refresh", cookie)).StatusCode);
    }

    [Fact]
    public async Task Refresh_after_password_reset_is_rejected()
    {
        var cookie = await LoginCookieAsync();

        var admin = await factory.LoginAsync("harari-ag", "admin");
        var usersResponse = await admin.GetAsync("/api/v1/admin/users?page=1&pageSize=100");
        usersResponse.EnsureSuccessStatusCode();
        var users = await usersResponse.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        var registry = users.GetProperty("items").EnumerateArray()
            .First(u => u.GetProperty("userName").GetString() == "registry");
        var registryId = registry.GetProperty("id").GetString();

        var reset = await admin.PostAsJsonAsync($"/api/v1/admin/users/{registryId}/reset-password",
            new { newPassword = "ResetPassword-2026" });
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostWithCookie("/api/v1/auth/refresh", cookie)).StatusCode);

        var restore = await admin.PostAsJsonAsync($"/api/v1/admin/users/{registryId}/reset-password",
            new { newPassword = GcmpApiFactory.Password });
        Assert.Equal(HttpStatusCode.NoContent, restore.StatusCode);
    }
}
