using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MiniForm.Data;
using MiniForm.Models;

namespace MiniForm.Services;

public record RegisterTemplateDto(string TemplateNo, string Symbol, long FromNo, long ToNo, string? FormType = null, int? LowStockThresholdPct = null);
public record AllocateDto(string? RefNo);
public record CancelDto(string? Reason, string? ReplacedBySerial = null);

public record FieldConditionRule(string Field, string Op, string? Value);
public record RepeaterColumnDef(string Name, string Label, string Type = "text");
public record CrossValidationRuleDto(string RuleName, string LeftField, string Op, string RightField, string? ErrorMessage = null);

public record FormFieldDef(
    string Name,
    string Label,
    string Type,
    bool Required,
    string[]? Options = null,
    string? Placeholder = null,
    string? Pattern = null,
    string? ErrorMessage = null,
    double? Min = null,
    double? Max = null,
    FieldConditionRule? VisibleWhen = null,
    FieldConditionRule? RequiredWhen = null,
    string? LookupCode = null,
    string? Formula = null,
    bool IsPii = false,
    string? DefaultValue = null,
    List<RepeaterColumnDef>? Columns = null);

public record CreateDynamicFormDto(
    string Code,
    string Title,
    string? Description,
    string? Category,
    List<FormFieldDef> Fields,
    string? PublicSlug = null,
    long? CategoryId = null,
    long? OrgUnitId = null,
    long? DefaultWorkflowId = null,
    bool RequireAuthSubmit = false,
    bool RequirePiiConsent = true,
    List<CrossValidationRuleDto>? ValidationRules = null);

public record UpdateDynamicFormDto(
    string? Title,
    string? Description,
    string? Category,
    List<FormFieldDef>? Fields,
    long? CategoryId = null,
    long? OrgUnitId = null,
    long? DefaultWorkflowId = null,
    bool? RequireAuthSubmit = null,
    bool? RequirePiiConsent = null,
    string? ChangeSummary = null,
    List<CrossValidationRuleDto>? ValidationRules = null);

public record SubmitFormDto(
    string SubmitterName,
    string? SubmitterEmail,
    Dictionary<string, JsonElement> Data,
    bool SaveAsDraft = false,
    bool ConsentAccepted = true);

public record ReviewSubmissionDto(bool Approve, string? Note);
public record SubmissionActionDto(string Action, string? Note = null, string? ReasonCode = null, string[]? ReturnedFields = null, Dictionary<string, JsonElement>? UpdatedData = null);

public interface IFormService
{
    Task<object> RegisterAsync(RegisterTemplateDto dto);
    Task<object> ListAsync(string? q = null, int page = 1, int pageSize = 50);
    Task<object?> AllocateAsync(long templateId, string? refNo);
    Task<object?> CancelAsync(long templateId, long no, string? reason, string? actor = null, string? replacedBySerial = null);
    Task<object?> ReportAsync(long templateId);

    Task<object> DashboardAsync();
    Task<object> ListFormsAsync(string? status = null, string? q = null, int page = 1, int pageSize = 50);
    Task<object?> GetFormAsync(long id);
    Task<object?> GetFormVersionsAsync(long id);
    Task<object> CreateFormAsync(CreateDynamicFormDto dto, string? actor = null);
    Task<object?> UpdateFormAsync(long id, UpdateDynamicFormDto dto, string? actor = null, bool canSetWorkflow = true);
    Task<object?> PublishFormAsync(long id, string? actor = null);
    Task<object?> SuspendFormAsync(long id);
    Task<object?> ArchiveFormAsync(long id);
    Task<object?> GetPublicFormAsync(string slug);
    Task<object?> SubmitPublicFormAsync(string slug, SubmitFormDto dto, ClaimsPrincipal? user = null);
    Task<object?> TrackPublicSubmissionAsync(string code, string? trackingToken);
    Task<object?> ResubmitPublicSubmissionAsync(string code, Dictionary<string, JsonElement> updatedData, string? note, string? trackingToken);
    Task<object> ListSubmissionsAsync(long? formId = null, string? status = null, string? q = null, int page = 1, int pageSize = 50, string? inboxFor = null, string? currentActor = null, IEnumerable<string>? currentRoles = null);
    Task<object?> GetSubmissionAsync(long id);
    Task<object?> ReviewSubmissionAsync(long id, ReviewSubmissionDto dto, string? actor = null, IReadOnlyCollection<string>? roles = null);
    Task<object?> ActSubmissionAsync(long id, SubmissionActionDto dto, string? actor = null, IReadOnlyCollection<string>? roles = null);
    Task<object?> GetSubmissionRevisionsAsync(long id);
    Task<object> SweepSlaEscalationsAsync(string? actor = null, bool allOrgs = false);
    Task<(string FileName, byte[] Content)?> ExportFormCsvAsync(long formId);
}

