using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using MiniForm.Data;
using MiniForm.Models;
using MiniForm.Services;
using Serilog;
using VinaCore.Core;

JwtSecurityTokenHandler.DefaultMapInboundClaims = false;
AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
FleetObs.ConfigureLogger("miniform");

var builder = WebApplication.CreateBuilder(args);
builder.Host.UseSerilog();
builder.WebHost.UseUrls($"http://0.0.0.0:{Environment.GetEnvironmentVariable("PORT") ?? "8080"}");

var conn = Environment.GetEnvironmentVariable("CONNECTION_STRING")
    ?? builder.Configuration.GetConnectionString("DefaultConnection") ?? "Data Source=miniform.db";
builder.Services.AddDbContext<AppDbContext>(o =>
{
    if (DbUtil.IsPostgres(conn)) o.UseNpgsql(DbUtil.ToNpgsql(conn));
    else o.UseSqlite(conn);
});
builder.Services.AddScoped<ITenantContext, TenantContext>();
builder.Services.AddScoped<IFormService, FormService>();
builder.Services.AddScoped<IFormExportService, FormExportService>();
builder.Services.AddScoped<IMasterAndBiService, MasterAndBiService>();
builder.Services.AddMiniFormVinaPlatform(conn);
builder.Services.AddSingleton<StartupSeedState>();
builder.Services.AddHostedService<SlaEscalationWorker>();

var ssoAuthority = Environment.GetEnvironmentVariable("SSO_AUTHORITY") ?? "https://minisso.onrender.com";
var ssoClientSecret = Environment.GetEnvironmentVariable("SSO_CLIENT_SECRET") ?? "service-secret-demo";
builder.Services.AddHttpClient();
builder.Services.AddRateLimiter(opts =>
{
    opts.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    opts.AddFixedWindowLimiter("public-submit", o =>
    {
        o.PermitLimit = 30;
        o.Window = TimeSpan.FromMinutes(1);
        o.QueueLimit = 0;
    });
});
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.Authority = ssoAuthority;
    o.RequireHttpsMetadata = ssoAuthority.StartsWith("https");
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true, ValidIssuer = ssoAuthority,
        ValidateAudience = false, ValidateLifetime = true, NameClaimType = "name", RoleClaimType = "role"
    };
    o.Events = new JwtBearerEvents
    {
        OnMessageReceived = ctx =>
        {
            var auth = ctx.Request.Headers.Authorization.ToString();
            if (string.IsNullOrWhiteSpace(auth) && string.IsNullOrEmpty(ctx.Token)
                && ctx.Request.Cookies.TryGetValue("vc_access_token", out var cookieToken)
                && !string.IsNullOrWhiteSpace(cookieToken))
            {
                ctx.Token = cookieToken;
            }
            return Task.CompletedTask;
        }
    };
});
builder.Services.AddAuthorization();
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
    o.KnownNetworks.Clear();
    o.KnownProxies.Clear();
});
builder.Services.AddFleetObs();

var app = builder.Build();
app.UseForwardedHeaders();

// Non-blocking background DB initialization & seeding so /healthz returns 200 OK immediately on cold-start
var seedState = app.Services.GetRequiredService<StartupSeedState>();
_ = Task.Run(async () =>
{
    try
    {
        using var scope = app.Services.CreateScope();
        await Seeder.SeedAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>());
        seedState.MarkReady();
        Log.Information("MiniForm background DB migration & seeding completed.");
    }
    catch (Exception ex)
    {
        seedState.MarkFailed(ex);
        Log.Error(ex, "MiniForm background DB seeding failed.");
    }
});

app.UseFleetObs();
FleetObs.ReportLicense(ssoAuthority, "miniform");
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

static string ActorOf(ClaimsPrincipal u) =>
    u.FindFirst("email")?.Value ?? u.Identity?.Name ?? u.FindFirst("sub")?.Value ?? "admin";

// Healthcheck responds immediately without waiting for DB seed
app.MapGet("/healthz", () => Results.Ok(new { status = "ok", seeded = seedState.IsReady }));

// Ensure API requests wait briefly if background initial migration is still finishing
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Path.StartsWithSegments("/api") && !ctx.Request.Path.StartsWithSegments("/api/auth/config"))
        await seedState.WaitReadyAsync(ctx.RequestAborted);
    await next();
});

