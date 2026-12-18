using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MiniForm.Data;
using VinaCore.Core;
using VinaCore.Core.Copilot;

namespace MiniForm.Services;

public static partial class FormCopilotPlatformExtensions
{
    public static IServiceCollection AddMiniFormVinaPlatform(
        this IServiceCollection services,
        string connectionString)
    {
        services.AddHttpContextAccessor();
        services.AddSingleton<IVinaCopilotTool, ListMyPendingApprovalsTool>();
        services.AddSingleton<IVinaCopilotTool, SearchFormTemplatesTool>();
        services.AddSingleton<IVinaCopilotTool, ApproveOrReturnSubmissionDraftTool>();
        services.AddSingleton<IVinaCopilotTool, CheckSlaBottlenecksTool>();

        services.AddVinaCorePlatform(opts =>
        {
            opts.ConnectionString = connectionString;
            opts.SystemCode = "MiniForm";
            opts.Persona = new VinaCopilotPersona(
                BotName: "FormCopilot",
                SystemCode: "MiniForm",
                RoleTitle: "Trợ lý Biểu mẫu Động & Phê duyệt Đa cấp (Vận hành · Hành chính · Quản lý duyệt · Admin)",
                WelcomeMessage: "Xin chào! Tôi là FormCopilot của MiniForm. Tôi có thể liệt kê hồ sơ đang chờ duyệt, tìm biểu mẫu động, phân tích điểm nghẽn SLA và chuẩn bị duyệt/trả lại hồ sơ (luôn có Thẻ Xác Nhận trước khi ghi DB).",
                SuggestedPrompts:
                [
                    "Danh sách hồ sơ đang chờ tôi duyệt",
                    "Tìm biểu mẫu động về tạm ứng hoặc lái thử",
                    "Kiểm tra điểm nghẽn SLA và hồ sơ quá hạn",
                    "Phê duyệt hồ sơ SUB-2026-0001 đạt yêu cầu"
                ],
                SystemInstruction: "Ưu tiên gọi công cụ liệt kê hồ sơ chờ duyệt, tìm biểu mẫu động, kiểm tra điểm nghẽn SLA hoặc chuẩn bị duyệt/trả lại hồ sơ (luôn qua Confirm Card).");
            opts.ResolveActor = ResolveActor;
        });

        return services;
    }

    public static CopilotActorContext ResolveActor(HttpContext http)
    {
        var user = http.User;
        if (user.Identity?.IsAuthenticated == true)
        {
            var uid = user.FindFirstValue("sub")
                ?? user.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? user.FindFirstValue("email")
                ?? user.Identity.Name
                ?? "authenticated-form-user";
            var email = user.FindFirstValue("email") ?? user.FindFirstValue(ClaimTypes.Email);
            var fullName = user.FindFirstValue("name") ?? user.FindFirstValue(ClaimTypes.Name) ?? email ?? uid;

            var roles = user.FindAll(ClaimTypes.Role)
                .Concat(user.FindAll("role"))
                .Concat(user.FindAll("roles"))
                .SelectMany(c => c.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            // Enrich with tenant MemberRoles when email matches an active org role
            if (!string.IsNullOrWhiteSpace(email))
            {
                try
                {
                    using var scope = http.RequestServices.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                    var tenant = http.RequestServices.GetService<ITenantContext>();
                    var orgId = tenant?.OrgId ?? TenantContext.DefaultOrgId;
                    var memberRoles = db.MemberRoles.AsNoTracking()
                        .Where(m => m.OrgId == orgId && m.IsActive && m.UserEmail.ToLower() == email.Trim().ToLower())
                        .Select(m => m.RoleName)
                        .ToList();
                    foreach (var mr in memberRoles)
                    {
                        if (!roles.Contains(mr, StringComparer.OrdinalIgnoreCase))
                        {
                            roles.Add(mr);
                        }
                    }
                }
                catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("[VinaCore] Suppressed error: {0}", ex.Message); }
            }

            if (roles.Count == 0) roles.Add("Vận hành nội bộ");

            return new CopilotActorContext(
                UserId: uid,
                Email: email,
                FullName: fullName,
                Roles: roles,
                TenantId: user.FindFirstValue("tenant_id"),
                IpAddress: http.Connection.RemoteIpAddress?.ToString());
        }

        // Unauthenticated visitors are strictly scoped to Guest (blocked from internal FormCopilot tools)
        return new CopilotActorContext(
            UserId: "guest",
            Email: null,
            FullName: "Khách truy cập",
            Roles: ["Guest"],
            IpAddress: http.Connection.RemoteIpAddress?.ToString());
    }
}

