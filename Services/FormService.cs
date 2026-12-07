using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MiniForm.Data;
using MiniForm.Models;

namespace MiniForm.Services;

public record RegisterTemplateDto(string TemplateNo, string Symbol, long FromNo, long ToNo);
public record AllocateDto(string? RefNo);
public record CancelDto(string? Reason);

public record FormFieldDef(string Name, string Label, string Type, bool Required, string[]? Options = null, string? Placeholder = null);
public record CreateDynamicFormDto(string Code, string Title, string? Description, string? Category, List<FormFieldDef> Fields, string? PublicSlug = null);
public record UpdateDynamicFormDto(string? Title, string? Description, string? Category, List<FormFieldDef>? Fields);
public record SubmitFormDto(string SubmitterName, string? SubmitterEmail, Dictionary<string, JsonElement> Data);
public record ReviewSubmissionDto(bool Approve, string? Note);

public interface IFormService
{
    Task<object> RegisterAsync(RegisterTemplateDto dto);
    Task<object> ListAsync();
    Task<object?> AllocateAsync(long templateId, string? refNo);
    Task<object?> CancelAsync(long templateId, long no, string? reason);
    Task<object?> ReportAsync(long templateId);

    Task<object> DashboardAsync();
    Task<object> ListFormsAsync(string? status = null, string? q = null);
    Task<object?> GetFormAsync(long id);
    Task<object> CreateFormAsync(CreateDynamicFormDto dto, string? actor = null);
    Task<object?> UpdateFormAsync(long id, UpdateDynamicFormDto dto);
    Task<object?> PublishFormAsync(long id);
    Task<object?> ArchiveFormAsync(long id);
    Task<object?> GetPublicFormAsync(string slug);
    Task<object?> SubmitPublicFormAsync(string slug, SubmitFormDto dto);
    Task<object> ListSubmissionsAsync(long? formId = null, string? status = null, string? q = null);
    Task<object?> GetSubmissionAsync(long id);
    Task<object?> ReviewSubmissionAsync(long id, ReviewSubmissionDto dto, string? actor = null);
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

    private static List<FormFieldDef> ParseSchema(string schemaJson)
    {
        try { return JsonSerializer.Deserialize<List<FormFieldDef>>(schemaJson, JsonOpts) ?? []; }
        catch (JsonException) { return []; }
    }

