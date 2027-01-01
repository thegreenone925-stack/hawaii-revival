using System.Net;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Tests;

[Collection("db")]
public class AdminPanelTests(TestApp app) : CommerceBase(app)
{
    Client AdminHost() { var c = App.NewClient(); c.Http.BaseAddress = new Uri("http://admin.localhost/"); return c; }

    [Fact]
    public async Task The_panel_only_answers_on_the_admin_host_and_only_to_toolbox_agents()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await App.NewClient().Get("/__admin/api/me")).StatusCode); 
        var site = App.NewClient(); var plain = await site.SignUp("PlainUser", "plain-pass-123");
        var agentSite = App.NewClient(); var agent = await agentSite.SignUp("AgentUser", "agent-pass-123");
        await App.WithDb(db => db.Users.Where(u => u.Id == agent).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsAdmin, true)));

        var a = AdminHost();
        Assert.Equal(HttpStatusCode.OK, (await a.Get("/")).StatusCode); 
        Assert.Equal(HttpStatusCode.Unauthorized, (await a.Get("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await a.Post("/api/login", new { username = "PlainUser", password = "plain-pass-123" })).StatusCode); 
        Assert.Equal(HttpStatusCode.OK, (await a.Post("/api/login", new { username = "AgentUser", password = "agent-pass-123" })).StatusCode);
        Assert.Equal("AgentUser", (await Client.Json(await a.Get("/api/me"))).GetProperty("name").GetString());
        
        var p = AdminHost(); await p.Post("/api/login", new { username = "PlainUser", password = "plain-pass-123" });
        Assert.Equal(HttpStatusCode.Unauthorized, (await p.Get("/api/overview")).StatusCode);
    }

    [Fact]
    public async Task Operations_change_data_and_are_audited()
    {
        var agentSite = App.NewClient(); var agent = await agentSite.SignUp("AgentOps", "agent-pass-123");
        var target = await App.NewClient().SignUp("TargetUser");
        await App.WithDb(db => db.Users.Where(u => u.Id == agent).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsAdmin, true)));
        var a = AdminHost(); await a.Post("/api/login", new { username = "AgentOps", password = "agent-pass-123" });

        var grant = await Client.Json(await a.Post("/api/ops/grant-robux", new { userIds = target.ToString(), amount = "500", reason = "Contest prize" }));
        Assert.Equal("success", grant.GetProperty("status").GetString());
        Assert.Equal(500, await Robux(target));
        var overdraw = await Client.Json(await a.Post("/api/ops/grant-robux", new { userIds = target.ToString(), amount = "-9999", reason = "x" }));
        Assert.Equal("error", overdraw.GetProperty("status").GetString());
        Assert.Equal(500, await Robux(target)); 

        var ban = await Client.Json(await a.Post("/api/ops/moderate-user", new { userIds = target.ToString(), kind = "Ban", days = "3", reason = "Harassment" }));
        Assert.Equal("success", ban.GetProperty("status").GetString());
        var self = await Client.Json(await a.Post("/api/ops/moderate-user", new { userIds = agent.ToString(), kind = "Ban", days = "3", reason = "x" }));
        Assert.Equal("error", self.GetProperty("status").GetString());

        await App.WithDb(async db =>
        {
            Assert.True(await db.ModerationActions.AnyAsync(m => m.UserId == target && m.Kind == ModerationKind.Ban && m.EndsAt > DateTime.UtcNow));
            Assert.Equal(2, await db.AdminAudit.CountAsync(x => x.AdminUserId == agent && x.TargetId == target));
            Assert.True(await db.Transactions.AnyAsync(t => t.UserId == target && t.Kind == TransactionKind.Adjustment && t.Amount == 500));
        });
        var hist = await Client.Json(await a.Get("/api/history?op=grant-robux"));
        Assert.Equal(1, hist.GetProperty("data").GetArrayLength());

        var item = await Item("Takedown Hat", 8, target, 10);
        var down = await Client.Json(await a.Post("/api/ops/asset-takedown", new { itemIds = item.ToString(), reason = "IP Violation" }));
        Assert.Equal("success", down.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await App.NewClient().Get($"/v1/catalog/items/{item}/details")).StatusCode); 
    }
}