app.MapGet("/api/auth/config", () => Results.Ok(new { app = "miniform", ssoAuthority }));

app.MapPost("/api/auth/login", async (LoginDto dto, HttpContext ctx, IHttpClientFactory hf) =>
{
    var email = (dto.Email ?? "").Trim();
    var password = dto.Password ?? "";
    if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        return Results.BadRequest(new { error = "Vui lòng nhập đầy đủ email và mật khẩu." });

    var tokenUrl = $"{ssoAuthority.TrimEnd('/')}/oauth/token";
    var http = hf.CreateClient();
    http.Timeout = TimeSpan.FromSeconds(35);

    HttpResponseMessage? resp = null;
    string body = "";
    for (int attempt = 0; attempt < 2; attempt++)
    {
        try
        {
            using var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "password",
                ["client_id"] = "fleet-service",
                ["client_secret"] = ssoClientSecret,
                ["username"] = email,
                ["password"] = password,
                ["scope"] = "openid profile email roles"
            });
            resp = await http.PostAsync(tokenUrl, form, ctx.RequestAborted);
            body = await resp.Content.ReadAsStringAsync(ctx.RequestAborted);
            if ((int)resp.StatusCode is 502 or 503 or 504 && attempt == 0)
            {
                resp.Dispose();
                await Task.Delay(2000, ctx.RequestAborted);
                continue;
            }
            break;
        }
        catch (Exception) when (attempt == 0 && !ctx.RequestAborted.IsCancellationRequested)
        {
            await Task.Delay(2000, ctx.RequestAborted);
        }
        catch (Exception ex)
        {
            return Results.Json(new { error = $"Không kết nối được máy chủ xác thực SSO: {ex.Message}" }, statusCode: 502);
        }
    }

    if (resp is null)
        return Results.Json(new { error = "Không kết nối được máy chủ xác thực SSO. Vui lòng thử lại." }, statusCode: 502);

    using (resp)
    {
        if (!resp.IsSuccessStatusCode)
        {
            if ((int)resp.StatusCode is 400 or 401 or 403)
                return Results.Json(new { error = "Email hoặc mật khẩu không đúng." }, statusCode: 401);
            return Results.Json(new { error = $"Máy chủ SSO trả về lỗi ({(int)resp.StatusCode}). Vui lòng thử lại." }, statusCode: 502);
        }

        string? accessToken = null;
        int expiresIn = 28800;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("access_token", out var at)) accessToken = at.GetString();
            if (doc.RootElement.TryGetProperty("expires_in", out var ex) && ex.TryGetInt32(out var secs) && secs > 0) expiresIn = secs;
        }
        catch { }

        if (string.IsNullOrWhiteSpace(accessToken))
            return Results.Json(new { error = "Phản hồi từ máy chủ SSO không hợp lệ." }, statusCode: 502);

        ctx.Response.Cookies.Append("vc_access_token", accessToken, new CookieOptions
        {
            HttpOnly = true, SameSite = SameSiteMode.Lax, Secure = ctx.Request.IsHttps,
            Path = "/", MaxAge = TimeSpan.FromSeconds(expiresIn)
        });

        return Results.Ok(new { access_token = accessToken, token_type = "Bearer", email });
    }
}).AllowAnonymous();

app.MapPost("/api/auth/logout", (HttpContext ctx) =>
{
    ctx.Response.Cookies.Delete("vc_access_token", new CookieOptions
    {
        HttpOnly = true, SameSite = SameSiteMode.Lax, Secure = ctx.Request.IsHttps, Path = "/"
    });
    return Results.Ok(new { ok = true });
}).AllowAnonymous();

