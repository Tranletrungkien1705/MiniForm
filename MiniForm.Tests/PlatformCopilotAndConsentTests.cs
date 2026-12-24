using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MiniForm.Data;
using Xunit;

namespace MiniForm.Tests;

public sealed class FormPlatformWebFactory : WebApplicationFactory<Program>, IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"miniform_plat_{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:DefaultConnection", $"Data Source={_dbPath}");
        builder.ConfigureTestServices(services =>
        {
            services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = FormRoleAuthHandler.SchemeName;
                options.DefaultChallengeScheme = FormRoleAuthHandler.SchemeName;
                options.DefaultScheme = FormRoleAuthHandler.SchemeName;
            }).AddScheme<AuthenticationSchemeOptions, FormRoleAuthHandler>(FormRoleAuthHandler.SchemeName, _ => { });
        });
    }

    public HttpClient CreateRoleClient(params string[] roles)
    {
        var client = CreateClient();
        if (roles.Length > 0)
        {
            client.DefaultRequestHeaders.Add(FormRoleAuthHandler.HeaderName, string.Join(",", roles));
        }
        return client;
    }

    public new void Dispose()
    {
        base.Dispose();
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
        {
            try { File.Delete(_dbPath); } catch { }
        }
    }
}

public sealed class FormRoleAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "FormRoleTest";
    public const string HeaderName = "X-Test-Roles";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(HeaderName, out var rawRoles) || string.IsNullOrWhiteSpace(rawRoles))
            return Task.FromResult(AuthenticateResult.NoResult());

        var roles = rawRoles.ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var claims = new List<Claim>
        {
            new("sub", $"mf-{string.Join("-", roles)}"),
            new("name", "Form Test Operator"),
            new("email", "operator@miniform.local")
        };
        foreach (var r in roles) claims.Add(new Claim("role", r));

        var identity = new ClaimsIdentity(claims, SchemeName, "name", "role");
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }
}

public sealed class PlatformCopilotAndConsentTests : IClassFixture<FormPlatformWebFactory>
{
    private readonly FormPlatformWebFactory _factory;