internal static partial class FormCopilotHelper
{
    public static (IServiceScope Scope, Guid OrgId) CreateTenantScope(
        IServiceScopeFactory scopeFactory,
        IHttpContextAccessor? httpAccessor,
        CopilotActorContext actor)
    {
        var scope = scopeFactory.CreateScope();
        var httpTenant = httpAccessor?.HttpContext?.RequestServices.GetService<ITenantContext>();
        var scopedTenant = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        if (httpTenant is not null && httpTenant.OrgId != Guid.Empty)
        {
            scopedTenant.OrgId = httpTenant.OrgId;
        }
        else if (Guid.TryParse(actor.TenantId, out var tid) && tid != Guid.Empty)
        {
            scopedTenant.OrgId = tid;
        }
        return (scope, scopedTenant.OrgId);
    }

    public static string? GetArg(IReadOnlyDictionary<string, object?> args, params string[] keys)
    {
        foreach (var k in keys)
        {
            if (args.TryGetValue(k, out var val) && val is not null)
            {
                var s = val.ToString()?.Trim();
                if (!string.IsNullOrWhiteSpace(s)) return s;
            }
        }
        return null;
    }

    public static string? ExtractSubmissionCode(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = SubCodeRegex().Match(text);
        return m.Success ? m.Value.ToUpperInvariant() : null;
    }

    [GeneratedRegex(@"\bSUB-[A-Z0-9]+(?:-[A-Z0-9]+)+\b", RegexOptions.IgnoreCase)]
    private static partial Regex SubCodeRegex();
}

public sealed class ListMyPendingApprovalsTool(IServiceScopeFactory scopeFactory, IHttpContextAccessor? httpAccessor = null) : IVinaCopilotTool
{
    public string Name => "list_my_pending_approvals";
    public string DisplayName => "Danh sách hồ sơ đang chờ duyệt";
    public string Description => "Liệt kê các hồ sơ biểu mẫu đang chờ phê duyệt, cấp duyệt hiện tại và thời hạn SLA.";
    public CopilotAccessMode AccessMode => CopilotAccessMode.ReadOnly;
    public IReadOnlyList<string> AllowedRoles =>
    [
        "Vận hành nội bộ", "Hành chính", "Quản lý duyệt", "Admin", "SuperAdmin", "Manager", "User",
        "OperationsAgent", "DepartmentApprover", "FinanceController", "ProcessOwner", "SystemTenantAdmin"
    ];
    public IReadOnlyList<string> VietnameseKeywords =>
    [
        "cho duyet", "ho so cho", "can toi duyet", "cho toi duyet", "hop thu",
        "pending approval", "my approvals", "danh sach ho so", "ho so dang cho"
    ];
    public IReadOnlyList<VinaCopilotParameter> Parameters =>
    [
        new("status", "string", "Trạng thái hồ sơ (Pending/Level1Review/Level2Review/Escalated)", false),
        new("query", "string", "Câu hỏi gốc", false)
    ];