    private static Dictionary<string, object?> ParseData(string dataJson)
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, object?>>(dataJson, JsonOpts) ?? new(); }
        catch (JsonException) { return new(); }
    }

    // ── Phôi / Ấn chỉ (Templates) ───────────────────────────────────────────
    public async Task<object> RegisterAsync(RegisterTemplateDto dto)
    {
        if (dto.ToNo < dto.FromNo) throw new InvalidOperationException("ToNo phải >= FromNo.");
        var sym = dto.Symbol.Trim().ToUpperInvariant();
        var tno = dto.TemplateNo.Trim();
        if (await db.Templates.AnyAsync(t => t.OrgId == Org && t.Symbol == sym && t.TemplateNo == tno))
            throw new InvalidOperationException("Mẫu số + ký hiệu này đã phát hành.");
        var t = new FormTemplate { OrgId = Org, TemplateNo = tno, Symbol = sym, FromNo = dto.FromNo, ToNo = dto.ToNo, NextNo = dto.FromNo, Status = "Active" };
        db.Templates.Add(t);
        await db.SaveChangesAsync();
        return new { t.Id, t.TemplateNo, t.Symbol, t.FromNo, t.ToNo, total = t.ToNo - t.FromNo + 1, status = t.Status };
    }

    public async Task<object> ListAsync()
    {
        var items = await db.Templates.Where(t => t.OrgId == Org).OrderByDescending(t => t.Id).Select(t => new
        {
            t.Id, t.TemplateNo, t.Symbol, t.FromNo, t.ToNo, t.NextNo, t.Status, t.RegisteredAt,
            total = t.ToNo - t.FromNo + 1,
            used = db.Issued.Count(i => i.OrgId == Org && i.TemplateId == t.Id && i.Status == "Used"),
            cancelled = db.Issued.Count(i => i.OrgId == Org && i.TemplateId == t.Id && i.Status == "Cancelled"),
            remaining = t.ToNo - t.NextNo + 1
        }).ToListAsync();
        return new { count = items.Count, items };
    }

    public async Task<object?> AllocateAsync(long templateId, string? refNo)
    {
        var t = await db.Templates.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == templateId);
        if (t is null) return null;
        if (t.Status != "Active" || t.NextNo > t.ToNo) throw new InvalidOperationException("Đã hết dải phôi hoặc template đóng.");
        var no = t.NextNo;
        var serial = Fmt(t.Symbol, no);
        db.Issued.Add(new IssuedForm { OrgId = Org, TemplateId = t.Id, No = no, Serial = serial, Status = "Used", RefNo = refNo });
        t.NextNo = no + 1;
        if (t.NextNo > t.ToNo) t.Status = "Closed";
        await db.SaveChangesAsync();
        return new { serial, no, refNo, remaining = t.ToNo - t.NextNo + 1, templateStatus = t.Status };
    }

    public async Task<object?> CancelAsync(long templateId, long no, string? reason)
    {
        var f = await db.Issued.FirstOrDefaultAsync(x => x.OrgId == Org && x.TemplateId == templateId && x.No == no);
        if (f is null) return null;
        if (f.Status == "Cancelled") return new { f.Serial, f.No, status = f.Status, note = "Đã hủy trước đó." };
        f.Status = "Cancelled"; f.CancelReason = reason; f.At = DateTime.Now;
        await db.SaveChangesAsync();
        return new { f.Serial, f.No, status = f.Status, reason };
    }

    public async Task<object?> ReportAsync(long templateId)
    {
        var t = await db.Templates.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == templateId);
        if (t is null) return null;
        var used = await db.Issued.CountAsync(i => i.OrgId == Org && i.TemplateId == t.Id && i.Status == "Used");
        var cancelled = await db.Issued.CountAsync(i => i.OrgId == Org && i.TemplateId == t.Id && i.Status == "Cancelled");
        var recent = await db.Issued.Where(i => i.OrgId == Org && i.TemplateId == t.Id).OrderByDescending(i => i.No).Take(30)
            .Select(i => new { i.Serial, i.No, i.Status, i.RefNo, i.CancelReason, i.At }).ToListAsync();
        return new
        {
            t.Id, t.TemplateNo, t.Symbol, t.FromNo, t.ToNo, t.NextNo, t.Status, t.RegisteredAt,
            total = t.ToNo - t.FromNo + 1, used, cancelled, remaining = t.ToNo - t.NextNo + 1, recent
        };
    }

    // ── Biểu mẫu động (Dynamic Form Builder → Publish → Public Submission → Review → CSV) ──
    public async Task<object> DashboardAsync()
    {
        var forms = await db.DynamicForms.Where(f => f.OrgId == Org).ToListAsync();
        var subs = await db.FormSubmissions.Where(s => s.OrgId == Org).ToListAsync();
        var templatesCount = await db.Templates.CountAsync(t => t.OrgId == Org);
        var issuedCount = await db.Issued.CountAsync(i => i.OrgId == Org);

        var byForm = forms.Select(f => new
        {
            formCode = f.Code,
            title = f.Title,
            count = subs.Count(s => s.FormId == f.Id)
        }).OrderByDescending(x => x.count).ToList();

        var recentSubmissions = subs.OrderByDescending(s => s.Id).Take(8).Select(s =>
        {
            var form = forms.FirstOrDefault(f => f.Id == s.FormId);
            return new
            {
                s.Id, s.SubmissionCode, s.FormId,
                formCode = form?.Code ?? "—",
                formTitle = form?.Title ?? "—",
                s.SubmitterName, s.SubmitterEmail, s.Status, s.SubmittedAt
            };
        }).ToList();

        return new
        {
            totalForms = forms.Count,
            publishedForms = forms.Count(f => f.Status == "Published"),
            draftForms = forms.Count(f => f.Status == "Draft"),
            totalSubmissions = subs.Count,
            pendingSubmissions = subs.Count(s => s.Status == "Pending"),
            approvedSubmissions = subs.Count(s => s.Status == "Approved"),
            rejectedSubmissions = subs.Count(s => s.Status == "Rejected"),
            templatesCount,
            issuedCount,
            byForm,
            recentSubmissions
        };
    }

    public async Task<object> ListFormsAsync(string? status = null, string? q = null)
    {
        var query = db.DynamicForms.Where(f => f.OrgId == Org);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(f => f.Status == status.Trim());
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pat = $"%{q.Trim()}%";
            query = db.Database.IsNpgsql()
                ? query.Where(f => EF.Functions.ILike(f.Code, pat) || EF.Functions.ILike(f.Title, pat) || EF.Functions.ILike(f.Category, pat))
                : query.Where(f => EF.Functions.Like(f.Code, pat) || EF.Functions.Like(f.Title, pat) || EF.Functions.Like(f.Category, pat));
        }
        var forms = await query.OrderByDescending(f => f.Id).ToListAsync();
        var subCounts = await db.FormSubmissions.Where(s => s.OrgId == Org)
            .GroupBy(s => new { s.FormId, s.Status })
            .Select(g => new { g.Key.FormId, g.Key.Status, Count = g.Count() })
            .ToListAsync();

        var items = forms.Select(f =>
        {
            var fields = ParseSchema(f.SchemaJson);
            return new
            {
                f.Id, f.Code, f.Title, f.Description, f.Category, f.Status, f.PublicSlug, f.Version,
                f.CreatedBy, f.CreatedAt, f.UpdatedAt, f.PublishedAt,
                fieldCount = fields.Count,
                fields,
                submissionsCount = subCounts.Where(x => x.FormId == f.Id).Sum(x => x.Count),
                pendingCount = subCounts.FirstOrDefault(x => x.FormId == f.Id && x.Status == "Pending")?.Count ?? 0
            };
        }).ToList();

        return new { count = items.Count, items };
    }

    public async Task<object?> GetFormAsync(long id)
    {
        var f = await db.DynamicForms.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id);
        if (f is null) return null;
        var subs = await db.FormSubmissions.Where(s => s.OrgId == Org && s.FormId == f.Id)
            .OrderByDescending(s => s.Id).Take(25)
            .Select(s => new { s.Id, s.SubmissionCode, s.SubmitterName, s.SubmitterEmail, s.Status, s.SubmittedAt, s.ReviewedAt, s.Reviewer })
            .ToListAsync();
        return new
        {
            f.Id, f.Code, f.Title, f.Description, f.Category, f.Status, f.PublicSlug, f.Version,
            f.CreatedBy, f.CreatedAt, f.UpdatedAt, f.PublishedAt,
            fields = ParseSchema(f.SchemaJson),
            submissions = subs
        };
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

        var cleanFields = dto.Fields.Select(f => new FormFieldDef(
            string.IsNullOrWhiteSpace(f.Name) ? Slugify(f.Label) : f.Name.Trim(),
            f.Label.Trim(),
            string.IsNullOrWhiteSpace(f.Type) ? "text" : f.Type.Trim().ToLowerInvariant(),
            f.Required,
            f.Options,
            f.Placeholder
        )).ToList();

        var form = new DynamicForm
        {
            OrgId = Org,
            Code = code,
            Title = dto.Title.Trim(),
            Description = dto.Description?.Trim(),
            Category = string.IsNullOrWhiteSpace(dto.Category) ? "Nghiệp vụ" : dto.Category.Trim(),
            SchemaJson = JsonSerializer.Serialize(cleanFields, JsonOpts),
            Status = "Draft",
            PublicSlug = slug,
            Version = 1,
            CreatedBy = string.IsNullOrWhiteSpace(actor) ? "admin" : actor.Trim(),
            CreatedAt = DateTime.Now,
            UpdatedAt = DateTime.Now
        };
        db.DynamicForms.Add(form);
        await db.SaveChangesAsync();
        return new { form.Id, form.Code, form.Title, form.PublicSlug, form.Status, fields = cleanFields };
    }

    public async Task<object?> UpdateFormAsync(long id, UpdateDynamicFormDto dto)
    {
        var f = await db.DynamicForms.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id);
        if (f is null) return null;
        if (!string.IsNullOrWhiteSpace(dto.Title)) f.Title = dto.Title.Trim();
        if (dto.Description != null) f.Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim();
        if (!string.IsNullOrWhiteSpace(dto.Category)) f.Category = dto.Category.Trim();
        if (dto.Fields != null && dto.Fields.Count > 0)
        {
            var cleanFields = dto.Fields.Select(x => new FormFieldDef(
                string.IsNullOrWhiteSpace(x.Name) ? Slugify(x.Label) : x.Name.Trim(),
                x.Label.Trim(),
                string.IsNullOrWhiteSpace(x.Type) ? "text" : x.Type.Trim().ToLowerInvariant(),
                x.Required, x.Options, x.Placeholder)).ToList();
            f.SchemaJson = JsonSerializer.Serialize(cleanFields, JsonOpts);
        }
        if (f.Status == "Published") f.Version += 1;
        f.UpdatedAt = DateTime.Now;
        await db.SaveChangesAsync();
        return new { f.Id, f.Code, f.Title, f.Status, f.Version, fields = ParseSchema(f.SchemaJson) };
    }

    public async Task<object?> PublishFormAsync(long id)
    {
        var f = await db.DynamicForms.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id);
        if (f is null) return null;
        f.Status = "Published";
        f.PublishedAt = DateTime.Now;
        f.UpdatedAt = DateTime.Now;
        await db.SaveChangesAsync();
        return new { f.Id, f.Code, f.PublicSlug, f.Status, f.PublishedAt };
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

    public async Task<object?> GetPublicFormAsync(string slug)
    {
        slug = (slug ?? "").Trim().ToLowerInvariant();
        var f = await db.DynamicForms.FirstOrDefaultAsync(x => x.PublicSlug == slug && x.Status == "Published");
        if (f is null) return null;
        return new
        {
            f.Id, f.Code, f.Title, f.Description, f.Category, f.PublicSlug, f.Version, f.PublishedAt,
            fields = ParseSchema(f.SchemaJson)
        };
    }

    public async Task<object?> SubmitPublicFormAsync(string slug, SubmitFormDto dto)
    {
        slug = (slug ?? "").Trim().ToLowerInvariant();
        var f = await db.DynamicForms.FirstOrDefaultAsync(x => x.PublicSlug == slug && x.Status == "Published");
        if (f is null) return null;
        if (string.IsNullOrWhiteSpace(dto.SubmitterName))
            throw new InvalidOperationException("Cần nhập Họ và tên người nộp hồ sơ.");

        var schema = ParseSchema(f.SchemaJson);
        var payload = dto.Data ?? new Dictionary<string, JsonElement>();
        foreach (var field in schema.Where(x => x.Required))
        {
            if (!payload.TryGetValue(field.Name, out var val) || val.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                throw new InvalidOperationException($"Thiếu trường bắt buộc: {field.Label}.");
            if (val.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(val.GetString()))
                throw new InvalidOperationException($"Thiếu trường bắt buộc: {field.Label}.");
        }

        var seq = await db.FormSubmissions.CountAsync(s => s.OrgId == f.OrgId) + 1;
        var code = $"SUB-{DateTime.Today:yyyyMMdd}-{seq:0000}";
        while (await db.FormSubmissions.AnyAsync(s => s.OrgId == f.OrgId && s.SubmissionCode == code))
            code = $"SUB-{DateTime.Today:yyyyMMdd}-{++seq:0000}";

        var sub = new FormSubmission
        {
            OrgId = f.OrgId,
            FormId = f.Id,
            SubmissionCode = code,
            SubmitterName = dto.SubmitterName.Trim(),
            SubmitterEmail = string.IsNullOrWhiteSpace(dto.SubmitterEmail) ? null : dto.SubmitterEmail.Trim(),
            DataJson = JsonSerializer.Serialize(payload, JsonOpts),
            Status = "Pending",
            SubmittedAt = DateTime.Now
        };
        db.FormSubmissions.Add(sub);
        await db.SaveChangesAsync();
        return new { sub.Id, sub.SubmissionCode, formCode = f.Code, formTitle = f.Title, sub.Status, sub.SubmittedAt };
    }

    public async Task<object> ListSubmissionsAsync(long? formId = null, string? status = null, string? q = null)
    {
        var query = db.FormSubmissions.Where(s => s.OrgId == Org);
        if (formId.HasValue) query = query.Where(s => s.FormId == formId.Value);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(s => s.Status == status.Trim());
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pat = $"%{q.Trim()}%";
            query = db.Database.IsNpgsql()
                ? query.Where(s => EF.Functions.ILike(s.SubmissionCode, pat) || EF.Functions.ILike(s.SubmitterName, pat) || (s.SubmitterEmail != null && EF.Functions.ILike(s.SubmitterEmail, pat)))
                : query.Where(s => EF.Functions.Like(s.SubmissionCode, pat) || EF.Functions.Like(s.SubmitterName, pat) || (s.SubmitterEmail != null && EF.Functions.Like(s.SubmitterEmail, pat)));
        }

        var subs = await query.OrderByDescending(s => s.Id).Take(200).ToListAsync();
        var forms = await db.DynamicForms.Where(f => f.OrgId == Org).ToDictionaryAsync(f => f.Id);

        var items = subs.Select(s =>
        {
            forms.TryGetValue(s.FormId, out var form);
            return new
            {
                s.Id, s.SubmissionCode, s.FormId,
                formCode = form?.Code ?? "—",
                formTitle = form?.Title ?? "—",
                s.SubmitterName, s.SubmitterEmail, s.Status,
                s.Reviewer, s.ReviewNote, s.SubmittedAt, s.ReviewedAt
            };
        }).ToList();

        return new { count = items.Count, items };
    }

    public async Task<object?> GetSubmissionAsync(long id)
    {
        var s = await db.FormSubmissions.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id);
        if (s is null) return null;
        var f = await db.DynamicForms.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == s.FormId);
        return new
        {
            s.Id, s.SubmissionCode, s.FormId,
            formCode = f?.Code ?? "—",
            formTitle = f?.Title ?? "—",
            fields = f != null ? ParseSchema(f.SchemaJson) : [],
            data = ParseData(s.DataJson),
            s.SubmitterName, s.SubmitterEmail, s.Status,
            s.Reviewer, s.ReviewNote, s.SubmittedAt, s.ReviewedAt
        };
    }

    public async Task<object?> ReviewSubmissionAsync(long id, ReviewSubmissionDto dto, string? actor = null)
    {
        var s = await db.FormSubmissions.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id);
        if (s is null) return null;
        if (s.Status != "Pending")
            throw new InvalidOperationException($"Hồ sơ {s.SubmissionCode} đã xử lý ({s.Status}), không thể duyệt lại.");

        s.Status = dto.Approve ? "Approved" : "Rejected";
        s.Reviewer = string.IsNullOrWhiteSpace(actor) ? "admin" : actor.Trim();
        s.ReviewNote = string.IsNullOrWhiteSpace(dto.Note) ? null : dto.Note.Trim();
        s.ReviewedAt = DateTime.Now;
        await db.SaveChangesAsync();
        return new { s.Id, s.SubmissionCode, s.Status, s.Reviewer, s.ReviewNote, s.ReviewedAt };
    }

    public async Task<(string FileName, byte[] Content)?> ExportFormCsvAsync(long formId)
    {
        var f = await db.DynamicForms.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == formId);
        if (f is null) return null;
        var fields = ParseSchema(f.SchemaJson);
        var subs = await db.FormSubmissions.Where(s => s.OrgId == Org && s.FormId == f.Id)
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
                s.SubmittedAt.ToString("yyyy-MM-dd HH:mm"), s.Reviewer, s.ReviewNote
            };
            foreach (var fld in fields)
                row.Add(data.TryGetValue(fld.Name, out var v) ? v?.ToString() ?? "" : "");
            sb.AppendLine(string.Join(",", row.Select(SafeCsvCell)));
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        return ($"{f.Code.ToLowerInvariant()}-submissions.csv", bytes);
    }
}