    public PlatformCopilotAndConsentTests(FormPlatformWebFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Staff_CannotRaiseOwnApprovalPower()
    {
        using var staff = _factory.CreateRoleClient("User");
        using var manager = _factory.CreateRoleClient("Manager");
        var role = new { userEmail = "zztest.role@vinacore.vn", displayName = "ZZTEST", roleName = "FinanceController", maxApprovalLimitVnd = 9_000_000_000m };
        object Del(string from) => new { delegationCode = "ZZTEST-" + from[..3], delegatorEmail = from, delegateeEmail = "zztest.nhan@vinacore.vn", scope = "All", maxLimitVnd = 0m, validFrom = DateTime.Now, validTo = DateTime.Now.AddDays(1) };

        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PostAsJsonAsync("/api/v1/masters/member-roles", role)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PutAsJsonAsync("/api/v1/masters/authority-matrix/1", new { })).StatusCode);
        foreach (var path in new[] { "workflows", "sla-policies" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await staff.PostAsJsonAsync($"/api/v1/masters/{path}", new { })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await staff.PutAsJsonAsync($"/api/v1/masters/{path}/1", new { })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await staff.DeleteAsync($"/api/v1/masters/{path}/1")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync($"/api/v1/masters/{path}")).StatusCode);
        }
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsJsonAsync("/api/v1/masters/sla-policies", new { policyCode = "ZZTEST-SLA", name = "ZZTEST", priority = "Low", targetResponseHours = 4, targetApprovalHours = 24, warnAtPercent = 75, escalateAtPercent = 100, escalateToRole = "Manager", autoActionOnBreach = "Escalate", isActive = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PutAsJsonAsync($"/api/v1/masters/organizations/{Guid.NewGuid()}", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await staff.PostAsJsonAsync("/api/v1/masters/delegations", Del("giamdoc@vinacore.vn"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await staff.PostAsJsonAsync("/api/v1/masters/delegations", Del("operator@miniform.local"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsJsonAsync("/api/v1/masters/member-roles", role)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsJsonAsync("/api/v1/masters/delegations", Del("giamdoc@vinacore.vn"))).StatusCode);
    }

    [Fact]
    public async Task Masters_AreManagerOnly_AndWebhooksAdminOnly()
    {
        using var staff = _factory.CreateRoleClient("User");
        using var manager = _factory.CreateRoleClient("Manager");
        using var admin = _factory.CreateRoleClient("Admin");
        foreach (var path in new[] { "categories", "org-units", "lookups/ZZTEST/items" })
            Assert.Equal(HttpStatusCode.Forbidden, (await staff.PostAsJsonAsync($"/api/v1/masters/{path}", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.DeleteAsync("/api/v1/masters/categories/1")).StatusCode);
        foreach (var path in new[] { "categories", "org-units", "lookups" })
            Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync($"/api/v1/masters/{path}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsJsonAsync("/api/v1/masters/categories", new { code = "ZZTEST", name = "ZZTEST" })).StatusCode);

        object Hook(string url) => new { endpointCode = "ZZTEST-HOOK", targetApp = "ZZTEST", targetUrl = url, subscribedEvents = "submission.approved" };
        foreach (var c in new[] { staff, manager })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsJsonAsync("/api/v1/masters/webhooks", Hook("https://8.8.8.8/hook"))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await c.PutAsJsonAsync("/api/v1/masters/webhooks/1", Hook("https://8.8.8.8/hook"))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await c.DeleteAsync("/api/v1/masters/webhooks/1")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsync("/api/v1/masters/webhooks/1/test", null)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/v1/masters/webhooks", Hook("http://169.254.169.254/latest"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/v1/masters/webhooks", Hook("https://8.8.8.8/hook"))).StatusCode);
    }

    [Theory]
    [InlineData("http://localhost:5000/x", false)]
    [InlineData("http://127.0.0.1", false)]
    [InlineData("http://2130706433/", false)] // 127.0.0.1 viết dạng số
    [InlineData("http://169.254.169.254/latest", false)]
    [InlineData("http://10.0.0.5", false)]
    [InlineData("http://172.16.3.4", false)]
    [InlineData("http://192.168.1.1", false)]
    [InlineData("http://0.0.0.0", false)]
    [InlineData("http://[::1]/", false)]
    [InlineData("http://[::ffff:10.0.0.5]/", false)]
    [InlineData("http://[fd00::1]/", false)]
    [InlineData("http://minisso:8080", false)] // tên máy nội bộ
    [InlineData("http://metadata.google.internal", false)]
    [InlineData("ftp://8.8.8.8", false)]
    [InlineData("khong-phai-dia-chi", false)]
    [InlineData("https://8.8.8.8/hook", true)]
    [InlineData("https://172.32.0.1/hook", true)]
    public async Task WebhookAddress_MustBePublic(string url, bool ok) =>
        Assert.Equal(ok, await MiniForm.Services.WebhookUrlRules.RejectReasonAsync(url) is null);

    [Fact]
    public async Task OnlyAdmin_ChangesTheirOwnRoleAndLimit()
    {
        using var manager = _factory.CreateRoleClient("Manager");
        using var admin = _factory.CreateRoleClient("Admin");
        object Row(string email, decimal limit) => new { userEmail = email, displayName = "ZZTEST", roleName = "DepartmentApprover", maxApprovalLimitVnd = limit };
        const string me = "operator@miniform.local", url = "/api/v1/masters/member-roles";

        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostAsJsonAsync(url, Row(me, 1))).StatusCode);
        var made = await admin.PostAsJsonAsync(url, Row(me, 1_000_000m));
        Assert.Equal(HttpStatusCode.OK, made.StatusCode);
        var id = (await made.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PutAsJsonAsync($"{url}/{id}", Row(me.ToUpperInvariant(), 9_000_000_000m))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PutAsJsonAsync($"{url}/{id}", Row("zztest.khac@vinacore.vn", 1))).StatusCode); // đổi email dòng của mình
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.DeleteAsync($"{url}/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{url}/{id}", Row(me, 2_000_000m))).StatusCode);
    }

    [Fact]
    public async Task Staff_EditsForm_ButNotItsApprovalWorkflow()
    {
        using var staff = _factory.CreateRoleClient("User");
        using var manager = _factory.CreateRoleClient("Manager");
        var form = (await staff.GetFromJsonAsync<JsonElement>("/api/forms?pageSize=50")).GetProperty("items").EnumerateArray().First(f => f.GetProperty("defaultWorkflowId").ValueKind == JsonValueKind.Number);
        var url = $"/api/forms/{form.GetProperty("id").GetInt64()}";
        object Body(long? workflow) => new { title = "ZZTEST tên mới", defaultWorkflowId = workflow };

        Assert.Equal(HttpStatusCode.BadRequest, (await staff.PutAsJsonAsync(url, Body(null))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await staff.PutAsJsonAsync(url, Body(form.GetProperty("defaultWorkflowId").GetInt64()))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.PutAsJsonAsync(url, Body(null))).StatusCode);
    }

    [Fact]
    public async Task ConsentEndpoints_EnforceTier1_AndLandingZero401StaysClean()
    {
        using var client = _factory.CreateClient();

        // Zero-401 landing checks
        var healthResp = await client.GetAsync("/healthz");
        Assert.Equal(HttpStatusCode.OK, healthResp.StatusCode);

        var sessionResp = await client.GetAsync("/api/auth/session");
        Assert.Equal(HttpStatusCode.OK, sessionResp.StatusCode);
        var sessJson = await sessionResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(sessJson.GetProperty("authenticated").GetBoolean());

        // ND 13/2023 Consent flow
        var policyResp = await client.GetAsync("/api/v1/consent/policy");
        Assert.Equal(HttpStatusCode.OK, policyResp.StatusCode);
        Assert.Contains("2026.1", await policyResp.Content.ReadAsStringAsync());

        var badResp = await client.PostAsJsonAsync("/api/v1/consent/accept", new
        {
            userId = "mf-u1",
            email = "hanhchinh@vinacore.vn",
            fullName = "Nguyễn Hành Chính",
            consentProfileAndLogin = false,
            consentPreferencesAndAiHistory = true
        });
        Assert.Equal(HttpStatusCode.BadRequest, badResp.StatusCode);

        var okResp = await client.PostAsJsonAsync("/api/v1/consent/accept", new
        {
            userId = "mf-u1",
            email = "hanhchinh@vinacore.vn",
            fullName = "Nguyễn Hành Chính",
            role = "Hành chính",
            systemCode = "MiniForm",
            consentProfileAndLogin = true,
            consentPreferencesAndAiHistory = true
        });
        Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);

        // Khách không đọc được đồng thuận của ai; người đã đăng nhập chỉ đọc được của mình.
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/consent/export?userId=mf-u1")).StatusCode);

        using var ops = _factory.CreateRoleClient("Hành chính");
        Assert.Equal(HttpStatusCode.Forbidden, (await ops.GetAsync("/api/v1/consent/export?userId=mf-u1")).StatusCode);
        var ownResp = await ops.PostAsJsonAsync("/api/v1/consent/accept", new
        {
            email = "operator@miniform.local", fullName = "Form Test Operator", systemCode = "MiniForm",
            consentProfileAndLogin = true,
            consentPreferencesAndAiHistory = true
        });
        Assert.Equal(HttpStatusCode.OK, ownResp.StatusCode);
        var exportResp = await ops.GetAsync("/api/v1/consent/export");
        Assert.Equal(HttpStatusCode.OK, exportResp.StatusCode);
        Assert.Contains("operator@miniform.local", await exportResp.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task FormCopilot_EnforcesRbac_RealDbTools_AndConfirmBeforeWriteApproval()
    {
        using var guestClient = _factory.CreateClient();
        using var opsClient = _factory.CreateRoleClient("Hành chính");
        using var approverClient = _factory.CreateRoleClient("Quản lý duyệt");

        // 1. Unauthenticated Guest is strictly blocked from FormCopilot tools (401 Unauthorized)
        var guestMeta = await guestClient.GetFromJsonAsync<JsonElement>("/api/v1/copilot/meta");
        Assert.Equal(0, guestMeta.GetProperty("allowedTools").GetArrayLength());

        var guestDenied = await guestClient.PostAsJsonAsync("/api/v1/copilot/chat", new { message = "Danh sách hồ sơ đang chờ tôi duyệt" });
        Assert.Equal(HttpStatusCode.Unauthorized, guestDenied.StatusCode);

        // 2. Hành chính can list pending approvals & search form templates, blocked from SLA bottleneck & approve
        var opsMeta = await opsClient.GetFromJsonAsync<JsonElement>("/api/v1/copilot/meta");
        Assert.Equal("FormCopilot", opsMeta.GetProperty("persona").GetProperty("botName").GetString());
        var opsTools = opsMeta.GetProperty("allowedTools").EnumerateArray().Select(x => x.GetProperty("name").GetString()).ToList();
        Assert.Contains("list_my_pending_approvals", opsTools);
        Assert.Contains("search_form_templates", opsTools);
        Assert.DoesNotContain("approve_or_return_submission_draft", opsTools);
        Assert.DoesNotContain("check_sla_bottlenecks", opsTools);

        var pendingResp = await opsClient.PostAsJsonAsync("/api/v1/copilot/chat", new { message = "Danh sách hồ sơ đang chờ tôi duyệt" });
        Assert.Equal(HttpStatusCode.OK, pendingResp.StatusCode);
        var pendingJson = await pendingResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("list_my_pending_approvals", pendingJson.GetProperty("toolExecuted").GetString());
        Assert.True(pendingJson.GetProperty("table").GetProperty("rows").GetArrayLength() >= 1);

        var searchResp = await opsClient.PostAsJsonAsync("/api/v1/copilot/chat", new { message = "Tìm biểu mẫu động về tạm ứng hoặc lái thử" });
        Assert.Equal(HttpStatusCode.OK, searchResp.StatusCode);
        var searchJson = await searchResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("search_form_templates", searchJson.GetProperty("toolExecuted").GetString());
        Assert.True(searchJson.GetProperty("table").GetProperty("rows").GetArrayLength() >= 1);

        var opsDeniedSla = await opsClient.PostAsJsonAsync("/api/v1/copilot/chat", new { message = "Kiểm tra điểm nghẽn SLA và hồ sơ quá hạn" });
        Assert.Equal(HttpStatusCode.Forbidden, opsDeniedSla.StatusCode);

        var opsDeniedApprove = await opsClient.PostAsJsonAsync("/api/v1/copilot/chat", new { message = "Phê duyệt hồ sơ SUB-2026-0001 đạt yêu cầu" });
        Assert.Equal(HttpStatusCode.Forbidden, opsDeniedApprove.StatusCode);

        // 3. Quản lý duyệt can check SLA bottlenecks
        var slaResp = await approverClient.PostAsJsonAsync("/api/v1/copilot/chat", new { message = "Kiểm tra điểm nghẽn SLA và hồ sơ quá hạn" });
        Assert.Equal(HttpStatusCode.OK, slaResp.StatusCode);
        var slaJson = await slaResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("check_sla_bottlenecks", slaJson.GetProperty("toolExecuted").GetString());
        Assert.True(slaJson.GetProperty("table").GetProperty("rows").GetArrayLength() >= 1);

        // 4. Confirm-Before-Write Approval on SUB-2026-0001
        using (var scope = _factory.Services.CreateScope())
        {
            var sub = await scope.ServiceProvider.GetRequiredService<AppDbContext>().FormSubmissions
                .FirstAsync(s => s.SubmissionCode == "SUB-2026-0001");
            Assert.Equal("Pending", sub.Status);
        }

        var draftApprove = await approverClient.PostAsJsonAsync("/api/v1/copilot/chat", new { message = "Phê duyệt hồ sơ SUB-2026-0001 đạt yêu cầu" });
        Assert.Equal(HttpStatusCode.OK, draftApprove.StatusCode);
        var draftJson = await draftApprove.Content.ReadFromJsonAsync<JsonElement>();
        var actionId = draftJson.GetProperty("pendingAction").GetProperty("actionId").GetString()!;
        Assert.False(string.IsNullOrWhiteSpace(actionId));

        // Verify DB has NOT been mutated before Confirm Card click
        using (var scope = _factory.Services.CreateScope())
        {
            var sub = await scope.ServiceProvider.GetRequiredService<AppDbContext>().FormSubmissions
                .FirstAsync(s => s.SubmissionCode == "SUB-2026-0001");
            Assert.Equal("Pending", sub.Status);
        }

        var confResp = await approverClient.PostAsync($"/api/v1/copilot/confirm/{actionId}", null);
        Assert.Equal(HttpStatusCode.OK, confResp.StatusCode);
        var confJson = await confResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("approve_or_return_submission_draft", confJson.GetProperty("toolExecuted").GetString());
        Assert.Equal("SUB-2026-0001", confJson.GetProperty("entityCode").GetString());

        using (var scope = _factory.Services.CreateScope())
        {
            var sub = await scope.ServiceProvider.GetRequiredService<AppDbContext>().FormSubmissions
                .FirstAsync(s => s.SubmissionCode == "SUB-2026-0001");
            Assert.Equal("Approved", sub.Status);
        }

        // 5. Cancel flow keeps SUB-2026-0006 untouched
        var draftCancel = await approverClient.PostAsJsonAsync("/api/v1/copilot/chat", new { message = "Trả lại hồ sơ SUB-2026-0006 yêu cầu bổ sung" });
        Assert.Equal(HttpStatusCode.OK, draftCancel.StatusCode);
        var cancelActionId = (await draftCancel.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("pendingAction").GetProperty("actionId").GetString()!;

        var cancelResp = await approverClient.PostAsync($"/api/v1/copilot/cancel/{cancelActionId}", null);
        Assert.Equal(HttpStatusCode.OK, cancelResp.StatusCode);

        using (var scope = _factory.Services.CreateScope())
        {
            var sub6 = await scope.ServiceProvider.GetRequiredService<AppDbContext>().FormSubmissions
                .FirstAsync(s => s.SubmissionCode == "SUB-2026-0006");
            Assert.Equal("Pending", sub6.Status);
        }
    }
}