    public async Task<CopilotToolResult> ExecuteAsync(
        IReadOnlyDictionary<string, object?> arguments,
        CopilotActorContext actor,
        CancellationToken ct = default)
    {
        var (scope, orgId) = FormCopilotHelper.CreateTenantScope(scopeFactory, httpAccessor, actor);
        using (scope)
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var statusFilter = FormCopilotHelper.GetArg(arguments, "status");

            var pendingSubs = await db.FormSubmissions.AsNoTracking()
                .Where(s => s.OrgId == orgId &&
                    (s.Status == "Pending" || s.Status == "Submitted" || s.Status == "Escalated" ||
                     s.Status == "ReturnedForRevision" || (s.Status.StartsWith("Level") && s.Status.EndsWith("Review"))))
                .OrderByDescending(s => s.Status == "Escalated")
                .ThenBy(s => s.DueAt ?? DateTime.MaxValue)
                .ThenByDescending(s => s.Id)
                .AsNoTracking()
                .ToListAsync(ct);

            if (!string.IsNullOrWhiteSpace(statusFilter))
            {
                pendingSubs = pendingSubs
                    .Where(s => s.Status.Equals(statusFilter, StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }

            var forms = await db.DynamicForms.AsNoTracking()
                .Where(f => f.OrgId == orgId)
                .ToDictionaryAsync(f => f.Id, ct);

            var subIds = pendingSubs.Select(s => s.Id).ToList();
            var tasks = await db.ApprovalTasks.AsNoTracking()
                .Where(t => t.OrgId == orgId && subIds.Contains(t.SubmissionId) && (t.Status == "Pending" || t.Status == "Escalated"))
                .ToListAsync(ct);

            var actorEmail = actor.Email?.Trim();
            var assignedToMeCount = string.IsNullOrWhiteSpace(actorEmail)
                ? 0
                : tasks.Count(t => t.AssignedTo.Equals(actorEmail, StringComparison.OrdinalIgnoreCase));

            var rows = pendingSubs.Take(12).Select(s =>
            {
                forms.TryGetValue(s.FormId, out var form);
                var activeTask = tasks.FirstOrDefault(t => t.SubmissionId == s.Id);
                var stepInfo = activeTask is not null
                    ? $"B{s.CurrentStepNo}/{s.TotalSteps} · {activeTask.AssignedTo}"
                    : $"Bước {s.CurrentStepNo}/{s.TotalSteps}";
                var dueStr = s.DueAt.HasValue ? s.DueAt.Value.ToString("dd/MM HH:mm") : "—";
                return (IReadOnlyList<string>)
                [
                    s.SubmissionCode,
                    form?.Title ?? form?.Code ?? "—",
                    s.SubmitterName,
                    s.Status,
                    stepInfo,
                    dueStr
                ];
            }).ToList();

            var escalatedCnt = pendingSubs.Count(s => s.Status == "Escalated");
            var meNote = assignedToMeCount > 0 ? $" (trong đó {assignedToMeCount} tác vụ gán trực tiếp cho {actorEmail})" : string.Empty;

            return new CopilotToolResult(
                Summary: $"Hộp thư phê duyệt MiniForm hiện có {pendingSubs.Count} hồ sơ đang chờ xử lý{meNote}, gồm {escalatedCnt} hồ sơ đã leo thang SLA.",
                Table: new CopilotTableData("Hồ sơ biểu mẫu đang chờ duyệt", ["Mã hồ sơ", "Biểu mẫu", "Người nộp", "Trạng thái", "Bước / Người duyệt", "Hạn SLA"], rows),
                ExportLinks:
                [
                    new CopilotExportLink("Xuất Excel Biểu mẫu", "xlsx", "/api/v1/export/forms.xlsx"),
                    new CopilotExportLink("In PDF Báo cáo BI & SLA", "pdf", "/api/v1/export/bi.pdf")
                ]);
        }
    }
}

public sealed class SearchFormTemplatesTool(IServiceScopeFactory scopeFactory, IHttpContextAccessor? httpAccessor = null) : IVinaCopilotTool
{
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "tim", "bieu", "mau", "dong", "ve", "hoac", "va", "cua", "cho", "toi", "xem",
        "danh", "sach", "cac", "he", "thong", "search", "form", "forms", "template", "templates"
    };

    public string Name => "search_form_templates";
    public string DisplayName => "Tìm kiếm biểu mẫu động & dải phôi";
    public string Description => "Tìm nhanh các biểu mẫu động đã phát hành/nháp, link công khai /f/:slug và thông tin phôi ấn chỉ.";
    public CopilotAccessMode AccessMode => CopilotAccessMode.ReadOnly;
    public IReadOnlyList<string> AllowedRoles =>
    [
        "Vận hành nội bộ", "Hành chính", "Quản lý duyệt", "Admin", "SuperAdmin", "Manager", "User",
        "OperationsAgent", "DepartmentApprover", "FinanceController", "ProcessOwner", "SystemTenantAdmin"
    ];
    public IReadOnlyList<string> VietnameseKeywords =>
    [
        "tim bieu mau", "bieu mau dong", "bieu mau", "mau don", "search form",
        "form template", "danh muc bieu mau", "link cong khai", "dai phoi"
    ];
    public IReadOnlyList<VinaCopilotParameter> Parameters =>
    [
        new("keyword", "string", "Từ khóa tìm kiếm biểu mẫu", false),
        new("query", "string", "Câu hỏi gốc", false)
    ];