app.MapGet("/api/auth/session", (ClaimsPrincipal u) =>
{
    var authenticated = u.Identity?.IsAuthenticated == true;
    if (!authenticated)
        return Results.Ok(new { authenticated = false, name = (string?)null, email = (string?)null, roles = Array.Empty<string>() });
    var name = u.Identity?.Name ?? u.FindFirst("name")?.Value ?? u.FindFirst("sub")?.Value;
    var email = u.FindFirst("email")?.Value;
    var roles = u.FindAll("role").Select(c => c.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    return Results.Ok(new { authenticated = true, name, email, roles });
}).AllowAnonymous();

app.MapGet("/api/whoami", (ClaimsPrincipal u) => Results.Ok(new
{
    app = "miniform",
    sub = u.FindFirst("sub")?.Value, name = u.Identity?.Name ?? u.FindFirst("name")?.Value,
    email = u.FindFirst("email")?.Value, tenant = u.FindFirst("tenant")?.Value,
    roles = u.FindAll("role").Select(c => c.Value)
})).RequireAuthorization();

// Tenant context binding — strictly require authenticated user to switch tenant via header/cookie
app.Use(async (ctx, next) =>
{
    if (ctx.User.Identity?.IsAuthenticated == true)
    {
        var key = ctx.Request.Headers["X-Api-Key"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(key)) ctx.Request.Cookies.TryGetValue(TenantContext.CookieName, out key);
        if (!string.IsNullOrWhiteSpace(key))
        {
            using var lookup = app.Services.CreateScope();
            var ldb = lookup.ServiceProvider.GetRequiredService<AppDbContext>();
            var org = await ldb.Orgs.FirstOrDefaultAsync(o => o.ApiKey == key && o.IsActive);
            if (org != null) ctx.RequestServices.GetRequiredService<ITenantContext>().OrgId = org.Id;
        }
    }
    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();

// ===== Quản lý Biểu mẫu động & Phiên bản =====
app.MapGet("/api/forms/dashboard", async (IFormService svc) => Results.Ok(await svc.DashboardAsync())).RequireAuthorization();
app.MapGet("/api/forms", async (string? status, string? q, int? page, int? pageSize, IFormService svc) =>
    Results.Ok(await svc.ListFormsAsync(status, q, page ?? 1, pageSize ?? 50))).RequireAuthorization();
app.MapGet("/api/forms/{id:long}", async (long id, IFormService svc) =>
{
    var f = await svc.GetFormAsync(id);
    return f is null ? Results.NotFound(new { error = "Không thấy biểu mẫu." }) : Results.Ok(f);
}).RequireAuthorization();
app.MapGet("/api/forms/{id:long}/versions", async (long id, IFormService svc) =>
{
    var v = await svc.GetFormVersionsAsync(id);
    return v is null ? Results.NotFound(new { error = "Không thấy biểu mẫu." }) : Results.Ok(v);
}).RequireAuthorization();
app.MapPost("/api/forms", async (CreateDynamicFormDto dto, ClaimsPrincipal u, IFormService svc) =>
{
    try { return Results.Ok(await svc.CreateFormAsync(dto, ActorOf(u))); }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
}).RequireAuthorization();
app.MapPut("/api/forms/{id:long}", async (long id, UpdateDynamicFormDto dto, ClaimsPrincipal u, IFormService svc) =>
{
    var f = await svc.UpdateFormAsync(id, dto, ActorOf(u));
    return f is null ? Results.NotFound(new { error = "Không thấy biểu mẫu." }) : Results.Ok(f);
}).RequireAuthorization();
app.MapPost("/api/forms/{id:long}/publish", async (long id, ClaimsPrincipal u, IFormService svc) =>
{
    var f = await svc.PublishFormAsync(id, ActorOf(u));
    return f is null ? Results.NotFound(new { error = "Không thấy biểu mẫu." }) : Results.Ok(f);
}).RequireAuthorization();
app.MapPost("/api/forms/{id:long}/suspend", async (long id, IFormService svc) =>
{
    var f = await svc.SuspendFormAsync(id);
    return f is null ? Results.NotFound(new { error = "Không thấy biểu mẫu." }) : Results.Ok(f);
}).RequireAuthorization();
app.MapPost("/api/forms/{id:long}/archive", async (long id, IFormService svc) =>
{
    var f = await svc.ArchiveFormAsync(id);
    return f is null ? Results.NotFound(new { error = "Không thấy biểu mẫu." }) : Results.Ok(f);
}).RequireAuthorization();
app.MapGet("/api/forms/{id:long}/export-csv", async (long id, IFormService svc) =>
{
    var exp = await svc.ExportFormCsvAsync(id);
    return exp is null ? Results.NotFound(new { error = "Không thấy biểu mẫu." }) : Results.File(exp.Value.Content, "text/csv; charset=utf-8", exp.Value.FileName);
}).RequireAuthorization();

// ===== Xuất Excel (.xlsx) & In Báo cáo / Phiếu PDF (PdfSharpCore) =====
app.MapGet("/api/v1/export/forms.xlsx", async (IFormExportService exp, CancellationToken ct) =>
{
    var file = await exp.ExportFormsExcelAsync(ct);
    return Results.File(file.Content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", file.FileName);
}).RequireAuthorization();

app.MapGet("/api/v1/export/forms/{id:long}/summary.pdf", async (long id, IFormExportService exp, CancellationToken ct) =>
{
    var file = await exp.ExportFormSummaryPdfAsync(id, ct);
    return file is null
        ? Results.NotFound(new { error = "Không thấy biểu mẫu." })
        : Results.File(file.Value.Content, "application/pdf", file.Value.FileName);
}).RequireAuthorization();

app.MapGet("/api/v1/export/submissions/{id:long}/form.pdf", async (long id, IFormExportService exp, CancellationToken ct) =>
{
    var file = await exp.ExportSubmissionPdfAsync(id, ct);
    return file is null
        ? Results.NotFound(new { error = "Không thấy hồ sơ." })
        : Results.File(file.Value.Content, "application/pdf", file.Value.FileName);
}).RequireAuthorization();

app.MapGet("/api/v1/export/templates/{id:long}/ledger.pdf", async (long id, IFormExportService exp, CancellationToken ct) =>
{
    var file = await exp.ExportTemplateLedgerPdfAsync(id, ct);
    return file is null
        ? Results.NotFound(new { error = "Không thấy dải phôi." })
        : Results.File(file.Value.Content, "application/pdf", file.Value.FileName);
}).RequireAuthorization();

app.MapGet("/api/v1/export/bi.pdf", async (IFormExportService exp, CancellationToken ct) =>
{
    var file = await exp.ExportBiOverviewPdfAsync(ct);
    return Results.File(file.Content, "application/pdf", file.FileName);
}).RequireAuthorization();

app.MapPost("/api/v1/export/table.xlsx", (TableExportDto dto, IFormExportService exp) =>
{
    var file = exp.ExportTableExcel(dto);
    return Results.File(file.Content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", file.FileName);
}).RequireAuthorization();

app.MapPost("/api/v1/export/table.pdf", (TableExportDto dto, IFormExportService exp) =>
{
    var file = exp.ExportTablePdf(dto);
    return Results.File(file.Content, "application/pdf", file.FileName);
}).RequireAuthorization();

// ===== Public Shareable Form Routes (AllowAnonymous, rate-limited) =====
app.MapGet("/api/public/forms/{slug}", async (string slug, IFormService svc) =>
{
    var f = await svc.GetPublicFormAsync(slug);
    return f is null ? Results.NotFound(new { error = "Biểu mẫu không tồn tại hoặc chưa phát hành." }) : Results.Ok(f);
}).AllowAnonymous();

app.MapPost("/api/public/forms/{slug}/submit", async (string slug, SubmitFormDto dto, IFormService svc) =>
{
    try
    {
        var r = await svc.SubmitPublicFormAsync(slug, dto);
        return r is null ? Results.NotFound(new { error = "Biểu mẫu không tồn tại hoặc chưa phát hành." }) : Results.Ok(r);
    }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
}).AllowAnonymous().RequireRateLimiting("public-submit");

app.MapGet("/api/public/submissions/track/{code}", async (string code, IFormService svc) =>
{
    var r = await svc.TrackPublicSubmissionAsync(code);
    return r is null ? Results.NotFound(new { error = "Không tìm thấy mã hồ sơ." }) : Results.Ok(r);
}).AllowAnonymous();

app.MapPost("/api/public/submissions/{code}/resubmit", async (string code, ResubmitDto dto, IFormService svc) =>
{
    try
    {
        var r = await svc.ResubmitPublicSubmissionAsync(code, dto.Data ?? new(), dto.Note);
        return r is null ? Results.NotFound(new { error = "Không tìm thấy mã hồ sơ." }) : Results.Ok(r);
    }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
}).AllowAnonymous().RequireRateLimiting("public-submit");

// ===== Hồ sơ nộp & Luồng Phê duyệt Đa cấp =====
app.MapGet("/api/submissions", async (long? formId, string? status, string? q, int? page, int? pageSize, string? inboxFor, IFormService svc) =>
    Results.Ok(await svc.ListSubmissionsAsync(formId, status, q, page ?? 1, pageSize ?? 50, inboxFor))).RequireAuthorization();

app.MapGet("/api/submissions/{id:long}", async (long id, IFormService svc) =>
{
    var s = await svc.GetSubmissionAsync(id);
    return s is null ? Results.NotFound(new { error = "Không thấy hồ sơ." }) : Results.Ok(s);
}).RequireAuthorization();

app.MapPost("/api/submissions/{id:long}/review", async (long id, ReviewSubmissionDto dto, ClaimsPrincipal u, IFormService svc) =>
{
    try
    {
        var s = await svc.ReviewSubmissionAsync(id, dto, ActorOf(u));
        return s is null ? Results.NotFound(new { error = "Không thấy hồ sơ." }) : Results.Ok(s);
    }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
}).RequireAuthorization();

app.MapPost("/api/submissions/{id:long}/act", async (long id, SubmissionActionDto dto, ClaimsPrincipal u, IFormService svc) =>
{
    try
    {
        var s = await svc.ActSubmissionAsync(id, dto, ActorOf(u));
        return s is null ? Results.NotFound(new { error = "Không thấy hồ sơ." }) : Results.Ok(s);
    }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
}).RequireAuthorization();

app.MapGet("/api/submissions/{id:long}/revisions", async (long id, IFormService svc) =>
{
    var revs = await svc.GetSubmissionRevisionsAsync(id);
    return revs is null ? Results.NotFound(new { error = "Không thấy hồ sơ." }) : Results.Ok(revs);
}).RequireAuthorization();

app.MapPost("/api/v1/workflows/sla-sweep", async (ClaimsPrincipal u, IFormService svc) =>
    Results.Ok(await svc.SweepSlaEscalationsAsync(ActorOf(u), allOrgs: false))).RequireAuthorization();

// ===== Organizations & Switch Tenant =====
app.MapGet("/api/orgs", async (AppDbContext db, ITenantContext tc) =>
{
    var orgs = await db.Orgs.OrderBy(o => o.CreatedAt)
        .Select(o => new { o.Id, o.OrgCode, o.Name, o.TaxCode, o.PlanTier, o.MonthlySubQuota, o.IsActive, o.ApiKey, o.CreatedAt, current = o.Id == tc.OrgId })
        .ToListAsync();
    return Results.Ok(new { currentOrgId = tc.OrgId, items = orgs });
}).RequireAuthorization();

app.MapPost("/api/orgs/register", async (RegisterOrgDto dto, AppDbContext db) =>
{
    if (string.IsNullOrWhiteSpace(dto.Name)) return Results.BadRequest(new { error = "Cần Name." });
    var org = new Org
    {
        OrgCode = "ORG-" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant(),
        Name = dto.Name.Trim(),
        ApiKey = "frm_" + Guid.NewGuid().ToString("N")
    };
    db.Orgs.Add(org); await db.SaveChangesAsync();
    return Results.Ok(new { orgId = org.Id, apiKey = org.ApiKey });
}).RequireAuthorization();

// ===== Quản lý Phôi / Ấn chỉ =====
app.MapPost("/api/templates", async (RegisterTemplateDto dto, IFormService svc) =>
{
    if (string.IsNullOrWhiteSpace(dto.TemplateNo) || string.IsNullOrWhiteSpace(dto.Symbol))
        return Results.BadRequest(new { error = "Cần TemplateNo và Symbol." });
    try { return Results.Ok(await svc.RegisterAsync(dto)); }
    catch (InvalidOperationException ex) { return Results.Conflict(new { error = ex.Message }); }
}).RequireAuthorization();

app.MapGet("/api/templates", async (string? q, int? page, int? pageSize, IFormService svc) =>
    Results.Ok(await svc.ListAsync(q, page ?? 1, pageSize ?? 50))).RequireAuthorization();

app.MapPost("/api/templates/{id:long}/allocate", async (long id, AllocateDto dto, IFormService svc) =>
{
    try
    {
        var r = await svc.AllocateAsync(id, dto.RefNo);
        return r is null ? Results.NotFound(new { id, error = "Không thấy template." }) : Results.Ok(r);
    }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
}).RequireAuthorization();

app.MapPost("/api/templates/{id:long}/cancel/{no:long}", async (long id, long no, CancelDto dto, ClaimsPrincipal u, IFormService svc) =>
{
    var r = await svc.CancelAsync(id, no, dto.Reason, ActorOf(u), dto.ReplacedBySerial);
    return r is null ? Results.NotFound(new { id, no, error = "Không thấy số phôi." }) : Results.Ok(r);
}).RequireAuthorization();

app.MapGet("/api/templates/{id:long}/report", async (long id, IFormService svc) =>
{
    var r = await svc.ReportAsync(id);
    return r is null ? Results.NotFound(new { id }) : Results.Ok(r);
}).RequireAuthorization();

// URGENT SECURITY FIX: RequireAuthorization() on /api/import/form-templates
app.MapPost("/api/import/form-templates", async (List<ImportFormTplDto> rows, IFormService svc, AppDbContext db, ITenantContext tc) =>
{
    if (rows == null || rows.Count == 0) return Results.BadRequest(new { error = "Không có dữ liệu." });
    int added = 0, skipped = 0;
    var orgId = tc.OrgId;
    foreach (var row in rows)
    {
        if (string.IsNullOrWhiteSpace(row.TemplateNo) || string.IsNullOrWhiteSpace(row.Symbol)) { skipped++; continue; }
        var exists = db.Templates.Any(t => t.OrgId == orgId && t.TemplateNo == row.TemplateNo.Trim() && t.Symbol == row.Symbol.Trim());
        if (exists) { skipped++; continue; }
        try { await svc.RegisterAsync(new RegisterTemplateDto(row.TemplateNo.Trim(), row.Symbol.Trim(), row.FromNo, row.ToNo)); added++; }
        catch (InvalidOperationException) { skipped++; }
    }
    return Results.Ok(new { added, skipped, total = added + skipped });
}).RequireAuthorization();

// ===== Master Data CRUD & BI Reports (/api/v1/...) =====
app.MapGet("/api/v1/masters/categories", async (string? q, int? page, int? pageSize, IMasterAndBiService m) =>
    Results.Ok(await m.ListCategoriesAsync(q, page ?? 1, pageSize ?? 15))).RequireAuthorization();
app.MapPost("/api/v1/masters/categories", async (FormCategoryDto dto, IMasterAndBiService m) =>
{
    try { return Results.Ok(await m.UpsertCategoryAsync(null, dto)); }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
}).RequireAuthorization();
app.MapPut("/api/v1/masters/categories/{id:long}", async (long id, FormCategoryDto dto, IMasterAndBiService m) =>
{
    try { return Results.Ok(await m.UpsertCategoryAsync(id, dto)); }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
}).RequireAuthorization();
app.MapDelete("/api/v1/masters/categories/{id:long}", async (long id, IMasterAndBiService m) =>
    await m.DeleteCategoryAsync(id) ? Results.Ok(new { ok = true }) : Results.NotFound()).RequireAuthorization();

app.MapGet("/api/v1/masters/org-units", async (string? q, int? page, int? pageSize, IMasterAndBiService m) =>
    Results.Ok(await m.ListOrgUnitsAsync(q, page ?? 1, pageSize ?? 15))).RequireAuthorization();
app.MapPost("/api/v1/masters/org-units", async (OrgUnitDto dto, IMasterAndBiService m) =>
{
    try { return Results.Ok(await m.UpsertOrgUnitAsync(null, dto)); }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
}).RequireAuthorization();
app.MapPut("/api/v1/masters/org-units/{id:long}", async (long id, OrgUnitDto dto, IMasterAndBiService m) =>
{
    try { return Results.Ok(await m.UpsertOrgUnitAsync(id, dto)); }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
}).RequireAuthorization();
app.MapDelete("/api/v1/masters/org-units/{id:long}", async (long id, IMasterAndBiService m) =>
    await m.DeleteOrgUnitAsync(id) ? Results.Ok(new { ok = true }) : Results.NotFound()).RequireAuthorization();

app.MapGet("/api/v1/masters/workflows", async (string? q, int? page, int? pageSize, IMasterAndBiService m) =>
    Results.Ok(await m.ListWorkflowsAsync(q, page ?? 1, pageSize ?? 15))).RequireAuthorization();
app.MapPost("/api/v1/masters/workflows", async (WorkflowDefDto dto, IMasterAndBiService m) =>
{
    try { return Results.Ok(await m.UpsertWorkflowAsync(null, dto)); }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
}).RequireAuthorization();
app.MapPut("/api/v1/masters/workflows/{id:long}", async (long id, WorkflowDefDto dto, IMasterAndBiService m) =>
{
    try { return Results.Ok(await m.UpsertWorkflowAsync(id, dto)); }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
}).RequireAuthorization();
app.MapDelete("/api/v1/masters/workflows/{id:long}", async (long id, IMasterAndBiService m) =>
    await m.DeleteWorkflowAsync(id) ? Results.Ok(new { ok = true }) : Results.NotFound()).RequireAuthorization();

app.MapGet("/api/v1/masters/sla-policies", async (string? q, int? page, int? pageSize, IMasterAndBiService m) =>
    Results.Ok(await m.ListSlaPoliciesAsync(q, page ?? 1, pageSize ?? 15))).RequireAuthorization();
app.MapPost("/api/v1/masters/sla-policies", async (SlaPolicyDto dto, IMasterAndBiService m) =>
{
    try { return Results.Ok(await m.UpsertSlaPolicyAsync(null, dto)); }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
}).RequireAuthorization();
app.MapPut("/api/v1/masters/sla-policies/{id:long}", async (long id, SlaPolicyDto dto, IMasterAndBiService m) =>
{
    try { return Results.Ok(await m.UpsertSlaPolicyAsync(id, dto)); }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
}).RequireAuthorization();
app.MapDelete("/api/v1/masters/sla-policies/{id:long}", async (long id, IMasterAndBiService m) =>
    await m.DeleteSlaPolicyAsync(id) ? Results.Ok(new { ok = true }) : Results.NotFound()).RequireAuthorization();

app.MapGet("/api/v1/masters/organizations", async (string? q, int? page, int? pageSize, IMasterAndBiService m) =>
    Results.Ok(await m.ListOrgsAsync(q, page ?? 1, pageSize ?? 15))).RequireAuthorization();
app.MapPost("/api/v1/masters/organizations", async (OrgDto dto, IMasterAndBiService m) =>
{
    try { return Results.Ok(await m.UpsertOrgAsync(null, dto)); }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
}).RequireAuthorization();
app.MapPut("/api/v1/masters/organizations/{id:guid}", async (Guid id, OrgDto dto, IMasterAndBiService m) =>
{
    try { return Results.Ok(await m.UpsertOrgAsync(id, dto)); }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
}).RequireAuthorization();

app.MapGet("/api/v1/masters/lookups", async (string? q, int? page, int? pageSize, IMasterAndBiService m) =>
    Results.Ok(await m.ListLookupsAsync(q, page ?? 1, pageSize ?? 15))).RequireAuthorization();
app.MapPost("/api/v1/masters/lookups/{code}/items", async (string code, LookupItemDto dto, IMasterAndBiService m) =>
{
    try { return Results.Ok(await m.AddLookupItemAsync(code, dto)); }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
}).RequireAuthorization();

app.MapGet("/api/v1/masters/delegations", async (string? q, int? page, int? pageSize, IMasterAndBiService m) =>
    Results.Ok(await m.ListDelegationsAsync(q, page ?? 1, pageSize ?? 15))).RequireAuthorization();
app.MapPost("/api/v1/masters/delegations", async (DelegationDto dto, IMasterAndBiService m) =>
{
    try { return Results.Ok(await m.UpsertDelegationAsync(null, dto)); }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
}).RequireAuthorization();
app.MapPut("/api/v1/masters/delegations/{id:long}", async (long id, DelegationDto dto, IMasterAndBiService m) =>
{
    try { return Results.Ok(await m.UpsertDelegationAsync(id, dto)); }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
}).RequireAuthorization();

app.MapGet("/api/v1/masters/authority-matrix", async (string? q, int? page, int? pageSize, IMasterAndBiService m) =>
    Results.Ok(await m.ListAuthorityMatricesAsync(q, page ?? 1, pageSize ?? 15))).RequireAuthorization();
app.MapPost("/api/v1/masters/authority-matrix", async (AuthorityMatrixDto dto, IMasterAndBiService m) =>
{
    try { return Results.Ok(await m.UpsertAuthorityMatrixAsync(null, dto)); }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
}).RequireAuthorization();
app.MapPut("/api/v1/masters/authority-matrix/{id:long}", async (long id, AuthorityMatrixDto dto, IMasterAndBiService m) =>
{
    try { return Results.Ok(await m.UpsertAuthorityMatrixAsync(id, dto)); }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
}).RequireAuthorization();
app.MapDelete("/api/v1/masters/authority-matrix/{id:long}", async (long id, IMasterAndBiService m) =>
    await m.DeleteAuthorityMatrixAsync(id) ? Results.Ok(new { ok = true }) : Results.NotFound()).RequireAuthorization();

app.MapGet("/api/v1/masters/webhooks", async (string? q, int? page, int? pageSize, IMasterAndBiService m) =>
    Results.Ok(await m.ListWebhooksAsync(q, page ?? 1, pageSize ?? 15))).RequireAuthorization();
app.MapPost("/api/v1/masters/webhooks", async (WebhookEndpointDto dto, IMasterAndBiService m) =>
{
    try { return Results.Ok(await m.UpsertWebhookAsync(null, dto)); }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
}).RequireAuthorization();
app.MapPut("/api/v1/masters/webhooks/{id:long}", async (long id, WebhookEndpointDto dto, IMasterAndBiService m) =>
{
    try { return Results.Ok(await m.UpsertWebhookAsync(id, dto)); }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
}).RequireAuthorization();
app.MapDelete("/api/v1/masters/webhooks/{id:long}", async (long id, IMasterAndBiService m) =>
    await m.DeleteWebhookAsync(id) ? Results.Ok(new { ok = true }) : Results.NotFound()).RequireAuthorization();
app.MapPost("/api/v1/masters/webhooks/{id:long}/test", async (long id, IMasterAndBiService m) =>
{
    var r = await m.TestTriggerWebhookAsync(id);
    return r is null ? Results.NotFound(new { error = "Không tìm thấy Webhook." }) : Results.Ok(r);
}).RequireAuthorization();

app.MapGet("/api/v1/masters/member-roles", async (string? q, int? page, int? pageSize, IMasterAndBiService m) =>
    Results.Ok(await m.ListMemberRolesAsync(q, page ?? 1, pageSize ?? 15))).RequireAuthorization();
app.MapPost("/api/v1/masters/member-roles", async (MemberRoleDto dto, IMasterAndBiService m) =>
{
    try { return Results.Ok(await m.UpsertMemberRoleAsync(null, dto)); }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
}).RequireAuthorization();
app.MapPut("/api/v1/masters/member-roles/{id:long}", async (long id, MemberRoleDto dto, IMasterAndBiService m) =>
{
    try { return Results.Ok(await m.UpsertMemberRoleAsync(id, dto)); }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
}).RequireAuthorization();
app.MapDelete("/api/v1/masters/member-roles/{id:long}", async (long id, IMasterAndBiService m) =>
    await m.DeleteMemberRoleAsync(id) ? Results.Ok(new { ok = true }) : Results.NotFound()).RequireAuthorization();

app.MapGet("/api/v1/reports/bi", async (DateTime? from, DateTime? to, long? orgUnitId, IMasterAndBiService m) =>
    Results.Ok(await m.GetBiReportAsync(from, to, orgUnitId))).RequireAuthorization();

app.UseVinaCorePlatform();

// React SPA BrowserRouter fallback (handles /f/:slug, /forms, /designer, /masters/*, /reports, etc.)
app.MapFallbackToFile("index.html");

app.Run();

public partial class Program { }

record LoginDto(string? Email, string? Password);
record RegisterOrgDto(string Name);
record ImportFormTplDto(string? TemplateNo, string? Symbol, long FromNo, long ToNo);
record ResubmitDto(Dictionary<string, JsonElement>? Data, string? Note);

sealed class StartupSeedState
{
    private readonly TaskCompletionSource _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public bool IsReady { get; private set; }
    public void MarkReady() { IsReady = true; _tcs.TrySetResult(); }
    public void MarkFailed(Exception ex) { _tcs.TrySetException(ex); }
    public async Task WaitReadyAsync(CancellationToken ct)
    {
        if (IsReady) return;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(20));
        await _tcs.Task.WaitAsync(cts.Token);
    }
}
