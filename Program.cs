using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using MiniForm.Data;
using MiniForm.Models;
using MiniForm.Services;
using Serilog;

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

var ssoAuthority = Environment.GetEnvironmentVariable("SSO_AUTHORITY") ?? "https://minisso.onrender.com";
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.Authority = ssoAuthority;
    o.RequireHttpsMetadata = ssoAuthority.StartsWith("https");
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true, ValidIssuer = ssoAuthority,
        ValidateAudience = false, ValidateLifetime = true, NameClaimType = "name", RoleClaimType = "role"
    };
});
builder.Services.AddAuthorization();
builder.Services.AddFleetObs();

var app = builder.Build();
using (var scope = app.Services.CreateScope())
    await Seeder.SeedAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>());

app.UseFleetObs();
FleetObs.ReportLicense(ssoAuthority, "miniform");
app.UseAuthentication();
app.UseAuthorization();

static string ActorOf(ClaimsPrincipal u) =>
    u.FindFirst("email")?.Value ?? u.Identity?.Name ?? u.FindFirst("sub")?.Value ?? "admin";

app.MapGet("/api/auth/config", () => Results.Ok(new { app = "miniform", ssoAuthority }));

app.MapGet("/api/whoami", (ClaimsPrincipal u) => Results.Ok(new
{
    app = "miniform",
    sub = u.FindFirst("sub")?.Value, name = u.Identity?.Name ?? u.FindFirst("name")?.Value,
    email = u.FindFirst("email")?.Value, tenant = u.FindFirst("tenant")?.Value,
    roles = u.FindAll("role").Select(c => c.Value)
})).RequireAuthorization();