    public async Task<CopilotToolResult> ExecuteAsync(
        IReadOnlyDictionary<string, object?> arguments,
        CopilotActorContext actor,
        CancellationToken ct = default)
    {
        var (scope, orgId) = FormCopilotHelper.CreateTenantScope(scopeFactory, httpAccessor, actor);
        using (scope)
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var queryText = FormCopilotHelper.GetArg(arguments, "query") ?? string.Empty;
            var explicitKw = FormCopilotHelper.GetArg(arguments, "keyword");

            var allForms = await db.DynamicForms.AsNoTracking()
                .Where(f => f.OrgId == orgId)
                .OrderByDescending(f => f.Status == "Published")
                .ThenBy(f => f.Code)
                .ToListAsync(ct);

            var searchInput = !string.IsNullOrWhiteSpace(explicitKw) ? explicitKw : queryText;
            var tokens = VinaVietnameseIntentRouter.Normalize(searchInput)
                .Split([' ', ',', '.', ';', '/', '-'], StringSplitOptions.RemoveEmptyEntries)
                .Where(t => t.Length >= 2 && !StopWords.Contains(t))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var matched = allForms;
            if (tokens.Count > 0)
            {
                var filtered = allForms.Where(f =>
                {
                    var hay = VinaVietnameseIntentRouter.Normalize($"{f.Code} {f.Title} {f.Category} {f.Description} {f.PublicSlug}");
                    return tokens.Any(tok => hay.Contains(tok, StringComparison.OrdinalIgnoreCase));
                }).ToList();

                if (filtered.Count > 0) matched = filtered;
            }

            var display = matched.Take(10).ToList();
            var rows = display.Select(f => (IReadOnlyList<string>)
            [
                f.Code,
                f.Title,
                f.Category,
                f.Status,
                $"/f/{f.PublicSlug}",
                $"v{f.Version}"
            ]).ToList();

            var activeTpls = await db.Templates.AsNoTracking().CountAsync(t => t.OrgId == orgId && t.Status == "Active", ct);

            return new CopilotToolResult(
                Summary: $"Tìm thấy {matched.Count} biểu mẫu động (hiện {display.Count} mục phù hợp nhất) cùng {activeTpls} dải số phôi đang hoạt động.",
                Table: new CopilotTableData("Danh mục Biểu mẫu động MiniForm", ["Mã", "Tiêu đề", "Nhóm", "Trạng thái", "Link công khai", "Phiên bản"], rows),
                ExportLinks:
                [
                    new CopilotExportLink("Xuất Excel Biểu mẫu", "xlsx", "/api/v1/export/forms.xlsx")
                ]);
        }
    }
}

public sealed class ApproveOrReturnSubmissionDraftTool(IServiceScopeFactory scopeFactory, IHttpContextAccessor? httpAccessor = null) : IVinaCopilotTool
{
    public string Name => "approve_or_return_submission_draft";
    public string DisplayName => "Phê duyệt / Trả lại hồ sơ (Nháp xác nhận)";
    public string Description => "Thực thi phê duyệt (Approve), yêu cầu bổ sung (ReturnForRevision) hoặc từ chối (Reject) hồ sơ biểu mẫu (luôn qua Confirm Card trước khi ghi DB).";
    public CopilotAccessMode AccessMode => CopilotAccessMode.Mutating;
    public IReadOnlyList<string> AllowedRoles =>
    [
        "Quản lý duyệt", "Admin", "SuperAdmin", "Manager",
        "DepartmentApprover", "FinanceController", "ProcessOwner", "SystemTenantAdmin"
    ];
    public IReadOnlyList<string> VietnameseKeywords =>
    [
        "phe duyet", "duyet ho so", "tra lai", "yeu cau bo sung", "tu choi ho so",
        "approve submission", "return submission", "xet duyet", "duyet don"
    ];
    public IReadOnlyList<VinaCopilotParameter> Parameters =>
    [
        new("submissionCode", "string", "Mã hồ sơ cần xử lý (vd: SUB-2026-0001)", false),
        new("action", "string", "Hành động: Approve | ReturnForRevision | Reject", false, ["Approve", "ReturnForRevision", "Reject"]),
        new("note", "string", "Ghi chú phê duyệt hoặc lý do trả lại", false),
        new("query", "string", "Nội dung câu lệnh gốc", false)
    ];