public sealed class FormService(AppDbContext db, ITenantContext tenant) : IFormService
{
    private Guid Org => tenant.OrgId;
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);
    private static string Fmt(string symbol, long no) => $"{symbol}-{no:0000000}";

    private static string Slugify(string raw)
    {
        var clean = raw.Trim().ToLowerInvariant();
        var sb = new StringBuilder();
        bool prevDash = false;
        foreach (var ch in clean)
        {
            if (char.IsAsciiLetterOrDigit(ch)) { sb.Append(ch); prevDash = false; }
            else if (!prevDash) { sb.Append('-'); prevDash = true; }
        }
        return sb.ToString().Trim('-');
    }

    private static string SafeCsvCell(string? value)
    {
        var s = value ?? "";
        if (s.Length > 0 && (s[0] == '=' || s[0] == '+' || s[0] == '-' || s[0] == '@' || s[0] == '\t' || s[0] == '\r'))
            s = "'" + s;
        return "\"" + s.Replace("\"", "\"\"") + "\"";
    }

    private static string Sha256Hex(string input) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input ?? ""))).ToLowerInvariant();

    private static List<FormFieldDef> ParseSchema(string schemaJson)
    {
        try { return JsonSerializer.Deserialize<List<FormFieldDef>>(schemaJson, JsonOpts) ?? []; }
        catch (JsonException) { return []; }
    }

    private static List<CrossValidationRuleDto> ParseValidationRules(string? rulesJson)
    {
        if (string.IsNullOrWhiteSpace(rulesJson)) return [];
        try { return JsonSerializer.Deserialize<List<CrossValidationRuleDto>>(rulesJson, JsonOpts) ?? []; }
        catch (JsonException) { return []; }
    }

    private static Dictionary<string, object?> ParseData(string dataJson)
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, object?>>(dataJson, JsonOpts) ?? new(); }
        catch (JsonException) { return new(); }
    }

    private static Dictionary<string, JsonElement> ParsePayloadElements(string dataJson)
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(dataJson, JsonOpts) ?? new(); }
        catch (JsonException) { return new(); }
    }

    internal static bool IsLevelReviewStatus(string? status)
    {
        if (string.IsNullOrEmpty(status) || !status.StartsWith("Level", StringComparison.Ordinal) || !status.EndsWith("Review", StringComparison.Ordinal))
            return false;
        var mid = status.AsSpan(5, status.Length - 11);
        if (mid.IsEmpty) return false;
        foreach (var ch in mid)
            if (ch < '0' || ch > '9') return false;
        return true;
    }

    internal static bool IsReviewableStatus(string? status) =>
        status is "Pending" or "Submitted" or "Escalated" || IsLevelReviewStatus(status);

    internal static bool IsActivePending(string? status) =>
        status is "Pending" or "Submitted" or "Escalated" or "ReturnedForRevision" || IsLevelReviewStatus(status);

    internal static string LevelReviewStatus(int stepNo) => $"Level{Math.Max(1, stepNo)}Review";

    // ── Phôi / Ấn chỉ (Templates) ───────────────────────────────────────────
    public async Task<object> RegisterAsync(RegisterTemplateDto dto)
    {
        if (dto.ToNo < dto.FromNo) throw new InvalidOperationException("ToNo phải >= FromNo.");
        var sym = dto.Symbol.Trim().ToUpperInvariant();
        var tno = dto.TemplateNo.Trim();
        if (await db.Templates.AnyAsync(t => t.OrgId == Org && t.Symbol == sym && t.TemplateNo == tno))
            throw new InvalidOperationException("Mẫu số + ký hiệu này đã phát hành.");
        var t = new FormTemplate
        {
            OrgId = Org,
            TemplateNo = tno,
            Symbol = sym,
            FormType = string.IsNullOrWhiteSpace(dto.FormType) ? "Invoice" : dto.FormType.Trim(),
            FromNo = dto.FromNo,
            ToNo = dto.ToNo,
            NextNo = dto.FromNo,
            LowStockThresholdPct = dto.LowStockThresholdPct is >= 1 and <= 90 ? dto.LowStockThresholdPct.Value : 15,
            Status = "Active"
        };
        db.Templates.Add(t);
        await db.SaveChangesAsync();
        return new { t.Id, t.TemplateNo, t.Symbol, t.FormType, t.FromNo, t.ToNo, total = t.ToNo - t.FromNo + 1, status = t.Status };
    }

    public async Task<object> ListAsync(string? q = null, int page = 1, int pageSize = 50)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);
        var query = db.Templates.AsNoTracking().Where(t => t.OrgId == Org);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pat = $"%{q.Trim()}%";
            query = db.Database.IsNpgsql()
                ? query.Where(t => EF.Functions.ILike(t.TemplateNo, pat) || EF.Functions.ILike(t.Symbol, pat) || EF.Functions.ILike(t.FormType, pat))
                : query.Where(t => EF.Functions.Like(t.TemplateNo, pat) || EF.Functions.Like(t.Symbol, pat) || EF.Functions.Like(t.FormType, pat));
        }

        var totalCount = await query.CountAsync();
        var items = await query.AsNoTracking().OrderByDescending(t => t.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(t => new
            {
                t.Id, t.TemplateNo, t.Symbol, t.FormType, t.FromNo, t.ToNo, t.NextNo, t.LowStockThresholdPct, t.Status, t.RegisteredAt,
                total = t.ToNo - t.FromNo + 1,
                used = db.Issued.Count(i => i.OrgId == Org && i.TemplateId == t.Id && i.Status == "Used"),
                cancelled = db.Issued.Count(i => i.OrgId == Org && i.TemplateId == t.Id && i.Status == "Cancelled"),
                remaining = Math.Max(0L, t.ToNo - t.NextNo + 1)
            }).ToListAsync();
        return new { count = items.Count, totalCount, page, pageSize, items };
    }

    public async Task<object?> AllocateAsync(long templateId, string? refNo)
    {
        for (var attempt = 1; ; attempt++)
            try { return await AllocateOnceAsync(templateId, refNo); }
            catch (DbUpdateException) when (attempt < 5) { db.ChangeTracker.Clear(); } // số vừa bị người khác lấy: lấy số kế tiếp
    }

    private async Task<object?> AllocateOnceAsync(long templateId, string? refNo)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        var t = await db.Templates.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == templateId);
        if (t is null) return null;
        if (t.Status != "Active" || t.NextNo > t.ToNo) throw new InvalidOperationException("Đã hết dải phôi hoặc template đóng.");
        var no = t.NextNo;
        var serial = Fmt(t.Symbol, no);
        db.Issued.Add(new IssuedForm { OrgId = Org, TemplateId = t.Id, No = no, Serial = serial, Status = "Used", RefNo = refNo });
        t.NextNo = no + 1;
        if (t.NextNo > t.ToNo) t.Status = "Closed";
        await db.SaveChangesAsync();
        await tx.CommitAsync();

        var total = Math.Max(1L, t.ToNo - t.FromNo + 1);
        var remaining = Math.Max(0L, t.ToNo - t.NextNo + 1);
        var lowStockAlert = (remaining * 100.0 / total) <= t.LowStockThresholdPct;
        return new { serial, no, refNo, remaining, templateStatus = t.Status, lowStockAlert };
    }

    public async Task<object?> CancelAsync(long templateId, long no, string? reason, string? actor = null, string? replacedBySerial = null)
    {
        var f = await db.Issued.FirstOrDefaultAsync(x => x.OrgId == Org && x.TemplateId == templateId && x.No == no);
        if (f is null) return null;
        if (f.Status == "Cancelled") return new { f.Serial, f.No, status = f.Status, note = "Đã hủy trước đó." };
        f.Status = "Cancelled";
        f.CancelReason = string.IsNullOrWhiteSpace(reason) ? "Hủy phát hành" : reason.Trim();
        f.CancelledBy = actor ?? "admin";
        f.ReplacedBySerial = replacedBySerial;
        f.At = DateTime.Now;
        await db.SaveChangesAsync();
        return new { f.Serial, f.No, status = f.Status, reason = f.CancelReason, f.CancelledBy, f.ReplacedBySerial };
    }

    public async Task<object?> ReportAsync(long templateId)
    {
        var t = await db.Templates.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == templateId);
        if (t is null) return null;
        var used = await db.Issued.AsNoTracking().CountAsync(i => i.OrgId == Org && i.TemplateId == t.Id && i.Status == "Used");
        var cancelled = await db.Issued.AsNoTracking().CountAsync(i => i.OrgId == Org && i.TemplateId == t.Id && i.Status == "Cancelled");
        var recent = await db.Issued.AsNoTracking().Where(i => i.OrgId == Org && i.TemplateId == t.Id).OrderByDescending(i => i.No).Take(30)
            .Select(i => new { i.Serial, i.No, i.Status, i.RefNo, i.CancelReason, i.CancelledBy, i.ReplacedBySerial, i.At }).ToListAsync();
        return new
        {
            t.Id, t.TemplateNo, t.Symbol, t.FormType, t.FromNo, t.ToNo, t.NextNo, t.Status, t.RegisteredAt,
            total = t.ToNo - t.FromNo + 1, used, cancelled, remaining = Math.Max(0L, t.ToNo - t.NextNo + 1), recent
        };
    }

    // ── Biểu mẫu động (Dynamic Form Builder → Versioning → Publish → Public Submission → Multi-Level Workflow) ──
    public async Task<object> DashboardAsync()
    {
        var forms = await db.DynamicForms.AsNoTracking().Where(f => f.OrgId == Org).ToListAsync();
        var subs = await db.FormSubmissions.AsNoTracking().Where(s => s.OrgId == Org).ToListAsync();
        var templatesCount = await db.Templates.AsNoTracking().CountAsync(t => t.OrgId == Org);
        var issuedCount = await db.Issued.AsNoTracking().CountAsync(i => i.OrgId == Org);
        var workflowsCount = await db.WorkflowDefinitions.AsNoTracking().CountAsync(w => w.OrgId == Org && w.IsActive);

        var byForm = forms.Select(f => new
        {
            formId = f.Id,
            formCode = f.Code,
            title = f.Title,
            category = f.Category,
            count = subs.Count(s => s.FormId == f.Id)
        }).OrderByDescending(x => x.count).ToList();

        var completedWithTat = subs.Where(s => s.Status is "Approved" or "Rejected" && s.ReviewedAt.HasValue).ToList();
        double avgTatHours = completedWithTat.Count > 0
            ? Math.Round(completedWithTat.Average(s => Math.Max(0.1, (s.ReviewedAt!.Value - s.SubmittedAt).TotalHours)), 1)
            : 0;
        int breachedCount = subs.Count(s => s.Status == "Escalated" || (IsActivePending(s.Status) && s.DueAt.HasValue && DateTime.Now > s.DueAt.Value));
        double slaBreachRate = subs.Count > 0 ? Math.Round(breachedCount * 100.0 / subs.Count, 1) : 0;

        var recentSubmissions = subs.OrderByDescending(s => s.SubmittedAt).Take(10).Select(s =>
        {
            var form = forms.FirstOrDefault(f => f.Id == s.FormId);
            return new
            {
                s.Id, s.SubmissionCode, s.FormId,
                formCode = form?.Code ?? "—",
                formTitle = form?.Title ?? "—",
                s.SubmitterName, s.SubmitterEmail, s.Status, s.CurrentStepNo, s.TotalSteps,
                s.Priority, s.DueAt, s.NormalizedAmountVnd, s.SubmittedAt
            };
        }).ToList();

        return new
        {
            totalForms = forms.Count,
            publishedForms = forms.Count(f => f.Status == "Published"),
            draftForms = forms.Count(f => f.Status == "Draft"),
            totalSubmissions = subs.Count,
            pendingSubmissions = subs.Count(s => IsActivePending(s.Status)),
            approvedSubmissions = subs.Count(s => s.Status == "Approved"),
            rejectedSubmissions = subs.Count(s => s.Status == "Rejected"),
            returnedSubmissions = subs.Count(s => s.Status == "ReturnedForRevision"),
            escalatedSubmissions = subs.Count(s => s.Status == "Escalated"),
            avgTatHours,
            slaBreachRate,
            breachedCount,
            templatesCount,
            issuedCount,
            workflowsCount,
            byForm,
            recentSubmissions
        };
    }

    public async Task<object> ListFormsAsync(string? status = null, string? q = null, int page = 1, int pageSize = 50)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);
        var query = db.DynamicForms.AsNoTracking().Where(f => f.OrgId == Org);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(f => f.Status == status.Trim());
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pat = $"%{q.Trim()}%";
            query = db.Database.IsNpgsql()
                ? query.Where(f => EF.Functions.ILike(f.Code, pat) || EF.Functions.ILike(f.Title, pat) || EF.Functions.ILike(f.Category, pat) || EF.Functions.ILike(f.PublicSlug, pat))
                : query.Where(f => EF.Functions.Like(f.Code, pat) || EF.Functions.Like(f.Title, pat) || EF.Functions.Like(f.Category, pat) || EF.Functions.Like(f.PublicSlug, pat));
        }

        var totalCount = await query.CountAsync();
        var forms = await query.AsNoTracking().OrderByDescending(f => f.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        var subCounts = await db.FormSubmissions.AsNoTracking().Where(s => s.OrgId == Org)
            .GroupBy(s => new { s.FormId, s.Status })
            .Select(g => new { g.Key.FormId, g.Key.Status, Count = g.Count() })
            .ToListAsync();
        var workflows = await db.WorkflowDefinitions.AsNoTracking().Where(w => w.OrgId == Org).ToDictionaryAsync(w => w.Id, w => w.Name);
        var orgUnits = await db.OrgUnits.AsNoTracking().Where(u => u.OrgId == Org).ToDictionaryAsync(u => u.Id, u => u.UnitName);

        var items = forms.Select(f =>
        {
            var fields = ParseSchema(f.SchemaJson);
            return new
            {
                f.Id, f.Code, f.Title, f.Description, f.Category, f.CategoryId, f.OrgUnitId, f.DefaultWorkflowId,
                workflowName = f.DefaultWorkflowId.HasValue && workflows.TryGetValue(f.DefaultWorkflowId.Value, out var wn) ? wn : "1 cấp mặc định",
                orgUnitName = f.OrgUnitId.HasValue && orgUnits.TryGetValue(f.OrgUnitId.Value, out var un) ? un : "Toàn hệ thống",
                f.RequireAuthSubmit, f.RequirePiiConsent, f.AllowPublicTracking,
                f.Status, f.PublicSlug, f.Version, f.ActiveVersionId,
                f.CreatedBy, f.CreatedAt, f.UpdatedAt, f.PublishedAt,
                fieldCount = fields.Count,
                hasConditionalLogic = fields.Any(x => x.VisibleWhen != null || x.RequiredWhen != null),
                fields,
                validationRules = ParseValidationRules(f.ValidationRulesJson),
                submissionsCount = subCounts.Where(x => x.FormId == f.Id).Sum(x => x.Count),
                pendingCount = subCounts.Where(x => x.FormId == f.Id && IsActivePending(x.Status)).Sum(x => x.Count)
            };
        }).ToList();

        return new { count = items.Count, totalCount, page, pageSize, items };
    }

    public async Task<object?> GetFormAsync(long id)
    {
        var f = await db.DynamicForms.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id);
        if (f is null) return null;
        var subs = await db.FormSubmissions.AsNoTracking().Where(s => s.OrgId == Org && s.FormId == f.Id)
            .OrderByDescending(s => s.Id).Take(25)
            .Select(s => new { s.Id, s.SubmissionCode, s.SubmitterName, s.SubmitterEmail, s.Status, s.CurrentStepNo, s.TotalSteps, s.SubmittedAt, s.ReviewedAt, s.Reviewer })
            .ToListAsync();
        var versions = await db.FormVersions.AsNoTracking().Where(v => v.OrgId == Org && v.FormId == f.Id)
            .OrderByDescending(v => v.VersionNo)
            .Select(v => new { v.Id, v.VersionNo, v.IsPublished, v.ChangeSummary, v.CreatedBy, v.PublishedBy, v.PublishedAt, v.CreatedAt })
            .ToListAsync();
        return new
        {
            f.Id, f.Code, f.Title, f.Description, f.Category, f.CategoryId, f.OrgUnitId, f.DefaultWorkflowId,
            f.RequireAuthSubmit, f.RequirePiiConsent, f.AllowPublicTracking,
            f.Status, f.PublicSlug, f.Version, f.ActiveVersionId,
            f.CreatedBy, f.CreatedAt, f.UpdatedAt, f.PublishedAt,
            fields = ParseSchema(f.SchemaJson),
            validationRules = ParseValidationRules(f.ValidationRulesJson),
            versions,
            submissions = subs
        };
    }

    public async Task<object?> GetFormVersionsAsync(long id)
    {
        var f = await db.DynamicForms.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id);
        if (f is null) return null;
        var versions = await db.FormVersions.AsNoTracking().Where(v => v.OrgId == Org && v.FormId == f.Id)
            .OrderByDescending(v => v.VersionNo)
            .ToListAsync();
        return new
        {
            formId = f.Id,
            f.Code,
            f.ActiveVersionId,
            items = versions.Select(v => new
            {
                v.Id, v.VersionNo, v.IsPublished, v.ChangeSummary, v.CreatedBy, v.PublishedBy, v.PublishedAt, v.CreatedAt,
                fieldCount = ParseSchema(v.SchemaJson).Count,
                fields = ParseSchema(v.SchemaJson)
            })
        };
    }

    private static List<FormFieldDef> NormalizeFields(IEnumerable<FormFieldDef> rawFields) =>
        rawFields.Select(f => new FormFieldDef(
            string.IsNullOrWhiteSpace(f.Name) ? Slugify(f.Label) : f.Name.Trim(),
            f.Label.Trim(),
            string.IsNullOrWhiteSpace(f.Type) ? "text" : f.Type.Trim().ToLowerInvariant(),
            f.Required,
            f.Options,
            f.Placeholder,
            f.Pattern,
            f.ErrorMessage,
            f.Min,
            f.Max,
            f.VisibleWhen,
            f.RequiredWhen,
            f.LookupCode,
            f.Formula,
            f.IsPii,
            f.DefaultValue,
            f.Columns
        )).ToList();

    private static void ValidateFieldPatterns(IEnumerable<FormFieldDef> fields)
    {
        foreach (var field in fields)
        {
            if (string.IsNullOrWhiteSpace(field.Pattern)) continue;
            try
            {
                _ = new Regex(field.Pattern, RegexOptions.None, TimeSpan.FromMilliseconds(100));
            }
            catch (ArgumentException ex)
            {
                var label = string.IsNullOrWhiteSpace(field.Label) ? field.Name : field.Label;
                throw new InvalidOperationException($"Biểu thức regex của trường '{label}' không hợp lệ: {ex.Message}");
            }
        }
    }

    public async Task<object> CreateFormAsync(CreateDynamicFormDto dto, string? actor = null)
    {
        if (string.IsNullOrWhiteSpace(dto.Code) || string.IsNullOrWhiteSpace(dto.Title))
            throw new InvalidOperationException("Cần nhập Mã biểu mẫu và Tiêu đề.");
        if (dto.Fields == null || dto.Fields.Count == 0)
            throw new InvalidOperationException("Biểu mẫu phải có ít nhất 1 trường dữ liệu.");

        var code = dto.Code.Trim().ToUpperInvariant();
        if (await db.DynamicForms.AnyAsync(f => f.OrgId == Org && f.Code == code))
            throw new InvalidOperationException($"Mã biểu mẫu {code} đã tồn tại.");

        var baseSlug = Slugify(string.IsNullOrWhiteSpace(dto.PublicSlug) ? dto.Code : dto.PublicSlug!);
        if (string.IsNullOrWhiteSpace(baseSlug)) baseSlug = "form-" + Guid.NewGuid().ToString("N")[..6];
        var slug = baseSlug;
        int n = 1;
        while (await db.DynamicForms.AnyAsync(f => f.PublicSlug == slug))
            slug = $"{baseSlug}-{++n}";

        var cleanFields = NormalizeFields(dto.Fields);
        ValidateFieldPatterns(cleanFields);
        var schemaJson = JsonSerializer.Serialize(cleanFields, JsonOpts);
        var valRulesJson = dto.ValidationRules != null ? JsonSerializer.Serialize(dto.ValidationRules, JsonOpts) : "[]";
        var creator = string.IsNullOrWhiteSpace(actor) ? "admin" : actor.Trim();

        var form = new DynamicForm
        {
            OrgId = Org,
            Code = code,
            Title = dto.Title.Trim(),
            Description = dto.Description?.Trim(),
            Category = string.IsNullOrWhiteSpace(dto.Category) ? "Nghiệp vụ" : dto.Category.Trim(),
            CategoryId = dto.CategoryId,
            OrgUnitId = dto.OrgUnitId,
            DefaultWorkflowId = dto.DefaultWorkflowId,
            RequireAuthSubmit = dto.RequireAuthSubmit,
            RequirePiiConsent = dto.RequirePiiConsent,
            SchemaJson = schemaJson,
            ValidationRulesJson = valRulesJson,
            Status = "Draft",
            PublicSlug = slug,
            Version = 1,
            CreatedBy = creator,
            CreatedAt = DateTime.Now,
            UpdatedAt = DateTime.Now
        };
        db.DynamicForms.Add(form);
        await db.SaveChangesAsync();

        var ver = new FormVersion
        {
            OrgId = Org,
            FormId = form.Id,
            VersionNo = 1,
            SchemaJson = schemaJson,
            ValidationRulesJson = valRulesJson,
            ChangeSummary = "Khởi tạo phiên bản v1",
            IsPublished = false,
            CreatedBy = creator,
            CreatedAt = DateTime.Now
        };
        db.FormVersions.Add(ver);
        await db.SaveChangesAsync();
        form.ActiveVersionId = ver.Id;
        await db.SaveChangesAsync();

        return new { form.Id, form.Code, form.Title, form.PublicSlug, form.Status, form.Version, form.ActiveVersionId, fields = cleanFields, validationRules = ParseValidationRules(valRulesJson) };
    }

    public async Task<object?> UpdateFormAsync(long id, UpdateDynamicFormDto dto, string? actor = null, bool canSetWorkflow = true)
    {
        var f = await db.DynamicForms.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id);
        if (f is null) return null;
        if (!canSetWorkflow && dto.DefaultWorkflowId != f.DefaultWorkflowId) throw new InvalidOperationException("Chỉ quản lý hoặc quản trị viên được đổi quy trình duyệt của biểu mẫu.");
        if (!string.IsNullOrWhiteSpace(dto.Title)) f.Title = dto.Title.Trim();
        if (dto.Description != null) f.Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim();
        if (!string.IsNullOrWhiteSpace(dto.Category)) f.Category = dto.Category.Trim();
        f.CategoryId = dto.CategoryId;
        f.OrgUnitId = dto.OrgUnitId;
        f.DefaultWorkflowId = dto.DefaultWorkflowId;
        if (dto.RequireAuthSubmit.HasValue) f.RequireAuthSubmit = dto.RequireAuthSubmit.Value;
        if (dto.RequirePiiConsent.HasValue) f.RequirePiiConsent = dto.RequirePiiConsent.Value;
        if (dto.ValidationRules != null) f.ValidationRulesJson = JsonSerializer.Serialize(dto.ValidationRules, JsonOpts);

        if (dto.Fields != null && dto.Fields.Count > 0)
        {
            var cleanFields = NormalizeFields(dto.Fields);
            ValidateFieldPatterns(cleanFields);
            f.SchemaJson = JsonSerializer.Serialize(cleanFields, JsonOpts);
        }

        var editor = string.IsNullOrWhiteSpace(actor) ? "admin" : actor.Trim();
        if (f.Status == "Published")
        {
            f.Version += 1;
            var newVer = new FormVersion
            {
                OrgId = Org,
                FormId = f.Id,
                VersionNo = f.Version,
                SchemaJson = f.SchemaJson,
                ConditionalRulesJson = f.ConditionalRulesJson,
                ValidationRulesJson = f.ValidationRulesJson,
                ChangeSummary = string.IsNullOrWhiteSpace(dto.ChangeSummary) ? $"Cập nhật cấu trúc phiên bản v{f.Version}" : dto.ChangeSummary.Trim(),
                IsPublished = true,
                CreatedBy = editor,
                PublishedBy = editor,
                PublishedAt = DateTime.Now,
                CreatedAt = DateTime.Now
            };
            db.FormVersions.Add(newVer);
            await db.SaveChangesAsync();
            f.ActiveVersionId = newVer.Id;
        }
        else
        {
            var curVer = await db.FormVersions.FirstOrDefaultAsync(v => v.FormId == f.Id && v.VersionNo == f.Version);
            if (curVer != null)
            {
                curVer.SchemaJson = f.SchemaJson;
                curVer.ValidationRulesJson = f.ValidationRulesJson;
                curVer.ChangeSummary = dto.ChangeSummary ?? curVer.ChangeSummary;
            }
        }

        f.UpdatedAt = DateTime.Now;
        await db.SaveChangesAsync();
        return new { f.Id, f.Code, f.Title, f.Category, f.CategoryId, f.OrgUnitId, f.DefaultWorkflowId, f.Status, f.Version, f.ActiveVersionId, fields = ParseSchema(f.SchemaJson), validationRules = ParseValidationRules(f.ValidationRulesJson) };
    }

    public async Task<object?> PublishFormAsync(long id, string? actor = null)
    {
        var f = await db.DynamicForms.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id);
        if (f is null) return null;
        f.Status = "Published";
        f.PublishedAt = DateTime.Now;
        f.UpdatedAt = DateTime.Now;

        var ver = await db.FormVersions.OrderByDescending(v => v.VersionNo).FirstOrDefaultAsync(v => v.FormId == f.Id);
        if (ver != null)
        {
            ver.IsPublished = true;
            ver.PublishedBy = actor ?? "admin";
            ver.PublishedAt = DateTime.Now;
            f.ActiveVersionId = ver.Id;
        }
        await db.SaveChangesAsync();
        return new { f.Id, f.Code, f.PublicSlug, f.Status, f.Version, f.PublishedAt };
    }

    public async Task<object?> SuspendFormAsync(long id)
    {
        var f = await db.DynamicForms.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id);
        if (f is null) return null;
        f.Status = "Suspended";
        f.UpdatedAt = DateTime.Now;
        await db.SaveChangesAsync();
        return new { f.Id, f.Code, f.Status };
    }

    public async Task<object?> ArchiveFormAsync(long id)
    {
        var f = await db.DynamicForms.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id);
        if (f is null) return null;
        f.Status = "Archived";
        f.UpdatedAt = DateTime.Now;
        await db.SaveChangesAsync();
        return new { f.Id, f.Code, f.Status };
    }

    private async Task<Dictionary<string, List<object>>> HydrateLookupsAsync(Guid orgId, List<FormFieldDef> fields)
    {
        var lookupCodes = fields.Where(x => !string.IsNullOrWhiteSpace(x.LookupCode)).Select(x => x.LookupCode!).Distinct().ToList();
        var lookupItems = new Dictionary<string, List<object>>(StringComparer.OrdinalIgnoreCase);
        if (lookupCodes.Count > 0)
        {
            var datasets = await db.LookupDatasets.AsNoTracking().Where(d => d.OrgId == orgId && lookupCodes.Contains(d.Code)).ToListAsync();
            var dsIds = datasets.Select(d => d.Id).ToList();
            var items = await db.LookupItems.AsNoTracking().Where(i => i.OrgId == orgId && dsIds.Contains(i.DatasetId) && i.IsActive).OrderBy(i => i.SortOrder).ToListAsync();
            foreach (var ds in datasets)
                lookupItems[ds.Code] = items.Where(i => i.DatasetId == ds.Id).Select(i => (object)new { i.ItemCode, i.Label, i.ExtraValue }).ToList();
        }
        return lookupItems;
    }

    public async Task<object?> GetPublicFormAsync(string slug)
    {
        slug = (slug ?? "").Trim().ToLowerInvariant();
        var f = await db.DynamicForms.FirstOrDefaultAsync(x => x.PublicSlug == slug && x.Status == "Published");
        if (f is null) return null;
        var fields = ParseSchema(f.SchemaJson);
        var lookupItems = await HydrateLookupsAsync(f.OrgId, fields);

        return new
        {
            f.Id, f.Code, f.Title, f.Description, f.Category, f.PublicSlug, f.Version,
            f.RequirePiiConsent, f.AllowPublicTracking, f.PublishedAt,
            fields,
            validationRules = ParseValidationRules(f.ValidationRulesJson),
            lookups = lookupItems
        };
    }

    private static bool EvalCondition(FieldConditionRule? rule, Dictionary<string, JsonElement> payload)
    {
        if (rule is null || string.IsNullOrWhiteSpace(rule.Field)) return true;
        if (!payload.TryGetValue(rule.Field, out var el) || el.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return rule.Op == "neq";

        var strVal = el.ValueKind switch
        {
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.String => el.GetString() ?? "",
            _ => el.ToString()
        };

        if (rule.Op is "gt" or "gte" or "lt" or "lte")
        {
            if (double.TryParse(strVal, out var actual) && double.TryParse(rule.Value, out var target))
            {
                return rule.Op switch
                {
                    "gt" => actual > target,
                    "gte" => actual >= target,
                    "lt" => actual < target,
                    "lte" => actual <= target,
                    _ => false
                };
            }
            return false;
        }

        return rule.Op switch
        {
            "eq" => string.Equals(strVal, rule.Value, StringComparison.OrdinalIgnoreCase),
            "neq" => !string.Equals(strVal, rule.Value, StringComparison.OrdinalIgnoreCase),
            "contains" => strVal.Contains(rule.Value ?? "", StringComparison.OrdinalIgnoreCase),
            _ => true
        };
    }

    private static void ValidatePayloadAgainstSchema(List<FormFieldDef> schema, Dictionary<string, JsonElement> payload, List<CrossValidationRuleDto>? crossRules = null)
    {
        foreach (var field in schema)
        {
            if (field.VisibleWhen != null && !EvalCondition(field.VisibleWhen, payload))
                continue;

            if (string.Equals(field.Type, "computed", StringComparison.OrdinalIgnoreCase))
                continue;

            bool isRequired = field.Required || (field.RequiredWhen != null && EvalCondition(field.RequiredWhen, payload));
            payload.TryGetValue(field.Name, out var val);
            bool isEmpty = val.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
                || (val.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(val.GetString()))
                || (val.ValueKind == JsonValueKind.Array && val.GetArrayLength() == 0);

            if (isRequired && isEmpty)
                throw new InvalidOperationException($"Thiếu trường bắt buộc: {field.Label}.");

            if (isEmpty) continue;

            if (field.Type is "number" or "currency")
            {
                double num = val.ValueKind == JsonValueKind.Number
                    ? val.GetDouble()
                    : (double.TryParse(val.ToString(), out var parsed) ? parsed : throw new InvalidOperationException($"Trường '{field.Label}' phải là số hợp lệ."));
                if (field.Min.HasValue && num < field.Min.Value)
                    throw new InvalidOperationException($"Trường '{field.Label}' không được nhỏ hơn {field.Min.Value}.");
                if (field.Max.HasValue && num > field.Max.Value)
                    throw new InvalidOperationException($"Trường '{field.Label}' không được lớn hơn {field.Max.Value}.");
            }

            if (!string.IsNullOrWhiteSpace(field.Pattern) && val.ValueKind == JsonValueKind.String)
            {
                var s = val.GetString() ?? "";
                try
                {
                    if (!Regex.IsMatch(s, field.Pattern, RegexOptions.None, TimeSpan.FromMilliseconds(100)))
                        throw new InvalidOperationException(string.IsNullOrWhiteSpace(field.ErrorMessage)
                            ? $"Trường '{field.Label}' không đúng định dạng quy định."
                            : field.ErrorMessage);
                }
                catch (ArgumentException ex)
                {
                    throw new InvalidOperationException($"Biểu thức regex của trường '{field.Label}' không hợp lệ: {ex.Message}");
                }
                catch (RegexMatchTimeoutException ex)
                {
                    Console.Error.WriteLine($"[MiniForm] FormService.ValidatePayload regex timeout for field '{field.Name}': {ex.Message}");
                }
            }
        }

        if (crossRules is { Count: > 0 })
        {
            foreach (var r in crossRules)
            {
                if (string.IsNullOrWhiteSpace(r.LeftField) || string.IsNullOrWhiteSpace(r.RightField)) continue;
                if (!payload.TryGetValue(r.LeftField, out var lEl) || !payload.TryGetValue(r.RightField, out var rEl)) continue;
                if (lEl.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined || rEl.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) continue;

                var lStr = lEl.ValueKind == JsonValueKind.String ? (lEl.GetString() ?? "") : lEl.ToString();
                var rStr = rEl.ValueKind == JsonValueKind.String ? (rEl.GetString() ?? "") : rEl.ToString();
                if (string.IsNullOrWhiteSpace(lStr) || string.IsNullOrWhiteSpace(rStr)) continue;

                bool ok;
                if (double.TryParse(lStr, out var lNum) && double.TryParse(rStr, out var rNum))
                {
                    ok = r.Op switch
                    {
                        "gt" => lNum > rNum,
                        "gte" => lNum >= rNum,
                        "lt" => lNum < rNum,
                        "lte" => lNum <= rNum,
                        "eq" => Math.Abs(lNum - rNum) < 0.0001,
                        "neq" => Math.Abs(lNum - rNum) >= 0.0001,
                        _ => true
                    };
                }
                else if (DateTime.TryParse(lStr, out var lDt) && DateTime.TryParse(rStr, out var rDt))
                {
                    ok = r.Op switch
                    {
                        "gt" => lDt > rDt,
                        "gte" => lDt >= rDt,
                        "lt" => lDt < rDt,
                        "lte" => lDt <= rDt,
                        "eq" => lDt == rDt,
                        "neq" => lDt != rDt,
                        _ => true
                    };
                }
                else
                {
                    int cmp = string.Compare(lStr, rStr, StringComparison.OrdinalIgnoreCase);
                    ok = r.Op switch
                    {
                        "gt" => cmp > 0,
                        "gte" => cmp >= 0,
                        "lt" => cmp < 0,
                        "lte" => cmp <= 0,
                        "eq" => cmp == 0,
                        "neq" => cmp != 0,
                        _ => true
                    };
                }
                if (!ok)
                {
                    throw new InvalidOperationException(string.IsNullOrWhiteSpace(r.ErrorMessage)
                        ? $"Vi phạm quy tắc kiểm tra chéo: {r.RuleName} ({r.LeftField} {r.Op} {r.RightField})."
                        : r.ErrorMessage);
                }
            }
        }
    }

    private static decimal? ExtractNormalizedAmount(Dictionary<string, JsonElement> payload)
    {
        foreach (var key in new[] { "amount", "discountAmount", "paidAmount", "totalAmount" })
        {
            if (payload.TryGetValue(key, out var el))
            {
                if (el.ValueKind == JsonValueKind.Number && el.TryGetDecimal(out var d)) return d;
                if (el.ValueKind == JsonValueKind.String && decimal.TryParse(el.GetString(), out var ds)) return ds;
            }
        }
        if (payload.TryGetValue("totalCny", out var cnyEl))
        {
            if (cnyEl.ValueKind == JsonValueKind.Number && cnyEl.TryGetDecimal(out var cny)) return cny * 3550m;
        }
        return null;
    }

    private async Task<(ApprovalAuthorityMatrix? MatchedRule, long? EffectiveWorkflowId, List<WorkflowStep> Steps, int SlaHours)> ResolveWorkflowPlanAsync(DynamicForm f, decimal? normalizedAmt)
    {
        var matrices = await db.AuthorityMatrices.AsNoTracking().Where(m => m.OrgId == f.OrgId && m.IsActive).ToListAsync();
        var matchedRule = matrices
            .Where(m => m.OrgUnitId == null || m.OrgUnitId == f.OrgUnitId)
            .Where(m => normalizedAmt.HasValue
                ? (normalizedAmt.Value >= m.MinAmount && (m.MaxAmount <= 0 || normalizedAmt.Value <= m.MaxAmount))
                : m.MinAmount == 0)
            .OrderBy(m => m.OrgUnitId.HasValue ? 0 : 1)
            .ThenByDescending(m => m.MinAmount)
            .FirstOrDefault();

        long? effectiveWorkflowId = matchedRule?.WorkflowId ?? f.DefaultWorkflowId;
        var wfSteps = effectiveWorkflowId.HasValue
            ? await db.WorkflowSteps.AsNoTracking().Where(w => w.WorkflowId == effectiveWorkflowId.Value).OrderBy(w => w.StepNo).ToListAsync()
            : [];

        if (matchedRule?.RequireDualSign == true && wfSteps.Count == 1)
        {
            wfSteps.Add(new WorkflowStep
            {
                OrgId = f.OrgId,
                WorkflowId = effectiveWorkflowId ?? 0,
                StepNo = 2,
                StepName = $"Kiểm soát kép ({matchedRule.RuleCode})",
                ApproverType = "Role",
                ApproverTarget = "admin@minisso.dev",
                SlaHours = 12
            });
        }

        int slaHours = wfSteps.FirstOrDefault()?.SlaHours ?? 24;
        return (matchedRule, effectiveWorkflowId, wfSteps, slaHours);
    }

    private async Task CreateApprovalTasksAsync(FormSubmission sub, DynamicForm f, List<WorkflowStep> wfSteps, decimal? normalizedAmt, DateTime now)
    {
        var activeDelegations = await db.ApprovalDelegations.AsNoTracking()
            .Where(d => d.OrgId == f.OrgId && d.Status == "Active" && d.ValidFrom <= now && d.ValidTo >= now)
            .ToListAsync();

        (string Assignee, string? DelegatedFrom) ResolveAssignee(string rawTarget)
        {
            var del = activeDelegations.FirstOrDefault(d =>
                string.Equals(d.DelegatorEmail, rawTarget, StringComparison.OrdinalIgnoreCase) &&
                (d.Scope == "All" || d.FormId == f.Id) &&
                (!normalizedAmt.HasValue || d.MaxLimitVnd <= 0 || normalizedAmt.Value <= d.MaxLimitVnd));
            return del != null ? (del.DelegateeEmail, del.DelegatorEmail) : (rawTarget, null);
        }

        if (wfSteps.Count > 0)
        {
            foreach (var st in wfSteps)
            {
                var (assignee, delFrom) = ResolveAssignee(st.ApproverTarget);
                db.ApprovalTasks.Add(new SubmissionApprovalTask
                {
                    OrgId = f.OrgId,
                    SubmissionId = sub.Id,
                    StepNo = st.StepNo,
                    StepName = st.StepName,
                    AssignedTo = assignee,
                    DelegatedFrom = delFrom,
                    Status = st.StepNo == 1 ? "Pending" : "Waiting",
                    DueAt = now.AddHours(st.SlaHours)
                });
            }
        }
        else
        {
            var (assignee, delFrom) = ResolveAssignee("admin@minisso.dev");
            db.ApprovalTasks.Add(new SubmissionApprovalTask
            {
                OrgId = f.OrgId,
                SubmissionId = sub.Id,
                StepNo = 1,
                StepName = "Thẩm định & Phê duyệt",
                AssignedTo = assignee,
                DelegatedFrom = delFrom,
                Status = "Pending",
                DueAt = now.AddHours(24)
            });
        }
    }

    public async Task<object?> SubmitPublicFormAsync(string slug, SubmitFormDto dto, ClaimsPrincipal? user = null)
    {
        slug = (slug ?? "").Trim().ToLowerInvariant();
        var f = await db.DynamicForms.FirstOrDefaultAsync(x => x.PublicSlug == slug && x.Status == "Published");
        if (f is null) return null;
        if (f.RequireAuthSubmit && user?.Identity?.IsAuthenticated != true)
            throw new UnauthorizedAccessException("Biểu mẫu này yêu cầu đăng nhập trước khi nộp hồ sơ.");
        if (string.IsNullOrWhiteSpace(dto.SubmitterName))
            throw new InvalidOperationException("Cần nhập Họ và tên người nộp hồ sơ.");
        if (f.RequirePiiConsent && !dto.ConsentAccepted)
            throw new InvalidOperationException("Vui lòng xác nhận đồng ý xử lý dữ liệu cá nhân theo Nghị định 13/2023/NĐ-CP.");

        var schema = ParseSchema(f.SchemaJson);
        var crossRules = ParseValidationRules(f.ValidationRulesJson);
        var payload = dto.Data ?? new Dictionary<string, JsonElement>();
        if (!dto.SaveAsDraft)
            ValidatePayloadAgainstSchema(schema, payload, crossRules);

        var seq = await db.FormSubmissions.AsNoTracking().CountAsync(s => s.OrgId == f.OrgId) + 1;
        var code = $"SUB-{DateTime.Today:yyyyMMdd}-{seq:0000}";
        while (await db.FormSubmissions.AnyAsync(s => s.OrgId == f.OrgId && s.SubmissionCode == code))
            code = $"SUB-{DateTime.Today:yyyyMMdd}-{++seq:0000}";

        var dataJson = JsonSerializer.Serialize(payload, JsonOpts);
        var payloadHash = Sha256Hex(dataJson);
        var trackingToken = Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
        var now = DateTime.Now;
        var normalizedAmt = ExtractNormalizedAmount(payload);

        // Dynamic AuthorityMatrix routing (amount / orgUnit threshold -> workflow override + dual sign check)
        var (matchedRule, effectiveWorkflowId, wfSteps, slaHours) = await ResolveWorkflowPlanAsync(f, normalizedAmt);

        string initialStatus = dto.SaveAsDraft
            ? "Draft"
            : (wfSteps.Count > 0 ? "Level1Review" : "Pending");

        int totalSteps = Math.Max(1, wfSteps.Count);

        var sub = new FormSubmission
        {
            OrgId = f.OrgId,
            FormId = f.Id,
            FormVersionId = f.ActiveVersionId,
            OrgUnitId = f.OrgUnitId,
            WorkflowId = effectiveWorkflowId,
            SubmissionCode = code,
            SubmitterName = dto.SubmitterName.Trim(),
            SubmitterEmail = string.IsNullOrWhiteSpace(dto.SubmitterEmail) ? null : dto.SubmitterEmail.Trim(),
            DataJson = dataJson,
            Status = initialStatus,
            CurrentStepNo = dto.SaveAsDraft ? 0 : 1,
            TotalSteps = totalSteps,
            Priority = normalizedAmt >= 50_000_000m ? "High" : "Normal",
            DueAt = now.AddHours(slaHours),
            NormalizedAmountVnd = normalizedAmt,
            CurrencyCode = payload.ContainsKey("totalCny") ? "CNY" : "VND",
            TrackingTokenHash = Sha256Hex(trackingToken),
            PayloadSha256 = payloadHash,
            ConsentedAt = dto.ConsentAccepted ? now : null,
            ConsentVersion = dto.ConsentAccepted ? "PDPD-2026.1" : null,
            SubmittedAt = now
        };
        db.FormSubmissions.Add(sub);
        for (var attempt = 1; ; attempt++)
            try { await db.SaveChangesAsync(); break; }
            catch (DbUpdateException) when (attempt < 5) { sub.SubmissionCode = $"SUB-{DateTime.Today:yyyyMMdd}-{(seq += attempt):0000}"; } // hai người nộp cùng lúc

        db.SubmissionRevisions.Add(new SubmissionRevision
        {
            OrgId = f.OrgId,
            SubmissionId = sub.Id,
            VersionNo = 1,
            DataJson = dataJson,
            ChangedBy = sub.SubmitterEmail ?? sub.SubmitterName,
            ChangeNote = dto.SaveAsDraft ? "Lưu nháp ban đầu" : "Nộp hồ sơ ban đầu",
            PayloadSha256 = payloadHash,
            CreatedAt = now
        });

        if (!dto.SaveAsDraft)
        {
            await CreateApprovalTasksAsync(sub, f, wfSteps, normalizedAmt, now);

            var entryHash = Sha256Hex($"GENESIS|{sub.SubmissionCode}|Submit|{payloadHash}");
            db.AuditLogs.Add(new SubmissionAuditLog
            {
                OrgId = f.OrgId,
                SubmissionId = sub.Id,
                Action = "Submit",
                FromStatus = "Draft",
                ToStatus = initialStatus,
                ActorEmail = sub.SubmitterEmail ?? sub.SubmitterName,
                ActorRole = "Submitter",
                DetailJson = JsonSerializer.Serialize(new { formCode = f.Code, authorityRule = matchedRule?.RuleCode }),
                PayloadSha256 = payloadHash,
                PrevHash = "GENESIS",
                EntryHash = entryHash,
                CreatedAt = now
            });
            await db.SaveChangesAsync();
        }
        else
        {
            await db.SaveChangesAsync();
        }

        return new
        {
            sub.Id,
            sub.SubmissionCode,
            trackingToken,
            formCode = f.Code,
            formTitle = f.Title,
            sub.Status,
            sub.CurrentStepNo,
            sub.TotalSteps,
            sub.DueAt,
            sub.PayloadSha256,
            sub.SubmittedAt
        };
    }

    // Codes are unique only within an Org. The existing bearer capability,
    // not ambient tenant selection or the first code hit, identifies the record.
    private async Task<(FormSubmission Submission, DynamicForm Form)> ResolvePublicTrackingAsync(
        string code, string? trackingToken, bool readOnly)
    {
        var denied = new UnauthorizedAccessException("Không thể xác minh hồ sơ và mã tra cứu.");
        var normalizedCode = (code ?? "").Trim().ToUpperInvariant();
        var rawToken = (trackingToken ?? "").Trim();
        if (normalizedCode.Length == 0 || rawToken.Length != 12 ||
            !rawToken.All(TrackingCapabilityProjection.IsHex))
            throw denied;

        var hash = Sha256Hex(rawToken.ToUpperInvariant());
        IQueryable<FormSubmission> query = db.FormSubmissions;
        if (readOnly) query = query.AsNoTracking();
        var matches = await query.Where(s => s.SubmissionCode == normalizedCode &&
                s.TrackingTokenHash != null && s.TrackingTokenHash.Trim().ToLower() == hash)
            .Take(2).ToListAsync();
        if (matches.Count != 1) throw denied;
        var s = matches[0];
        var stored = s.TrackingTokenHash!.Trim();
        if (!string.Equals(s.SubmissionCode, normalizedCode, StringComparison.Ordinal) ||
            s.OrgId == Guid.Empty || stored.Length != 64 ||
            !stored.All(TrackingCapabilityProjection.IsHex) ||
            !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(hash), Convert.FromHexString(stored)))
            throw denied;

        IQueryable<DynamicForm> forms = db.DynamicForms;
        if (readOnly) forms = forms.AsNoTracking();
        var f = await forms.SingleOrDefaultAsync(x => x.Id == s.FormId && x.OrgId == s.OrgId);
        if (f is null || !f.AllowPublicTracking) throw denied;
        return (s, f);
    }

    public async Task<object?> TrackPublicSubmissionAsync(string code, string? trackingToken)
    {
        var (s, f) = await ResolvePublicTrackingAsync(code, trackingToken, readOnly: true);
        var fields = f != null ? ParseSchema(f.SchemaJson) : [];
        var validationRules = f != null ? ParseValidationRules(f.ValidationRulesJson) : [];
        var lookups = f != null ? await HydrateLookupsAsync(f.OrgId, fields) : new Dictionary<string, List<object>>(StringComparer.OrdinalIgnoreCase);
        var tasks = await db.ApprovalTasks.AsNoTracking().Where(t => t.OrgId == s.OrgId && t.SubmissionId == s.Id).OrderBy(t => t.StepNo)
            .Select(t => new { t.StepNo, t.StepName, t.Status, t.DueAt, t.ActedAt, t.DecisionNote }).ToListAsync();
        return new
        {
            s.SubmissionCode,
            formCode = f?.Code ?? "—",
            formTitle = f?.Title ?? "—",
            s.SubmitterName,
            s.Status,
            s.CurrentStepNo,
            s.TotalSteps,
            ReviewNote = TrackingCapabilityProjection.Redact(s.ReviewNote, s.TrackingTokenHash),
            s.DueAt,
            s.SubmittedAt,
            s.ReviewedAt,
            fields,
            validationRules,
            lookups,
            data = s.Status is "ReturnedForRevision" or "Draft" ? ParseData(s.DataJson) : new Dictionary<string, object?>(),
            tasks = tasks.Select(t => new { t.StepNo, t.StepName, t.Status, t.DueAt, t.ActedAt, DecisionNote = TrackingCapabilityProjection.Redact(t.DecisionNote, s.TrackingTokenHash) })
        };
    }

    public async Task<object?> ResubmitPublicSubmissionAsync(string code, Dictionary<string, JsonElement> updatedData, string? note, string? trackingToken)
    {
        var (s, f) = await ResolvePublicTrackingAsync(code, trackingToken, readOnly: false);

        if (s.Status is not ("ReturnedForRevision" or "Draft"))
            throw new InvalidOperationException($"Hồ sơ {s.SubmissionCode} ở trạng thái {s.Status}, không thể nộp bổ sung.");

        if (f != null)
            ValidatePayloadAgainstSchema(ParseSchema(f.SchemaJson), updatedData, ParseValidationRules(f.ValidationRulesJson));

        var fromStatus = s.Status;
        var now = DateTime.Now;
        var json = JsonSerializer.Serialize(updatedData, JsonOpts);
        s.DataJson = json;
        s.PayloadSha256 = Sha256Hex(json);
        s.NormalizedAmountVnd = ExtractNormalizedAmount(updatedData) ?? s.NormalizedAmountVnd;
        s.ResubmitCount += 1;
        s.ReviewNote = string.IsNullOrWhiteSpace(note) ? "Người nộp đã bổ sung hồ sơ" : note.Trim();

        var prevRevNo = await db.SubmissionRevisions.Where(r => r.OrgId == s.OrgId && r.SubmissionId == s.Id).Select(r => (int?)r.VersionNo).MaxAsync() ?? 0;
        db.SubmissionRevisions.Add(new SubmissionRevision
        {
            OrgId = s.OrgId,
            SubmissionId = s.Id,
            VersionNo = prevRevNo + 1,
            DataJson = json,
            ChangedBy = s.SubmitterEmail ?? s.SubmitterName,
            ChangeNote = s.ReviewNote,
            PayloadSha256 = s.PayloadSha256,
            CreatedAt = now
        });

        var hasTasks = await db.ApprovalTasks.AnyAsync(t => t.OrgId == s.OrgId && t.SubmissionId == s.Id);
        if (fromStatus == "Draft" || !hasTasks)
        {
            if (f != null)
            {
                var (_, effectiveWorkflowId, wfSteps, slaHours) = await ResolveWorkflowPlanAsync(f, s.NormalizedAmountVnd);
                s.WorkflowId = effectiveWorkflowId;
                s.TotalSteps = Math.Max(1, wfSteps.Count);
                s.CurrentStepNo = 1;
                s.Status = wfSteps.Count > 0 ? "Level1Review" : "Pending";
                s.DueAt = now.AddHours(slaHours);
                s.SubmittedAt = now;
                if (!hasTasks)
                    await CreateApprovalTasksAsync(s, f, wfSteps, s.NormalizedAmountVnd, now);
            }
            else
            {
                s.CurrentStepNo = Math.Max(1, s.CurrentStepNo);
                s.Status = LevelReviewStatus(s.CurrentStepNo);
            }
        }
        else
        {
            s.Status = LevelReviewStatus(s.CurrentStepNo);
            var curTask = await db.ApprovalTasks.FirstOrDefaultAsync(t => t.OrgId == s.OrgId && t.SubmissionId == s.Id && t.StepNo == Math.Max(1, s.CurrentStepNo));
            if (curTask != null)
            {
                curTask.Status = "Pending";
                curTask.DueAt = now.AddHours(24);
            }
        }

        await AppendAuditAsync(s, "Resubmit", fromStatus, s.Status, s.SubmitterEmail ?? s.SubmitterName, "Submitter", note);
        await db.SaveChangesAsync();
        return new { s.Id, s.SubmissionCode, s.Status, s.ResubmitCount };
    }

    public async Task<object> ListSubmissionsAsync(long? formId = null, string? status = null, string? q = null, int page = 1, int pageSize = 50, string? inboxFor = null, string? currentActor = null, IEnumerable<string>? currentRoles = null)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);
        var query = db.FormSubmissions.AsNoTracking().Where(s => s.OrgId == Org);
        if (formId.HasValue) query = query.Where(s => s.FormId == formId.Value);
        if (!string.IsNullOrWhiteSpace(status))
        {
            var st = status.Trim();
            if (st == "ACTIVE_PENDING")
                query = query.Where(s => s.Status == "Pending" || s.Status == "Submitted" || s.Status == "Escalated" || s.Status == "ReturnedForRevision" || (s.Status.StartsWith("Level") && s.Status.EndsWith("Review")));
            else
                query = query.Where(s => s.Status == st);
        }
        if (!string.IsNullOrWhiteSpace(inboxFor))
        {
            var rawInbox = inboxFor.Trim();
            var isMe = string.Equals(rawInbox, "me", StringComparison.OrdinalIgnoreCase);
            var targetActor = (isMe ? currentActor : rawInbox)?.Trim();
            var matchTargets = await ActsAsAsync(targetActor, isMe ? currentRoles : null);

            if (matchTargets.Count == 0)
            {
                query = query.Where(_ => false);
            }
            else
            {
                var lowerTargets = matchTargets.Select(x => x.ToLowerInvariant()).Distinct().ToList();
                var myPendingSubIds = await db.ApprovalTasks.AsNoTracking()
                    .Where(t => t.OrgId == Org && (t.Status == "Pending" || t.Status == "Escalated") && lowerTargets.Contains(t.AssignedTo.ToLower()))
                    .Select(t => t.SubmissionId)
                    .Distinct()
                    .ToListAsync();
                query = query.Where(s => myPendingSubIds.Contains(s.Id));
            }
        }
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pat = $"%{q.Trim()}%";
            query = db.Database.IsNpgsql()
                ? query.Where(s => EF.Functions.ILike(s.SubmissionCode, pat) || EF.Functions.ILike(s.SubmitterName, pat) || (s.SubmitterEmail != null && EF.Functions.ILike(s.SubmitterEmail, pat)))
                : query.Where(s => EF.Functions.Like(s.SubmissionCode, pat) || EF.Functions.Like(s.SubmitterName, pat) || (s.SubmitterEmail != null && EF.Functions.Like(s.SubmitterEmail, pat)));
        }

        var totalCount = await query.CountAsync();
        var subs = await query.AsNoTracking().OrderByDescending(s => s.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        var forms = await db.DynamicForms.AsNoTracking().Where(f => f.OrgId == Org).ToDictionaryAsync(f => f.Id);

        var items = subs.Select(s =>
        {
            forms.TryGetValue(s.FormId, out var form);
            return new
            {
                s.Id, s.SubmissionCode, s.FormId, s.FormVersionId,
                formCode = form?.Code ?? "—",
                formTitle = form?.Title ?? "—",
                s.SubmitterName, s.SubmitterEmail, s.Status,
                s.CurrentStepNo, s.TotalSteps, s.Priority, s.DueAt,
                s.NormalizedAmountVnd, s.CurrencyCode, s.ResubmitCount,
                s.Reviewer, ReviewNote = TrackingCapabilityProjection.Redact(s.ReviewNote, s.TrackingTokenHash), s.SubmittedAt, s.ReviewedAt
            };
        }).ToList();

        return new { count = items.Count, totalCount, page, pageSize, items };
    }

    public async Task<object?> GetSubmissionAsync(long id)
    {
        var s = await db.FormSubmissions.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id);
        if (s is null) return null;
        var f = await db.DynamicForms.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == s.FormId);

        string schemaJson = f?.SchemaJson ?? "[]";
        if (s.FormVersionId.HasValue)
        {
            if (f is null) return null;
            var fv = await db.FormVersions.FirstOrDefaultAsync(v =>
                v.Id == s.FormVersionId.Value && v.OrgId == s.OrgId && v.FormId == s.FormId);
            if (fv is null) return null;
            schemaJson = fv.SchemaJson;
        }

        var tasks = await db.ApprovalTasks.AsNoTracking().Where(t => t.OrgId == Org && t.SubmissionId == s.Id).OrderBy(t => t.StepNo).ToListAsync();
        var audits = await db.AuditLogs.AsNoTracking().Where(a => a.OrgId == Org && a.SubmissionId == s.Id).OrderBy(a => a.CreatedAt).ToListAsync();
        var revisions = await db.SubmissionRevisions.AsNoTracking().Where(r => r.OrgId == Org && r.SubmissionId == s.Id).OrderByDescending(r => r.VersionNo).ToListAsync();

        return new
        {
            s.Id, s.SubmissionCode, s.FormId, s.FormVersionId, s.WorkflowId,
            formCode = f?.Code ?? "—",
            formTitle = f?.Title ?? "—",
            fields = ParseSchema(schemaJson),
            data = ParseData(s.DataJson),
            s.SubmitterName, s.SubmitterEmail, s.Status,
            s.CurrentStepNo, s.TotalSteps, s.Priority, s.DueAt,
            s.NormalizedAmountVnd, s.CurrencyCode, s.ResubmitCount, s.PayloadSha256,
            s.Reviewer, ReviewNote = TrackingCapabilityProjection.Redact(s.ReviewNote, s.TrackingTokenHash),
            s.VoidedBy, VoidReason = TrackingCapabilityProjection.Redact(s.VoidReason, s.TrackingTokenHash), s.VoidedAt,
            s.SubmittedAt, s.ReviewedAt,
            returnedFields = string.IsNullOrWhiteSpace(s.ReturnedFieldsJson)
                ? Array.Empty<string>()
                : (JsonSerializer.Deserialize<string[]>(s.ReturnedFieldsJson, JsonOpts) ?? Array.Empty<string>()),
            tasks = tasks.Select(t => new
            {
                t.Id, t.OrgId, t.SubmissionId, t.StepNo, t.StepName, t.AssignedTo, t.DelegatedFrom, t.Status,
                t.DueAt, t.ReminderSentAt, t.EscalatedAt, t.ActedBy, t.ActedAt,
                DecisionNote = TrackingCapabilityProjection.Redact(t.DecisionNote, s.TrackingTokenHash), t.ReasonCode, t.CreatedAt
            }),
            auditTrail = audits.Select(a =>
            {
                var detail = ProjectAuditDetail(a.DetailJson, s.TrackingTokenHash);
                return new
                {
                    a.Id,
                    a.OrgId,
                    a.SubmissionId,
                    a.Action,
                    a.FromStatus,
                    a.ToStatus,
                    a.ActorEmail,
                    a.ActorRole,
                    DetailJson = detail.DetailJson,
                    note = detail.Note,
                    a.PayloadSha256,
                    a.PrevHash,
                    a.EntryHash,
                    a.CreatedAt
                };
            }),
            revisions = revisions.Select(r => new
            {
                r.Id, r.VersionNo, data = ParseData(r.DataJson), r.ChangedBy,
                ChangeNote = TrackingCapabilityProjection.Redact(r.ChangeNote, s.TrackingTokenHash), r.PayloadSha256, r.CreatedAt
            })
        };
    }

    public async Task<object?> ReviewSubmissionAsync(long id, ReviewSubmissionDto dto, string? actor = null, IReadOnlyCollection<string>? roles = null)
    {
        return await ActSubmissionAsync(id, new SubmissionActionDto(dto.Approve ? "Approve" : "Reject", dto.Note), actor, roles);
    }

    public async Task<object?> ActSubmissionAsync(long id, SubmissionActionDto dto, string? actor = null, IReadOnlyCollection<string>? roles = null)
    {
        try { return await ActCoreAsync(id, dto, actor, roles); }
        catch (DbUpdateConcurrencyException) { throw new InvalidOperationException("Hồ sơ vừa được người khác xử lý. Tải lại để xem trạng thái mới."); }
    }

    /// <summary>Email, vai trò và người ủy quyền mà tài khoản này được thay mặt.</summary>
    private async Task<HashSet<string>> ActsAsAsync(string? email, IEnumerable<string>? roles)
    {
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(email))
        {
            targets.Add(email.Trim());
            var lower = email.Trim().ToLowerInvariant();
            var now = DateTime.Now;
            targets.UnionWith(await db.MemberRoles.AsNoTracking().Where(m => m.OrgId == Org && m.IsActive && m.UserEmail.ToLower() == lower).Select(m => m.RoleName).ToListAsync());
            targets.UnionWith(await db.ApprovalDelegations.AsNoTracking()
                .Where(d => d.OrgId == Org && d.Status == "Active" && d.ValidFrom <= now && d.ValidTo >= now && d.DelegateeEmail.ToLower() == lower).Select(d => d.DelegatorEmail).ToListAsync());
        }
        if (roles != null) targets.UnionWith(roles);
        return targets.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private async Task<object?> ActCoreAsync(long id, SubmissionActionDto dto, string? actor, IReadOnlyCollection<string>? roles)
    {
        var s = await db.FormSubmissions.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id);
        if (s is null) return null;

        var act = (dto.Action ?? "Approve").Trim();
        var actorEmail = string.IsNullOrWhiteSpace(actor) ? "admin" : actor.Trim();
        var fromStatus = s.Status;
        var now = DateTime.Now;

        if (act.Equals("Submit", StringComparison.OrdinalIgnoreCase))
        {
            if (s.Status != "Draft") throw new InvalidOperationException("Chỉ hồ sơ Nháp mới có thể gửi duyệt.");
            var f = await db.DynamicForms.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == s.FormId);
            var payload = (dto.UpdatedData != null && dto.UpdatedData.Count > 0)
                ? dto.UpdatedData
                : ParsePayloadElements(s.DataJson);
            if (f != null)
            {
                ValidatePayloadAgainstSchema(ParseSchema(f.SchemaJson), payload, ParseValidationRules(f.ValidationRulesJson));
                if (dto.UpdatedData != null && dto.UpdatedData.Count > 0)
                {
                    var json = JsonSerializer.Serialize(payload, JsonOpts);
                    s.DataJson = json;
                    s.PayloadSha256 = Sha256Hex(json);
                }
                s.NormalizedAmountVnd = ExtractNormalizedAmount(payload) ?? s.NormalizedAmountVnd;
                var (_, effectiveWorkflowId, wfSteps, slaHours) = await ResolveWorkflowPlanAsync(f, s.NormalizedAmountVnd);
                s.WorkflowId = effectiveWorkflowId;
                s.TotalSteps = Math.Max(1, wfSteps.Count);
                s.CurrentStepNo = 1;
                s.Status = wfSteps.Count > 0 ? "Level1Review" : "Submitted";
                s.DueAt = now.AddHours(slaHours);
                s.SubmittedAt = now;
                if (!await db.ApprovalTasks.AnyAsync(t => t.SubmissionId == s.Id))
                    await CreateApprovalTasksAsync(s, f, wfSteps, s.NormalizedAmountVnd, now);
            }
            else
            {
                s.Status = s.TotalSteps > 1 ? "Level1Review" : "Submitted";
                s.CurrentStepNo = 1;
                s.SubmittedAt = now;
            }
            await AppendAuditAsync(s, "Submit", fromStatus, s.Status, actorEmail, "Submitter", dto.Note);
            await db.SaveChangesAsync();
            return BuildSubResult(s);
        }

        if (act.Equals("Void", StringComparison.OrdinalIgnoreCase))
        {
            if (s.Status != "Approved") throw new InvalidOperationException("Chỉ có thể thu hồi (Void) hồ sơ Đã phê duyệt.");
            if (string.IsNullOrWhiteSpace(dto.Note)) throw new InvalidOperationException("Thu hồi quyết định bắt buộc nhập lý do.");
            s.Status = "Voided";
            s.VoidedBy = actorEmail;
            s.VoidReason = dto.Note.Trim();
            s.VoidedAt = now;
            await AppendAuditAsync(s, "Void", fromStatus, s.Status, actorEmail, "FinanceController", dto.Note);
            await db.SaveChangesAsync();
            return BuildSubResult(s);
        }

        if (act.Equals("Withdraw", StringComparison.OrdinalIgnoreCase))
        {
            if (s.Status is "Approved" or "Rejected" or "Voided")
                throw new InvalidOperationException($"Hồ sơ {s.SubmissionCode} đã đóng ({s.Status}), không thể rút.");
            s.Status = "Withdrawn";
            s.ReviewNote = dto.Note?.Trim();
            await AppendAuditAsync(s, "Withdraw", fromStatus, s.Status, actorEmail, "Submitter", dto.Note);
            await db.SaveChangesAsync();
            return BuildSubResult(s);
        }

        if (act.Equals("Resubmit", StringComparison.OrdinalIgnoreCase))
        {
            if (s.Status is not ("ReturnedForRevision" or "Draft"))
                throw new InvalidOperationException($"Hồ sơ {s.SubmissionCode} không ở trạng thái chờ bổ sung.");
            var f = await db.DynamicForms.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == s.FormId);
            var payload = (dto.UpdatedData != null && dto.UpdatedData.Count > 0)
                ? dto.UpdatedData
                : ParsePayloadElements(s.DataJson);
            if (f != null)
                ValidatePayloadAgainstSchema(ParseSchema(f.SchemaJson), payload, ParseValidationRules(f.ValidationRulesJson));

            if (dto.UpdatedData != null && dto.UpdatedData.Count > 0)
            {
                var json = JsonSerializer.Serialize(dto.UpdatedData, JsonOpts);
                s.DataJson = json;
                s.PayloadSha256 = Sha256Hex(json);
                s.NormalizedAmountVnd = ExtractNormalizedAmount(dto.UpdatedData) ?? s.NormalizedAmountVnd;
                var prevRevNo = await db.SubmissionRevisions.Where(r => r.SubmissionId == s.Id).Select(r => (int?)r.VersionNo).MaxAsync() ?? 0;
                db.SubmissionRevisions.Add(new SubmissionRevision
                {
                    OrgId = s.OrgId, SubmissionId = s.Id, VersionNo = prevRevNo + 1,
                    DataJson = json, ChangedBy = actorEmail, ChangeNote = dto.Note?.Trim() ?? "Cập nhật bổ sung nội bộ",
                    PayloadSha256 = s.PayloadSha256, CreatedAt = now
                });
            }
            s.ResubmitCount += 1;
            s.ReviewNote = dto.Note?.Trim();

            var hasTasks = await db.ApprovalTasks.AnyAsync(t => t.SubmissionId == s.Id);
            if (fromStatus == "Draft" || !hasTasks)
            {
                if (f != null)
                {
                    var (_, effectiveWorkflowId, wfSteps, slaHours) = await ResolveWorkflowPlanAsync(f, s.NormalizedAmountVnd);
                    s.WorkflowId = effectiveWorkflowId;
                    s.TotalSteps = Math.Max(1, wfSteps.Count);
                    s.CurrentStepNo = 1;
                    s.Status = wfSteps.Count > 0 ? "Level1Review" : "Submitted";
                    s.DueAt = now.AddHours(slaHours);
                    s.SubmittedAt = now;
                    if (!hasTasks)
                        await CreateApprovalTasksAsync(s, f, wfSteps, s.NormalizedAmountVnd, now);
                }
                else
                {
                    s.CurrentStepNo = Math.Max(1, s.CurrentStepNo);
                    s.Status = LevelReviewStatus(s.CurrentStepNo);
                }
            }
            else
            {
                s.Status = LevelReviewStatus(s.CurrentStepNo);
                var task = await db.ApprovalTasks.FirstOrDefaultAsync(t => t.SubmissionId == s.Id && t.StepNo == Math.Max(1, s.CurrentStepNo));
                if (task != null) { task.Status = "Pending"; task.DueAt = now.AddHours(24); }
            }
            await AppendAuditAsync(s, "Resubmit", fromStatus, s.Status, actorEmail, "Submitter", dto.Note);
            await db.SaveChangesAsync();
            return BuildSubResult(s);
        }

        if (roles != null && !act.Equals("Escalate", StringComparison.OrdinalIgnoreCase) && !AccessRules.CanApproveAny(roles))
        {
            var assignee = await db.ApprovalTasks.Where(t => t.SubmissionId == s.Id && (t.Status == "Pending" || t.Status == "Escalated")).OrderBy(t => t.StepNo).Select(t => t.AssignedTo).FirstOrDefaultAsync();
            if (!string.IsNullOrWhiteSpace(assignee) && !(await ActsAsAsync(actorEmail, roles)).Contains(assignee))
                throw new InvalidOperationException($"Bước này được giao cho {assignee}. Bạn cần được giao hoặc được ủy quyền mới xử lý được.");
        }

        // Review actions: Approve | Reject | ReturnForRevision | Escalate
        if (!IsReviewableStatus(s.Status))
            throw new InvalidOperationException($"Hồ sơ {s.SubmissionCode} đã xử lý ({s.Status}), không thể duyệt lại.");

        if (act.Equals("Approve", StringComparison.OrdinalIgnoreCase))
        {
            // Maker != Checker check
            if (!string.IsNullOrWhiteSpace(s.SubmitterEmail) &&
                string.Equals(s.SubmitterEmail, actorEmail, StringComparison.OrdinalIgnoreCase))
            {
                bool allowSelf = s.WorkflowId.HasValue && await db.WorkflowDefinitions.Where(w => w.Id == s.WorkflowId.Value).Select(w => w.AllowSelfApproval).FirstOrDefaultAsync();
                if (!allowSelf)
                    throw new InvalidOperationException("Vi phạm kiểm soát kép (Maker != Checker): không được tự phê duyệt hồ sơ của chính mình.");
            }

            var tasks = await db.ApprovalTasks.Where(t => t.SubmissionId == s.Id).OrderBy(t => t.StepNo).ToListAsync();
            var curTask = tasks.FirstOrDefault(t => t.Status is "Pending" or "Escalated") ?? tasks.FirstOrDefault(t => t.StepNo == Math.Max(1, s.CurrentStepNo));
            if (curTask != null)
            {
                curTask.Status = "Approved";
                curTask.ActedBy = actorEmail;
                curTask.ActedAt = now;
                curTask.DecisionNote = dto.Note?.Trim();
            }

            s.FirstActionAt ??= now;
            s.Reviewer = actorEmail;
            s.ReviewNote = string.IsNullOrWhiteSpace(dto.Note) ? null : dto.Note.Trim();

            var nextTask = tasks.FirstOrDefault(t => t.Status == "Waiting");
            if (nextTask == null && roles != null && !AccessRules.CanApproveAny(roles) && s.NormalizedAmountVnd is { } amount)
            {
                var email = actorEmail.ToLowerInvariant();
                var limit = await db.MemberRoles.Where(m => m.OrgId == Org && m.IsActive && m.UserEmail.ToLower() == email).Select(m => (decimal?)m.MaxApprovalLimitVnd).FirstOrDefaultAsync();
                if (limit > 0 && amount > limit) throw new InvalidOperationException($"Hồ sơ {amount:N0} đồng vượt hạn mức duyệt {limit:N0} đồng của bạn. Hãy leo thang lên cấp trên.");
            }
            if (nextTask != null)
            {
                nextTask.Status = "Pending";
                nextTask.DueAt = now.AddHours(12);
                s.CurrentStepNo = nextTask.StepNo;
                s.TotalSteps = Math.Max(s.TotalSteps, tasks.Count);
                s.Status = LevelReviewStatus(nextTask.StepNo);
                s.DueAt = nextTask.DueAt;
            }
            else
            {
                s.Status = "Approved";
                s.FinalDecisionAt = now;
                s.ReviewedAt = now;
            }

            await AppendAuditAsync(s, "Approve", fromStatus, s.Status, actorEmail, "Approver", dto.Note);
            await db.SaveChangesAsync();
            return BuildSubResult(s);
        }

        if (act.Equals("ReturnForRevision", StringComparison.OrdinalIgnoreCase))
        {
            var curTask = await db.ApprovalTasks.Where(t => t.SubmissionId == s.Id && (t.Status == "Pending" || t.Status == "Escalated")).OrderBy(t => t.StepNo).FirstOrDefaultAsync();
            if (curTask != null)
            {
                curTask.Status = "Returned";
                curTask.ActedBy = actorEmail;
                curTask.ActedAt = now;
                curTask.DecisionNote = dto.Note?.Trim();
                curTask.ReasonCode = dto.ReasonCode;
            }
            s.FirstActionAt ??= now;
            s.Status = "ReturnedForRevision";
            s.Reviewer = actorEmail;
            s.ReviewNote = string.IsNullOrWhiteSpace(dto.Note) ? "Yêu cầu bổ sung hồ sơ" : dto.Note.Trim();
            s.ReviewedAt = now;
            if (dto.ReturnedFields != null) s.ReturnedFieldsJson = JsonSerializer.Serialize(dto.ReturnedFields, JsonOpts);
            await AppendAuditAsync(s, "ReturnForRevision", fromStatus, s.Status, actorEmail, "Approver", dto.Note);
            await db.SaveChangesAsync();
            return BuildSubResult(s);
        }

        if (act.Equals("Escalate", StringComparison.OrdinalIgnoreCase))
        {
            var curTask = await db.ApprovalTasks.Where(t => t.SubmissionId == s.Id && t.Status == "Pending").OrderBy(t => t.StepNo).FirstOrDefaultAsync();
            if (curTask != null)
            {
                curTask.Status = "Escalated";
                curTask.EscalatedAt = now;
                curTask.DecisionNote = dto.Note?.Trim() ?? "Leo thang SLA lên cấp trên";
            }
            s.Status = "Escalated";
            s.Priority = "Critical";
            s.ReviewNote = dto.Note?.Trim() ?? s.ReviewNote;
            await AppendAuditAsync(s, "Escalate", fromStatus, s.Status, actorEmail, "ProcessOwner", dto.Note);
            await db.SaveChangesAsync();
            return BuildSubResult(s);
        }

        if (act.Equals("Reject", StringComparison.OrdinalIgnoreCase))
        {
            var curTask = await db.ApprovalTasks.Where(t => t.SubmissionId == s.Id && (t.Status == "Pending" || t.Status == "Escalated")).OrderBy(t => t.StepNo).FirstOrDefaultAsync();
            if (curTask != null)
            {
                curTask.Status = "Rejected";
                curTask.ActedBy = actorEmail;
                curTask.ActedAt = now;
                curTask.DecisionNote = dto.Note?.Trim();
                curTask.ReasonCode = dto.ReasonCode;
            }
            s.FirstActionAt ??= now;
            s.FinalDecisionAt = now;
            s.Status = "Rejected";
            s.Reviewer = actorEmail;
            s.ReviewNote = string.IsNullOrWhiteSpace(dto.Note) ? null : dto.Note.Trim();
            s.ReviewedAt = now;
            await AppendAuditAsync(s, "Reject", fromStatus, s.Status, actorEmail, "Approver", dto.Note);
            await db.SaveChangesAsync();
            return BuildSubResult(s);
        }

        throw new InvalidOperationException($"Hành động không hợp lệ: {act}");
    }

    public async Task<object?> GetSubmissionRevisionsAsync(long id)
    {
        var s = await db.FormSubmissions.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id);
        if (s is null) return null;
        var revs = await db.SubmissionRevisions.AsNoTracking().Where(r => r.OrgId == Org && r.SubmissionId == id)
            .OrderByDescending(r => r.VersionNo).ToListAsync();
        return new
        {
            submissionId = s.Id,
            s.SubmissionCode,
            items = revs.Select(r => new
            {
                r.Id, r.VersionNo, data = ParseData(r.DataJson), r.ChangedBy,
                ChangeNote = TrackingCapabilityProjection.Redact(r.ChangeNote, s.TrackingTokenHash), r.PayloadSha256, r.CreatedAt
            })
        };
    }

    public async Task<object> SweepSlaEscalationsAsync(string? actor = null, bool allOrgs = false)
    {
        var now = DateTime.Now;
        var overdue = db.ApprovalTasks.Where(t => (allOrgs || t.OrgId == Org) && t.Status == "Pending" && t.DueAt != null && t.DueAt < now);
        var subIds = await overdue.Select(t => t.SubmissionId).Distinct().ToListAsync();
        var escalatedCodes = new List<string>();
        var swept = 0;

        // Lưu từng hồ sơ. Trạng thái hồ sơ là khóa chống ghi đè: tiến trình khác hoặc người duyệt vừa xử lý thì hồ sơ đó được bỏ qua,
        // các hồ sơ còn lại vẫn leo thang.
        foreach (var subId in subIds)
        {
            var tasks = await overdue.Where(t => t.SubmissionId == subId).ToListAsync();
            var sub = await db.FormSubmissions.FirstOrDefaultAsync(s => s.Id == subId);
            var active = sub != null && IsActivePending(sub.Status) && sub.Status != "Escalated";
            foreach (var t in tasks)
            {
                t.Status = "Escalated";
                t.EscalatedAt = now;
                t.DecisionNote = "Tự động leo thang SLA do quá hạn xử lý";
            }
            if (active && tasks.Count > 0)
            {
                var prev = sub!.Status;
                sub.Status = "Escalated";
                sub.Priority = "Critical";
                await AppendAuditAsync(sub, "SlaEscalate", prev, "Escalated", actor ?? "system-sla-worker", "SlaEngine", $"Quá hạn SLA bước {tasks[0].StepNo} ({tasks[0].StepName})");
            }
            try { await db.SaveChangesAsync(); }
            catch (DbUpdateConcurrencyException) { db.ChangeTracker.Clear(); continue; }
            swept += tasks.Count;
            if (active && tasks.Count > 0) escalatedCodes.Add(sub!.SubmissionCode);
        }
        return new { sweptTasks = swept, escalatedCount = escalatedCodes.Count, escalatedCodes, checkedAt = now };
    }

    private object BuildSubResult(FormSubmission s) => new
    {
        s.Id, s.SubmissionCode, s.Status, s.CurrentStepNo, s.TotalSteps,
        s.Reviewer, ReviewNote = TrackingCapabilityProjection.Redact(s.ReviewNote, s.TrackingTokenHash),
        s.DueAt, s.ReviewedAt, s.VoidedBy, VoidReason = TrackingCapabilityProjection.Redact(s.VoidReason, s.TrackingTokenHash)
    };

    private async Task AppendAuditAsync(FormSubmission s, string action, string fromStatus, string toStatus, string actorEmail, string actorRole, string? note)
    {
        var prev = await db.AuditLogs.Where(a => a.OrgId == s.OrgId && a.SubmissionId == s.Id).OrderByDescending(a => a.Id).Select(a => a.EntryHash).FirstOrDefaultAsync() ?? "GENESIS";
        var payloadHash = s.PayloadSha256 ?? Sha256Hex(s.DataJson);
        var entryHash = Sha256Hex($"{prev}|{s.SubmissionCode}|{action}|{toStatus}|{actorEmail}");
        db.AuditLogs.Add(new SubmissionAuditLog
        {
            OrgId = s.OrgId,
            SubmissionId = s.Id,
            Action = action,
            FromStatus = fromStatus,
            ToStatus = toStatus,
            ActorEmail = actorEmail,
            ActorRole = actorRole,
            DetailJson = JsonSerializer.Serialize(new { note = TrackingCapabilityProjection.Redact(note ?? "", s.TrackingTokenHash) }),
            PayloadSha256 = payloadHash,
            PrevHash = prev,
            EntryHash = entryHash,
            CreatedAt = DateTime.Now
        });
    }

    // Legacy audit rows may contain a public tracking capability. Never return arbitrary audit JSON.
    private static (string? DetailJson, string? Note) ProjectAuditDetail(string? detailJson, string? trackingTokenHash)
    {
        if (string.IsNullOrWhiteSpace(detailJson) || detailJson.Length > TrackingCapabilityProjection.MaxChars) return (null, null);
        try
        {
            using var doc = JsonDocument.Parse(detailJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return (null, null);

            var capabilities = doc.RootElement.EnumerateObject()
                .Where(p => p.Name.Equals("trackingToken", StringComparison.OrdinalIgnoreCase) &&
                            p.Value.ValueKind == JsonValueKind.String)
                .Select(p => p.Value.GetString()).Where(s => s is { Length: 12 } && s.All(TrackingCapabilityProjection.IsHex))
                .Take(17).ToArray();
            if (capabilities.Length > 16) return (null, null);
            var safe = new Dictionary<string, string?>();
            foreach (var key in new[] { "formCode", "authorityRule", "note" })
            {
                if (!doc.RootElement.TryGetProperty(key, out var value)) continue;
                if (value.ValueKind == JsonValueKind.Null) { safe[key] = null; continue; }
                if (value.ValueKind != JsonValueKind.String) continue;
                var text = TrackingCapabilityProjection.Redact(value.GetString(), trackingTokenHash);
                foreach (var capability in capabilities)
                    text = text?.Replace(capability!, "[redacted]", StringComparison.OrdinalIgnoreCase);
                safe[key] = text;
            }

            safe.TryGetValue("note", out var note);
            return (safe.Count == 0 ? null : JsonSerializer.Serialize(safe),
                string.IsNullOrWhiteSpace(note) ? null : note);
        }
        catch (JsonException)
        {
            // Invalid stored JSON is not a reason to reveal it or include it in logs.
            return (null, null);
        }
    }

    public async Task<(string FileName, byte[] Content)?> ExportFormCsvAsync(long formId)
    {
        var f = await db.DynamicForms.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == formId);
        if (f is null) return null;
        var fields = ParseSchema(f.SchemaJson);
        var subs = await db.FormSubmissions.AsNoTracking().Where(s => s.OrgId == Org && s.FormId == f.Id)
            .OrderByDescending(s => s.Id).ToListAsync();

        var sb = new StringBuilder();
        var headers = new List<string> { "MaHoSo", "NguoiNop", "Email", "TrangThai", "NgayNop", "NguoiDuyet", "GhiChuDuyet" };
        headers.AddRange(fields.Select(x => x.Label));
        sb.AppendLine(string.Join(",", headers.Select(SafeCsvCell)));

        foreach (var s in subs)
        {
            var data = ParseData(s.DataJson);
            var row = new List<string?>
            {
                s.SubmissionCode, s.SubmitterName, s.SubmitterEmail, s.Status,
                s.SubmittedAt.ToString("yyyy-MM-dd HH:mm"), s.Reviewer, TrackingCapabilityProjection.Redact(s.ReviewNote, s.TrackingTokenHash)
            };
            foreach (var fld in fields)
                row.Add(data.TryGetValue(fld.Name, out var v) ? v?.ToString() ?? "" : "");
            sb.AppendLine(string.Join(",", row.Select(SafeCsvCell)));
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        return ($"{f.Code.ToLowerInvariant()}-submissions.csv", bytes);
    }
}