app.Use(async (ctx, next) =>
{
    var key = ctx.Request.Headers["X-Api-Key"].FirstOrDefault();
    if (string.IsNullOrWhiteSpace(key)) ctx.Request.Cookies.TryGetValue(TenantContext.CookieName, out key);
    if (!string.IsNullOrWhiteSpace(key))
    {
        using var lookup = app.Services.CreateScope();
        var ldb = lookup.ServiceProvider.GetRequiredService<AppDbContext>();
        var org = await ldb.Orgs.FirstOrDefaultAsync(o => o.ApiKey == key);
        if (org != null) ctx.RequestServices.GetRequiredService<ITenantContext>().OrgId = org.Id;
    }
    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();
app.MapGet("/healthz", () => "ok");

// ===== Quản lý Biểu mẫu động & Hồ sơ nộp (Dynamic Form Schema Builder → Publish → Public Submission → Review & Export CSV) =====
app.MapGet("/api/forms/dashboard", async (IFormService svc) => Results.Ok(await svc.DashboardAsync())).RequireAuthorization();
app.MapGet("/api/forms", async (string? status, string? q, IFormService svc) => Results.Ok(await svc.ListFormsAsync(status, q))).RequireAuthorization();
app.MapGet("/api/forms/{id:long}", async (long id, IFormService svc) =>
{
    var f = await svc.GetFormAsync(id);
    return f is null ? Results.NotFound(new { error = "Không thấy biểu mẫu." }) : Results.Ok(f);
}).RequireAuthorization();
app.MapPost("/api/forms", async (CreateDynamicFormDto dto, ClaimsPrincipal u, IFormService svc) =>
{
    try { return Results.Ok(await svc.CreateFormAsync(dto, ActorOf(u))); }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
}).RequireAuthorization();
app.MapPut("/api/forms/{id:long}", async (long id, UpdateDynamicFormDto dto, IFormService svc) =>
{
    var f = await svc.UpdateFormAsync(id, dto);
    return f is null ? Results.NotFound(new { error = "Không thấy biểu mẫu." }) : Results.Ok(f);
}).RequireAuthorization();
app.MapPost("/api/forms/{id:long}/publish", async (long id, IFormService svc) =>
{
    var f = await svc.PublishFormAsync(id);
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

// Public Form Endpoints (AllowAnonymous cho người nộp bên ngoài)
app.MapGet("/api/public/forms/{slug}", async (string slug, IFormService svc) =>
{
    var f = await svc.GetPublicFormAsync(slug);
    return f is null ? Results.NotFound(new { error = "Biểu mẫu không tồn tại hoặc chưa phát hành." }) : Results.Ok(f);
});
app.MapPost("/api/public/forms/{slug}/submit", async (string slug, SubmitFormDto dto, IFormService svc) =>
{
    try
    {
        var r = await svc.SubmitPublicFormAsync(slug, dto);
        return r is null ? Results.NotFound(new { error = "Biểu mẫu không tồn tại hoặc chưa phát hành." }) : Results.Ok(r);
    }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
});

app.MapGet("/api/submissions", async (long? formId, string? status, string? q, IFormService svc) =>
    Results.Ok(await svc.ListSubmissionsAsync(formId, status, q))).RequireAuthorization();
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

app.MapGet("/api/orgs", async (AppDbContext db, ITenantContext tc) =>
{
    var orgs = await db.Orgs.OrderBy(o => o.CreatedAt)
        .Select(o => new { o.Id, o.Name, o.ApiKey, o.CreatedAt, current = o.Id == tc.OrgId }).ToListAsync();
    return Results.Ok(new { currentOrgId = tc.OrgId, items = orgs });
}).RequireAuthorization();

// ===== Quản lý phôi/ấn chỉ =====
app.MapPost("/api/templates", async (RegisterTemplateDto dto, IFormService svc) =>
{
    if (string.IsNullOrWhiteSpace(dto.TemplateNo) || string.IsNullOrWhiteSpace(dto.Symbol))
        return Results.BadRequest(new { error = "Cần TemplateNo và Symbol." });
    try { return Results.Ok(await svc.RegisterAsync(dto)); }
    catch (InvalidOperationException ex) { return Results.Conflict(new { error = ex.Message }); }
}).RequireAuthorization();

app.MapGet("/api/templates", async (IFormService svc) => Results.Ok(await svc.ListAsync())).RequireAuthorization();

app.MapPost("/api/templates/{id:long}/allocate", async (long id, AllocateDto dto, IFormService svc) =>
{
    try
    {
        var r = await svc.AllocateAsync(id, dto.RefNo);
        return r is null ? Results.NotFound(new { id, error = "Không thấy template." }) : Results.Ok(r);
    }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
}).RequireAuthorization();

app.MapPost("/api/templates/{id:long}/cancel/{no:long}", async (long id, long no, CancelDto dto, IFormService svc) =>
{
    var r = await svc.CancelAsync(id, no, dto.Reason);
    return r is null ? Results.NotFound(new { id, no, error = "Không thấy số phôi." }) : Results.Ok(r);
}).RequireAuthorization();

app.MapGet("/api/templates/{id:long}/report", async (long id, IFormService svc) =>
{
    var r = await svc.ReportAsync(id);
    return r is null ? Results.NotFound(new { id }) : Results.Ok(r);
}).RequireAuthorization();

app.MapPost("/api/orgs/register", async (RegisterOrgDto dto, AppDbContext db) =>
{
    if (string.IsNullOrWhiteSpace(dto.Name)) return Results.BadRequest(new { error = "Cần Name." });
    var org = new Org { Name = dto.Name.Trim(), ApiKey = "frm_" + Guid.NewGuid().ToString("N") };
    db.Orgs.Add(org); await db.SaveChangesAsync();
    return Results.Ok(new { orgId = org.Id, apiKey = org.ApiKey });
});

// Import dải phôi hóa đơn thật từ thông báo phát hành của HTC (dedupe theo TemplateNo+Symbol)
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
});

app.Run();

record RegisterOrgDto(string Name);
record ImportFormTplDto(string? TemplateNo, string? Symbol, long FromNo, long ToNo);