    public async Task<CopilotToolResult> ExecuteAsync(
        IReadOnlyDictionary<string, object?> arguments,
        CopilotActorContext actor,
        CancellationToken ct = default)
    {
        var (scope, orgId) = FormCopilotHelper.CreateTenantScope(scopeFactory, httpAccessor, actor);
        using (scope)
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var formSvc = scope.ServiceProvider.GetRequiredService<IFormService>();

            var queryText = FormCopilotHelper.GetArg(arguments, "query") ?? string.Empty;
            var norm = VinaVietnameseIntentRouter.Normalize(queryText);

            var subCode = FormCopilotHelper.ExtractSubmissionCode(queryText)
                ?? FormCopilotHelper.GetArg(arguments, "submissionCode", "docCode", "code");

            var sub = !string.IsNullOrWhiteSpace(subCode)
                ? await db.FormSubmissions.FirstOrDefaultAsync(s => s.OrgId == orgId && s.SubmissionCode.ToUpper() == subCode.ToUpper(), ct)
                : await db.FormSubmissions
                    .Where(s => s.OrgId == orgId && (s.Status == "Pending" || s.Status == "Submitted" || s.Status == "Escalated" || (s.Status.StartsWith("Level") && s.Status.EndsWith("Review"))))
                    .OrderBy(s => s.Id)
                    .FirstOrDefaultAsync(ct);

            if (sub is null)
            {
                return new CopilotToolResult($"Không tìm thấy hồ sơ '{subCode ?? "(chờ duyệt)"}' trong tổ chức hiện tại.");
            }

            var rawAction = FormCopilotHelper.GetArg(arguments, "action");
            var effectiveAction = rawAction switch
            {
                not null when rawAction.Equals("ReturnForRevision", StringComparison.OrdinalIgnoreCase) => "ReturnForRevision",
                not null when rawAction.Equals("Reject", StringComparison.OrdinalIgnoreCase) => "Reject",
                not null when rawAction.Equals("Approve", StringComparison.OrdinalIgnoreCase) => "Approve",
                _ => (norm.Contains("tra lai") || norm.Contains("bo sung") || norm.Contains("return"))
                    ? "ReturnForRevision"
                    : (norm.Contains("tu choi") || norm.Contains("reject"))
                        ? "Reject"
                        : "Approve"
            };

            var note = FormCopilotHelper.GetArg(arguments, "note");
            if (string.IsNullOrWhiteSpace(note))
            {
                note = effectiveAction switch
                {
                    "ReturnForRevision" => "Yêu cầu bổ sung hồ sơ qua FormCopilot",
                    "Reject" => "Từ chối hồ sơ qua FormCopilot",
                    _ => "Đã phê duyệt đạt yêu cầu qua FormCopilot"
                };
            }

            var actorIdentity = !string.IsNullOrWhiteSpace(actor.Email)
                ? actor.Email!
                : (!string.IsNullOrWhiteSpace(actor.FullName) ? actor.FullName! : actor.UserId);

            try
            {
                var updated = await formSvc.ActSubmissionAsync(
                    sub.Id,
                    new SubmissionActionDto(effectiveAction, note),
                    actorIdentity);

                var json = JsonSerializer.SerializeToElement(updated);
                var newStatus = json.TryGetProperty("Status", out var stEl) ? stEl.GetString() : sub.Status;
                var curStep = json.TryGetProperty("CurrentStepNo", out var csEl) ? csEl.GetInt32() : sub.CurrentStepNo;
                var totSteps = json.TryGetProperty("TotalSteps", out var tsEl) ? tsEl.GetInt32() : sub.TotalSteps;

                return new CopilotToolResult(
                    Summary: $"Đã thực hiện '{effectiveAction}' cho hồ sơ {sub.SubmissionCode} ({sub.SubmitterName}). Trạng thái mới: {newStatus} (Bước {curStep}/{totSteps}).",
                    Table: new CopilotTableData(
                        "Kết quả xử lý hồ sơ",
                        ["Mã hồ sơ", "Người nộp", "Hành động", "Trạng thái mới", "Bước", "Người xử lý"],
                        [[sub.SubmissionCode, sub.SubmitterName, effectiveAction, newStatus ?? "—", $"{curStep}/{totSteps}", actorIdentity]]),
                    ExportLinks:
                    [
                        new CopilotExportLink($"In Phiếu PDF ({sub.SubmissionCode})", "pdf", $"/api/v1/export/submissions/{sub.Id}/form.pdf"),
                        new CopilotExportLink("Xuất Excel Biểu mẫu", "xlsx", "/api/v1/export/forms.xlsx")
                    ],
                    EntityCode: sub.SubmissionCode);
            }
            catch (InvalidOperationException ex)
            {
                return new CopilotToolResult($"Không thể xử lý hồ sơ {sub.SubmissionCode}: {ex.Message}");
            }
        }
    }
}

