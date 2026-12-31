using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using MiniForm.Data;
using MiniForm.Models;

namespace MiniForm.Services;

public sealed record TableExportDto(string? Title, string? Subtitle, string? SheetName, List<string>? Columns, List<List<string?>>? Rows, bool? Landscape = null, string? FileName = null);

public interface IFormExportService
{
    Task<(string FileName, byte[] Content)> ExportFormsExcelAsync(CancellationToken ct = default);
    Task<(string FileName, byte[] Content)?> ExportFormSummaryPdfAsync(long formId, CancellationToken ct = default);
    Task<(string FileName, byte[] Content)?> ExportSubmissionPdfAsync(long submissionId, CancellationToken ct = default);
    Task<(string FileName, byte[] Content)?> ExportTemplateLedgerPdfAsync(long templateId, CancellationToken ct = default);
    Task<(string FileName, byte[] Content)> ExportBiOverviewPdfAsync(CancellationToken ct = default);
    (string FileName, byte[] Content) ExportTableExcel(TableExportDto dto);
    (string FileName, byte[] Content) ExportTablePdf(TableExportDto dto);
}

public sealed class FormExportService(AppDbContext db, ITenantContext tenant) : IFormExportService
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);
    private Guid Org => tenant.OrgId;

    static FormExportService()
    {
        MiniFormPdfWriter.EnsureFontResolver();
    }

    public async Task<(string FileName, byte[] Content)> ExportFormsExcelAsync(CancellationToken ct = default)
    {
        var orgName = await db.Orgs.Where(o => o.Id == Org).Select(o => o.Name).FirstOrDefaultAsync(ct) ?? "MiniForm";
        var forms = await db.DynamicForms.AsNoTracking().Where(f => f.OrgId == Org).OrderByDescending(f => f.Id).ToListAsync(ct);
        var subs = await db.FormSubmissions.AsNoTracking().Where(s => s.OrgId == Org).OrderByDescending(s => s.Id).ToListAsync(ct);
        var formById = forms.ToDictionary(f => f.Id);

        using var wb = new XLWorkbook();

        var wsForms = wb.Worksheets.Add("Danh sách Biểu mẫu");
        var formHeaders = new (string Title, double Width)[]
        {
            ("STT", 7), ("Mã biểu mẫu", 18), ("Tiêu đề biểu mẫu", 36), ("Danh mục", 18),
            ("Slug công khai", 24), ("Phiên bản", 12), ("Trạng thái", 14), ("Số trường", 12),
            ("Tổng phiếu nộp", 16), ("Đang chờ duyệt", 15), ("Đã duyệt", 13), ("Từ chối", 12),
            ("Người tạo", 24), ("Ngày phát hành", 20), ("Ngày tạo", 20)
        };
        StyleHeaderRow(wsForms, formHeaders);

        for (int i = 0; i < forms.Count; i++)
        {
            var f = forms[i];
            int row = i + 2;
            var fields = ParseSchema(f.SchemaJson);
            var fSubs = subs.Where(s => s.FormId == f.Id).ToList();

            wsForms.Cell(row, 1).Value = i + 1;
            wsForms.Cell(row, 2).Value = f.Code;
            wsForms.Cell(row, 3).Value = f.Title;
            wsForms.Cell(row, 4).Value = f.Category;
            wsForms.Cell(row, 5).Value = f.PublicSlug;
            wsForms.Cell(row, 6).Value = f.Version;
            wsForms.Cell(row, 7).Value = f.Status;
            wsForms.Cell(row, 8).Value = fields.Count;
            wsForms.Cell(row, 9).Value = fSubs.Count;
            wsForms.Cell(row, 10).Value = fSubs.Count(s => IsActivePendingStatus(s.Status));
            wsForms.Cell(row, 11).Value = fSubs.Count(s => s.Status == "Approved");
            wsForms.Cell(row, 12).Value = fSubs.Count(s => s.Status == "Rejected");
            wsForms.Cell(row, 13).Value = f.CreatedBy;
            wsForms.Cell(row, 14).Value = f.PublishedAt?.ToString("yyyy-MM-dd HH:mm") ?? "—";
            wsForms.Cell(row, 15).Value = f.CreatedAt.ToString("yyyy-MM-dd HH:mm");

            if (i % 2 == 1)
                wsForms.Range(row, 1, row, formHeaders.Length).Style.Fill.BackgroundColor = XLColor.FromHtml("#F8FAFC");
        }
        wsForms.Range(1, 1, Math.Max(1, forms.Count + 1), formHeaders.Length).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;

        var wsSubs = wb.Worksheets.Add("Phiếu nộp Submissions");
        var subHeaders = new (string Title, double Width)[]
        {
            ("STT", 7), ("Mã hồ sơ", 20), ("Mã biểu mẫu", 18), ("Tên biểu mẫu", 34),
            ("Người nộp", 24), ("Email người nộp", 26), ("Trạng thái", 18), ("Bước duyệt", 12),
            ("Giá trị (VNĐ)", 16), ("Thời gian nộp", 20), ("Người duyệt", 22), ("Thời gian duyệt", 20),
            ("Ghi chú xử lý", 30), ("Dữ liệu kê khai", 54)
        };
        StyleHeaderRow(wsSubs, subHeaders);

        for (int i = 0; i < subs.Count; i++)
        {
            var s = subs[i];
            int row = i + 2;
            formById.TryGetValue(s.FormId, out var form);
            var data = ParseData(s.DataJson);
            var fields = form != null ? ParseSchema(form.SchemaJson) : [];
            var summaryText = FormatSubmissionDataSummary(fields, data);

            wsSubs.Cell(row, 1).Value = i + 1;
            wsSubs.Cell(row, 2).Value = s.SubmissionCode;
            wsSubs.Cell(row, 3).Value = form?.Code ?? "—";
            wsSubs.Cell(row, 4).Value = form?.Title ?? "—";
            wsSubs.Cell(row, 5).Value = s.SubmitterName;
            wsSubs.Cell(row, 6).Value = s.SubmitterEmail ?? "—";
            wsSubs.Cell(row, 7).Value = s.Status;
            wsSubs.Cell(row, 8).Value = $"{s.CurrentStepNo}/{Math.Max(1, s.TotalSteps)}";
            wsSubs.Cell(row, 9).Value = s.NormalizedAmountVnd.HasValue ? (double)s.NormalizedAmountVnd.Value : 0;
            wsSubs.Cell(row, 9).Style.NumberFormat.Format = "#,##0";
            wsSubs.Cell(row, 10).Value = s.SubmittedAt.ToString("yyyy-MM-dd HH:mm");
            wsSubs.Cell(row, 11).Value = s.Reviewer ?? "—";
            wsSubs.Cell(row, 12).Value = s.ReviewedAt?.ToString("yyyy-MM-dd HH:mm") ?? "—";
            wsSubs.Cell(row, 13).Value = TrackingCapabilityProjection.Redact(s.ReviewNote, s.TrackingTokenHash) ?? "—";
            wsSubs.Cell(row, 14).Value = summaryText;
            wsSubs.Cell(row, 14).Style.Alignment.WrapText = true;

            if (i % 2 == 1)
                wsSubs.Range(row, 1, row, subHeaders.Length).Style.Fill.BackgroundColor = XLColor.FromHtml("#F8FAFC");
        }
        wsSubs.Range(1, 1, Math.Max(1, subs.Count + 1), subHeaders.Length).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;

        var wsMeta = wb.Worksheets.Add("Thông tin Xuất");
        StyleHeaderRow(wsMeta, [("Chỉ tiêu", 32), ("Giá trị", 42)]);
        var metaRows = new (string Key, string Val)[]
        {
            ("Đơn vị / Tổ chức", orgName),
            ("Hệ thống", "MiniForm — Enterprise Dynamic Forms & Approval Workflow"),
            ("Thời gian xuất", DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss")),
            ("Tổng số biểu mẫu", forms.Count.ToString()),
            ("Biểu mẫu đã phát hành (Published)", forms.Count(f => f.Status == "Published").ToString()),
            ("Tổng số phiếu nộp", subs.Count.ToString()),
            ("Phiếu đang chờ / đang duyệt", subs.Count(s => IsActivePendingStatus(s.Status)).ToString()),
            ("Phiếu đã duyệt (Approved)", subs.Count(s => s.Status == "Approved").ToString()),
            ("Phiếu từ chối (Rejected)", subs.Count(s => s.Status == "Rejected").ToString())
        };
        for (int i = 0; i < metaRows.Length; i++)
        {
            wsMeta.Cell(i + 2, 1).Value = metaRows[i].Key;
            wsMeta.Cell(i + 2, 1).Style.Font.Bold = true;
            wsMeta.Cell(i + 2, 2).Value = metaRows[i].Val;
        }

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ($"miniform-bieu-mau-{DateTime.Now:yyyyMMdd}.xlsx", ms.ToArray());
    }

    public async Task<(string FileName, byte[] Content)?> ExportFormSummaryPdfAsync(long formId, CancellationToken ct = default)
    {
        var form = await db.DynamicForms.FirstOrDefaultAsync(f => f.OrgId == Org && f.Id == formId, ct);
        if (form is null) return null;

        var orgName = await db.Orgs.Where(o => o.Id == Org).Select(o => o.Name).FirstOrDefaultAsync(ct) ?? "MiniForm";
        var subs = await db.FormSubmissions.AsNoTracking().Where(s => s.OrgId == Org && s.FormId == form.Id)
            .OrderByDescending(s => s.Id).ToListAsync(ct);
        var fields = ParseSchema(form.SchemaJson);

        int pending = subs.Count(s => IsActivePendingStatus(s.Status));
        int approved = subs.Count(s => s.Status == "Approved");
        int rejected = subs.Count(s => s.Status == "Rejected");

        using var pdf = new MiniFormPdfWriter(
            orgName.ToUpperInvariant(),
            "BÁO CÁO TỔNG HỢP BIỂU MẪU & PHIẾU NỘP",
            $"{form.Code} — {form.Title}",
            [
                $"Phiên bản: v{form.Version}",
                $"Trạng thái: {form.Status}",
                $"Ngày xuất: {DateTime.Now:dd/MM/yyyy HH:mm}"
            ],
            $"MiniForm · {orgName} · Báo cáo tổng hợp biểu mẫu {form.Code}");

        pdf.AddSummaryBox(
            $"Danh mục: {form.Category}   |   Slug công khai: /f/{form.PublicSlug}   |   Người tạo: {form.CreatedBy}",
            $"Mô tả: {(string.IsNullOrWhiteSpace(form.Description) ? "—" : form.Description)}");

        pdf.AddKpiRow([
            ("Tổng phiếu nộp", subs.Count.ToString(), "Hồ sơ ghi nhận"),
            ("Đang xử lý", pending.ToString(), "Chờ / Đang duyệt"),
            ("Đã phê duyệt", approved.ToString(), "Hoàn tất hợp lệ"),
            ("Từ chối", rejected.ToString(), "Không đạt"),
            ("Số trường dữ liệu", fields.Count.ToString(), $"Phiên bản v{form.Version}")
        ]);

        pdf.AddSectionHeading("1. Cấu trúc trường thông tin biểu mẫu");
        pdf.AddTable(
            ["STT", "Nhãn hiển thị", "Khóa trường", "Kiểu dữ liệu", "Bắt buộc"],
            [0.5f, 2.5f, 1.7f, 1.1f, 1.0f],
            fields.Select((fld, i) => (IReadOnlyList<string>)[
                (i + 1).ToString(), fld.Label, fld.Name, fld.Type, fld.Required ? "Bắt buộc" : "Tùy chọn"
            ]).ToList());

        pdf.AddSectionHeading($"2. Danh sách Phiếu nộp ({subs.Count} hồ sơ)");
        pdf.AddTable(
            ["STT", "Mã hồ sơ", "Người nộp", "Email", "Ngày nộp", "Trạng thái", "Người duyệt"],
            [0.45f, 1.3f, 1.5f, 1.6f, 1.1f, 1.15f, 1.3f],
            subs.Take(120).Select((s, i) => (IReadOnlyList<string>)[
                (i + 1).ToString(), s.SubmissionCode, s.SubmitterName, s.SubmitterEmail ?? "—",
                s.SubmittedAt.ToString("dd/MM/yy HH:mm"), StatusLabelShort(s.Status), s.Reviewer ?? "—"
            ]).ToList(),
            "Chưa có phiếu nộp nào cho biểu mẫu này.");

        return ($"{form.Code.ToLowerInvariant()}-summary.pdf", pdf.Finish());
    }

    public async Task<(string FileName, byte[] Content)?> ExportSubmissionPdfAsync(long submissionId, CancellationToken ct = default)
    {
        var sub = await db.FormSubmissions.FirstOrDefaultAsync(s => s.OrgId == Org && s.Id == submissionId, ct);
        if (sub is null) return null;

        var form = await db.DynamicForms.FirstOrDefaultAsync(f => f.OrgId == Org && f.Id == sub.FormId, ct);
        var orgName = await db.Orgs.Where(o => o.Id == Org).Select(o => o.Name).FirstOrDefaultAsync(ct) ?? "MiniForm";
        var tasks = await db.ApprovalTasks.AsNoTracking().Where(t => t.OrgId == Org && t.SubmissionId == sub.Id).OrderBy(t => t.StepNo).ToListAsync(ct);

        string schemaJson = form?.SchemaJson ?? "[]";
        if (sub.FormVersionId.HasValue)
        {
            if (form is null) return null;
            var fv = await db.FormVersions.FirstOrDefaultAsync(v =>
                v.Id == sub.FormVersionId.Value && v.OrgId == sub.OrgId && v.FormId == sub.FormId, ct);
            if (fv is null) return null;
            schemaJson = fv.SchemaJson;
        }
        var fields = ParseSchema(schemaJson);
        var data = ParseData(sub.DataJson);

        var rows = new List<IReadOnlyList<string>>();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int stt = 1;
        foreach (var fld in fields)
        {
            seenKeys.Add(fld.Name);
            data.TryGetValue(fld.Name, out var val);
            rows.Add([stt++.ToString(), fld.Label, FormatFieldValue(val)]);
        }
        foreach (var kv in data)
        {
            if (!seenKeys.Contains(kv.Key))
                rows.Add([stt++.ToString(), kv.Key, FormatFieldValue(kv.Value)]);
        }

        using var pdf = new MiniFormPdfWriter(
            orgName.ToUpperInvariant(),
            "PHIẾU HỒ SƠ & PHÊ DUYỆT ĐA CẤP",
            form != null ? $"{form.Code} — {form.Title}" : $"Biểu mẫu #{sub.FormId}",
            [
                $"Mã hồ sơ: {sub.SubmissionCode}",
                $"Trạng thái: {StatusLabelShort(sub.Status)}",
                $"Ngày in: {DateTime.Now:dd/MM/yyyy HH:mm}"
            ],
            $"MiniForm · {orgName} · Hồ sơ {sub.SubmissionCode} · SHA256: {(sub.PayloadSha256 ?? "—")[..Math.Min(12, (sub.PayloadSha256 ?? "—").Length)]}");

        pdf.AddSectionHeading("I. Thông tin Người nộp & Kiểm soát SLA");
        pdf.AddSummaryBox(
            $"Họ và tên: {sub.SubmitterName}   |   Email: {sub.SubmitterEmail ?? "—"}",
            $"Thời gian nộp: {sub.SubmittedAt:dd/MM/yyyy HH:mm:ss}   |   Hạn SLA: {(sub.DueAt.HasValue ? sub.DueAt.Value.ToString("dd/MM/yyyy HH:mm") : "—")}   |   Ưu tiên: {sub.Priority}",
            $"Phiên bản: {(form != null ? $"v{form.Version} ({form.Category})" : "—")}   |   Giá trị chuẩn hóa: {(sub.NormalizedAmountVnd.HasValue ? sub.NormalizedAmountVnd.Value.ToString("N0") + " VNĐ" : "—")}");

        pdf.AddSectionHeading("II. Nội dung Kê khai Chi tiết");
        pdf.AddTable(["STT", "Chỉ tiêu / Trường thông tin", "Giá trị kê khai"], [0.5f, 2.0f, 3.0f], rows, "Không có dữ liệu kê khai.");

        pdf.AddSectionHeading("III. Lộ trình Thẩm định & Phê duyệt Đa cấp");
        if (tasks.Count > 0)
        {
            pdf.AddTable(
                ["Bước", "Tên bước duyệt", "Người xử lý", "Trạng thái", "Thời gian", "Ý kiến"],
                [0.5f, 1.8f, 1.4f, 1.0f, 1.1f, 1.8f],
                tasks.Select(t => (IReadOnlyList<string>)[
                    t.StepNo.ToString(),
                    t.StepName,
                    t.ActedBy ?? t.AssignedTo,
                    StatusLabelShort(t.Status),
                    t.ActedAt?.ToString("dd/MM/yy HH:mm") ?? "Đang chờ",
                    TrackingCapabilityProjection.Redact(t.DecisionNote, sub.TrackingTokenHash) ?? "—"
                ]).ToList());
        }
        else
        {
            pdf.AddSummaryBox(
                $"Trạng thái: {StatusLabelShort(sub.Status)}   |   Người xử lý: {sub.Reviewer ?? "Chưa phân công"}",
                $"Thời gian xử lý: {sub.ReviewedAt?.ToString("dd/MM/yyyy HH:mm:ss") ?? "Đang chờ"}   |   Ghi chú: {TrackingCapabilityProjection.Redact(sub.ReviewNote, sub.TrackingTokenHash) ?? "—"}");
        }

        pdf.AddSignatureRow("NGƯỜI NỘP HỒ SƠ", sub.SubmitterName, "CÁN BỘ THẨM ĐỊNH", sub.Reviewer ?? "........................", "LÃNH ĐẠO PHÊ DUYỆT", "........................");

        return ($"{sub.SubmissionCode.ToLowerInvariant()}-phieu-ho-so.pdf", pdf.Finish());
    }

    public async Task<(string FileName, byte[] Content)> ExportBiOverviewPdfAsync(CancellationToken ct = default)
    {
        var orgName = await db.Orgs.Where(o => o.Id == Org).Select(o => o.Name).FirstOrDefaultAsync(ct) ?? "MiniForm";
        var forms = await db.DynamicForms.AsNoTracking().Where(f => f.OrgId == Org).OrderByDescending(f => f.Id).ToListAsync(ct);
        var subs = await db.FormSubmissions.AsNoTracking().Where(s => s.OrgId == Org).OrderByDescending(s => s.Id).ToListAsync(ct);
        var tasks = await db.ApprovalTasks.AsNoTracking().Where(t => t.OrgId == Org).ToListAsync(ct);

        var completedWithTimes = subs.Where(s => s.Status is "Approved" or "Rejected" && s.ReviewedAt.HasValue).ToList();
        double avgTat = completedWithTimes.Count > 0
            ? completedWithTimes.Average(s => Math.Max(0.1, (s.ReviewedAt!.Value - s.SubmittedAt).TotalHours))
            : 0;
        int breached = subs.Count(s => (IsActivePendingStatus(s.Status) && s.DueAt.HasValue && DateTime.Now > s.DueAt.Value) || s.Status == "Escalated");
        double breachRate = subs.Count > 0 ? Math.Round(breached * 100.0 / subs.Count, 1) : 0;

        using var pdf = new MiniFormPdfWriter(
            orgName.ToUpperInvariant(),
            "BÁO CÁO QUẢN TRỊ BI & HIỆU SUẤT PHÊ DUYỆT SLA",
            "Thống kê sản lượng biểu mẫu, thời gian xử lý (TAT), tỷ lệ vi phạm SLA & điểm nghẽn",
            [
                $"Tổng biểu mẫu: {forms.Count}",
                $"Tổng hồ sơ: {subs.Count}",
                $"Ngày xuất: {DateTime.Now:dd/MM/yyyy HH:mm}"
            ],
            $"MiniForm Enterprise BI · {orgName}",
            landscape: true);

        pdf.AddKpiRow([
            ("Tổng Biểu mẫu", forms.Count.ToString(), $"{forms.Count(f => f.Status == "Published")} Published"),
            ("Tổng Hồ sơ", subs.Count.ToString(), $"{subs.Count(s => IsActivePendingStatus(s.Status))} Đang xử lý"),
            ("TAT Trung bình", $"{avgTat:F1}h", $"{completedWithTimes.Count} hồ sơ xong"),
            ("Tỷ lệ Trễ SLA", $"{breachRate:F1}%", $"{breached} hồ sơ cảnh báo"),
            ("Tác vụ Bước duyệt", tasks.Count.ToString(), $"{tasks.Count(t => t.Status == "Pending")} đang chờ")
        ]);

        pdf.AddSectionHeading("1. Sản lượng Hồ sơ theo Biểu mẫu");
        var byForm = forms.Select(f =>
        {
            var fs = subs.Where(s => s.FormId == f.Id).ToList();
            return (IReadOnlyList<string>)[
                f.Code, f.Title, f.Category, f.Status,
                fs.Count.ToString(),
                fs.Count(s => IsActivePendingStatus(s.Status)).ToString(),
                fs.Count(s => s.Status == "Approved").ToString(),
                fs.Count(s => s.Status == "Rejected").ToString()
            ];
        }).ToList();
        pdf.AddTable(["Mã BM", "Tiêu đề Biểu mẫu", "Danh mục", "Trạng thái", "Tổng", "Đang duyệt", "Đã duyệt", "Từ chối"],
            [1.2f, 2.6f, 1.2f, 1.0f, 0.7f, 0.9f, 0.8f, 0.8f], byForm);

        return ($"miniform-bi-sla-{DateTime.Now:yyyyMMdd}.pdf", pdf.Finish());
    }

    public async Task<(string FileName, byte[] Content)?> ExportTemplateLedgerPdfAsync(long templateId, CancellationToken ct = default)
    {
        var t = await db.Templates.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == templateId, ct);
        if (t is null) return null;

        var orgName = await db.Orgs.Where(o => o.Id == Org).Select(o => o.Name).FirstOrDefaultAsync(ct) ?? "MiniForm";
        var issued = await db.Issued.AsNoTracking().Where(i => i.OrgId == Org && i.TemplateId == t.Id).OrderByDescending(i => i.No).Take(200).ToListAsync(ct);
        int used = await db.Issued.AsNoTracking().CountAsync(i => i.OrgId == Org && i.TemplateId == t.Id && i.Status == "Used", ct);
        int cancelled = await db.Issued.AsNoTracking().CountAsync(i => i.OrgId == Org && i.TemplateId == t.Id && i.Status == "Cancelled", ct);
        long total = Math.Max(0L, t.ToNo - t.FromNo + 1);
        long remaining = Math.Max(0L, t.ToNo - t.NextNo + 1);

        using var pdf = new MiniFormPdfWriter(
            orgName.ToUpperInvariant(),
            "SỔ ĐỐI SOÁT CẤP PHÁT & HỦY PHÔI ẤN CHỈ (MẪU BC26)",
            $"Mẫu số: {t.TemplateNo}   |   Ký hiệu: {t.Symbol}   |   Loại: {t.FormType}",
            [
                $"Dải số: {t.FromNo:0000000} – {t.ToNo:0000000}",
                $"Trạng thái: {t.Status}",
                $"Ngày in: {DateTime.Now:dd/MM/yyyy HH:mm}"
            ],
            $"MiniForm Enterprise · {orgName} · Đối soát phôi {t.TemplateNo}-{t.Symbol}");

        pdf.AddKpiRow([
            ("Tổng phát hành", total.ToString(), $"{t.FromNo} → {t.ToNo}"),
            ("Đã cấp sử dụng", used.ToString(), "Số hợp lệ"),
            ("Đã hủy / Xóa bỏ", cancelled.ToString(), "Có lý do kiểm soát"),
            ("Tồn còn lại", remaining.ToString(), $"Số kế tiếp: #{t.NextNo}")
        ]);

        pdf.AddSectionHeading("Chi tiết các số Serial đã cấp phát & hủy");
        pdf.AddTable(
            ["Số TT", "Serial ấn chỉ", "Trạng thái", "Chứng từ tham chiếu", "Số thay thế / Lý do hủy", "Thời gian"],
            [0.5f, 1.3f, 0.9f, 1.5f, 2.0f, 1.2f],
            issued.Select((x, i) => (IReadOnlyList<string>)[
                (i + 1).ToString(),
                x.Serial,
                x.Status == "Cancelled" ? "Đã hủy" : "Đã sử dụng",
                x.RefNo ?? "—",
                x.Status == "Cancelled"
                    ? $"{x.CancelReason ?? "Hủy"}{(string.IsNullOrWhiteSpace(x.ReplacedBySerial) ? "" : $" -> Thay bằng {x.ReplacedBySerial}")}"
                    : "Cấp hợp lệ",
                x.At.ToString("dd/MM/yy HH:mm")
            ]).ToList(),
            "Chưa phát sinh giao dịch cấp phát phôi nào.");

        pdf.AddSignatureRow("NGƯỜI LẬP SỔ", "........................", "KẾ TOÁN ẤN CHỈ", "........................", "GIÁM ĐỐC / ĐẠI DIỆN", "........................");
        return ($"so-phoi-{t.Symbol.ToLowerInvariant()}-{DateTime.Now:yyyyMMdd}.pdf", pdf.Finish());
    }

    public (string FileName, byte[] Content) ExportTableExcel(TableExportDto dto)
    {
        var cols = dto.Columns is { Count: > 0 } ? dto.Columns : ["Cột 1"];
        var rows = dto.Rows ?? [];
        var title = string.IsNullOrWhiteSpace(dto.Title) ? "Dữ liệu MiniForm" : dto.Title.Trim();
        var sheetName = string.IsNullOrWhiteSpace(dto.SheetName) ? "DuLieu" : dto.SheetName.Trim();
        if (sheetName.Length > 30) sheetName = sheetName[..30];

        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(sheetName);
        var headers = cols.Select(c => (c, Math.Max(14.0, Math.Min(38.0, c.Length + 8.0)))).ToArray();
        StyleHeaderRow(ws, headers);
        for (int r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            for (int c = 0; c < cols.Count; c++)
                ws.Cell(r + 2, c + 1).Value = c < row.Count ? (row[c] ?? "") : "";
            if (r % 2 == 1)
                ws.Range(r + 2, 1, r + 2, cols.Count).Style.Fill.BackgroundColor = XLColor.FromHtml("#F8FAFC");
        }
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        var fileName = SanitizeFileName(dto.FileName, $"miniform-export-{DateTime.Now:yyyyMMdd-HHmm}", ".xlsx");
        return (fileName, ms.ToArray());
    }

    public (string FileName, byte[] Content) ExportTablePdf(TableExportDto dto)
    {
        var cols = dto.Columns is { Count: > 0 } ? dto.Columns : ["Cột 1"];
        var rows = (dto.Rows ?? []).Take(180).Select(r => (IReadOnlyList<string>)cols.Select((_, i) => i < r.Count ? (r[i] ?? "—") : "—").ToList()).ToList();
        var title = string.IsNullOrWhiteSpace(dto.Title) ? "BÁO CÁO DỮ LIỆU MINIFORM" : dto.Title.Trim();
        var subtitle = string.IsNullOrWhiteSpace(dto.Subtitle) ? "Trích xuất từ nền tảng MiniForm Enterprise" : dto.Subtitle.Trim();
        var landscape = dto.Landscape ?? (cols.Count > 5);

        using var pdf = new MiniFormPdfWriter(
            "MINIFORM ENTERPRISE",
            title,
            subtitle,
            [$"Số dòng: {rows.Count}", $"Số cột: {cols.Count}", $"Ngày xuất: {DateTime.Now:dd/MM/yyyy HH:mm}"],
            "MiniForm Enterprise Platform",
            landscape);

        var weights = cols.Select(c => (float)Math.Max(1.0, Math.Min(3.0, c.Length / 6.0))).ToArray();
        pdf.AddTable(cols, weights, rows);
        var fileName = SanitizeFileName(dto.FileName, $"miniform-report-{DateTime.Now:yyyyMMdd-HHmm}", ".pdf");
        return (fileName, pdf.Finish());
    }

    private static string SanitizeFileName(string? raw, string fallbackBase, string ext)
    {
        var baseName = string.IsNullOrWhiteSpace(raw) ? fallbackBase : Path.GetFileNameWithoutExtension(raw.Trim());
        var clean = new string(baseName.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '-').ToArray()).Trim('-');
        if (string.IsNullOrWhiteSpace(clean)) clean = fallbackBase;
        return $"{clean}{ext}";
    }

    private static bool IsActivePendingStatus(string status) =>
        FormService.IsActivePending(status);

    private static string StatusLabelShort(string status) => status switch
    {
        "Draft" => "Nháp (Draft)",
        "Submitted" => "Đã nộp",
        "Pending" => "Chờ duyệt",
        "ReturnedForRevision" => "Trả bổ sung",
        "Escalated" => "Leo thang SLA",
        "Approved" => "Đã duyệt",
        "Rejected" => "Từ chối",
        "Withdrawn" => "Đã rút",
        "Voided" => "Đã thu hồi",
        _ when FormService.IsLevelReviewStatus(status) => $"Duyệt Cấp {status[5..^6]}",
        _ => status
    };

    private static void StyleHeaderRow(IXLWorksheet ws, (string Title, double Width)[] headers)
    {
        ws.SheetView.FreezeRows(1);
        ws.Row(1).Height = 26;
        for (int i = 0; i < headers.Length; i++)
        {
            int col = i + 1;
            ws.Column(col).Width = headers[i].Width;
            var cell = ws.Cell(1, col);
            cell.Value = headers[i].Title;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#0F766E");
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Font.Bold = true;
            cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
        }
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

    private static string FormatFieldValue(object? val)
    {
        if (val is null) return "—";
        if (val is JsonElement je)
        {
            return je.ValueKind switch
            {
                JsonValueKind.True => "Có",
                JsonValueKind.False => "Không",
                JsonValueKind.Null or JsonValueKind.Undefined => "—",
                JsonValueKind.String => string.IsNullOrWhiteSpace(je.GetString()) ? "—" : je.GetString()!,
                JsonValueKind.Array => FormatJsonArraySummary(je),
                _ => je.ToString()
            };
        }
        return val.ToString() ?? "—";
    }

    private static string FormatJsonArraySummary(JsonElement arr)
    {
        int count = arr.GetArrayLength();
        if (count == 0) return "0 dòng";
        var lines = new List<string>();
        int idx = 0;
        foreach (var item in arr.EnumerateArray())
        {
            if (idx++ >= 8) break;
            if (item.ValueKind == JsonValueKind.Object)
            {
                var pairs = item.EnumerateObject().Select(p => $"{p.Name}={p.Value}").Take(4);
                lines.Add($"Dòng {idx}: {string.Join(", ", pairs)}");
            }
            else
            {
                lines.Add(item.ToString());
            }
        }
        if (count > 8) lines.Add($"... (+{count - 8} dòng khác)");
        return string.Join(" ; ", lines);
    }

    private static string FormatSubmissionDataSummary(List<FormFieldDef> fields, Dictionary<string, object?> data)
    {
        if (data.Count == 0) return "—";
        var parts = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in fields)
        {
            seen.Add(f.Name);
            if (data.TryGetValue(f.Name, out var v))
                parts.Add($"{f.Label}: {FormatFieldValue(v)}");
        }
        foreach (var kv in data)
        {
            if (!seen.Contains(kv.Key))
                parts.Add($"{kv.Key}: {FormatFieldValue(kv.Value)}");
        }
        return parts.Count == 0 ? "—" : string.Join(" | ", parts);
    }
}
