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

        var exportResp = await client.GetAsync("/api/v1/consent/export?userId=mf-u1");
        Assert.Equal(HttpStatusCode.OK, exportResp.StatusCode);
        Assert.Contains("hanhchinh@vinacore.vn", await exportResp.Content.ReadAsStringAsync());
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