public sealed class CheckSlaBottlenecksTool(IServiceScopeFactory scopeFactory, IHttpContextAccessor? httpAccessor = null) : IVinaCopilotTool
{
    public string Name => "check_sla_bottlenecks";
    public string DisplayName => "Kiểm tra điểm nghẽn SLA & Hồ sơ quá hạn";
    public string Description => "Phân tích KPI SLA (First-Response, End-to-End TAT, tỷ lệ vi phạm SLA) và xếp hạng người duyệt đang tồn đọng / quá hạn.";
    public CopilotAccessMode AccessMode => CopilotAccessMode.ReadOnly;
    public IReadOnlyList<string> AllowedRoles =>
    [
        "Quản lý duyệt", "Admin", "SuperAdmin", "Manager", "ProcessOwner", "SystemTenantAdmin"
    ];
    public IReadOnlyList<string> VietnameseKeywords =>
    [
        "diem nghen", "sla", "qua han", "bottleneck", "ton dong",
        "leo thang", "tre han", "bao cao sla", "kiem tra sla"
    ];
    public IReadOnlyList<VinaCopilotParameter> Parameters =>
    [
        new("query", "string", "Câu hỏi gốc", false)
    ];

    public async Task<CopilotToolResult> ExecuteAsync(
        IReadOnlyDictionary<string, object?> arguments,
        CopilotActorContext actor,
        CancellationToken ct = default)
    {
        var (scope, _) = FormCopilotHelper.CreateTenantScope(scopeFactory, httpAccessor, actor);
        using (scope)
        {
            var biSvc = scope.ServiceProvider.GetRequiredService<IMasterAndBiService>();
            var reportObj = await biSvc.GetBiReportAsync();
            var root = JsonSerializer.SerializeToElement(reportObj, new JsonSerializerOptions(JsonSerializerDefaults.Web));

            var kpis = root.GetProperty("kpis");
            var totalSubs = kpis.GetProperty("totalSubmissions").GetInt32();
            var backlog = kpis.GetProperty("activeBacklog").GetInt32();
            var slaCompliance = kpis.GetProperty("slaComplianceRate").GetDouble();
            var slaBreach = kpis.GetProperty("slaBreachRate").GetDouble();
            var breachedActive = kpis.GetProperty("breachedActive").GetInt32();
            var avgTat = kpis.GetProperty("avgEndToEndTatHours").GetDouble();

            var rows = new List<IReadOnlyList<string>>();
            if (root.TryGetProperty("approverBottlenecks", out var bottlenecks))
            {
                foreach (var b in bottlenecks.EnumerateArray().Take(8))
                {
                    var name = b.GetProperty("displayName").GetString() ?? "—";
                    var queue = b.GetProperty("pendingQueue").GetInt32();
                    var esc = b.GetProperty("escalatedOrOverdue").GetInt32();
                    var stepTat = b.GetProperty("avgStepTatHours").GetDouble();
                    var breachPct = b.GetProperty("slaBreachPct").GetDouble();
                    rows.Add([name, $"{queue} hồ sơ", $"{esc} quá hạn", $"{stepTat:0.0} giờ", $"{breachPct:0.#}%"]);
                }
            }

            return new CopilotToolResult(
                Summary: $"Phân tích SLA MiniForm ({totalSubs} hồ sơ): Tồn đọng {backlog} hồ sơ ({breachedActive} hồ sơ quá hạn/leo thang), tỷ lệ đạt SLA {slaCompliance:0.#}%, tỷ lệ vi phạm {slaBreach:0.#}%, TAT trung bình {avgTat:0.#} giờ.",
                Table: new CopilotTableData("Điểm nghẽn SLA theo Người duyệt", ["Người duyệt", "Đang chờ", "Quá hạn / Leo thang", "TAT TB", "Tỷ lệ quá hạn"], rows),
                ExportLinks:
                [
                    new CopilotExportLink("In PDF Báo cáo BI & SLA", "pdf", "/api/v1/export/bi.pdf"),
                    new CopilotExportLink("Xuất Excel Biểu mẫu", "xlsx", "/api/v1/export/forms.xlsx")
                ]);
        }
    }
}
