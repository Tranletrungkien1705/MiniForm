using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using MiniForm.Data;
using MiniForm.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace MiniForm.Services;

public interface IFormExportService
{
    Task<(string FileName, byte[] Content)> ExportFormsExcelAsync(CancellationToken ct = default);
    Task<(string FileName, byte[] Content)?> ExportFormSummaryPdfAsync(long formId, CancellationToken ct = default);
    Task<(string FileName, byte[] Content)?> ExportSubmissionPdfAsync(long submissionId, CancellationToken ct = default);
}

public sealed class FormExportService(AppDbContext db, ITenantContext tenant) : IFormExportService
{
    private static readonly string PdfFont = OperatingSystem.IsLinux() ? "DejaVu Sans" : "Arial";
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private static readonly Color BrandTeal = Color.FromHex("#0F766E");
    private static readonly Color SlateDark = Color.FromHex("#0F172A");
    private static readonly Color SlateMuted = Color.FromHex("#475569");
    private static readonly Color BorderLight = Color.FromHex("#CBD5E1");
    private static readonly Color SurfaceAlt = Color.FromHex("#F8FAFC");
    private static readonly Color OkColor = Color.FromHex("#059669");
    private static readonly Color WarnColor = Color.FromHex("#D97706");
    private static readonly Color ErrColor = Color.FromHex("#DC2626");

    static FormExportService()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    private Guid Org => tenant.OrgId;

    public async Task<(string FileName, byte[] Content)> ExportFormsExcelAsync(CancellationToken ct = default)
    {
        var orgName = await db.Orgs.Where(o => o.Id == Org).Select(o => o.Name).FirstOrDefaultAsync(ct) ?? "MiniForm";
        var forms = await db.DynamicForms.Where(f => f.OrgId == Org)
            .OrderByDescending(f => f.Id)
            .ToListAsync(ct);
        var subs = await db.FormSubmissions.Where(s => s.OrgId == Org)
            .OrderByDescending(s => s.Id)
            .ToListAsync(ct);

        var formById = forms.ToDictionary(f => f.Id);

        using var wb = new XLWorkbook();

        // Sheet 1: Danh sách Biểu mẫu
        var wsForms = wb.Worksheets.Add("Danh sách Biểu mẫu");
        var formHeaders = new (string Title, double Width)[]
        {
            ("STT", 7),
            ("Mã biểu mẫu", 18),
            ("Tiêu đề biểu mẫu", 36),
            ("Danh mục", 18),
            ("Slug công khai", 24),
            ("Phiên bản", 12),
            ("Trạng thái", 14),
            ("Số trường", 12),
            ("Tổng phiếu nộp", 16),
            ("Chờ duyệt", 13),
            ("Đã duyệt", 13),
            ("Từ chối", 12),
            ("Người tạo", 24),
            ("Ngày phát hành", 20),
            ("Ngày tạo", 20)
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
            wsForms.Cell(row, 10).Value = fSubs.Count(s => s.Status == "Pending");
            wsForms.Cell(row, 11).Value = fSubs.Count(s => s.Status == "Approved");
            wsForms.Cell(row, 12).Value = fSubs.Count(s => s.Status == "Rejected");
            wsForms.Cell(row, 13).Value = f.CreatedBy;
            wsForms.Cell(row, 14).Value = f.PublishedAt?.ToString("yyyy-MM-dd HH:mm") ?? "—";
            wsForms.Cell(row, 15).Value = f.CreatedAt.ToString("yyyy-MM-dd HH:mm");

            if (i % 2 == 1)
                wsForms.Range(row, 1, row, formHeaders.Length).Style.Fill.BackgroundColor = XLColor.FromHtml("#F8FAFC");
        }
        wsForms.Range(1, 1, Math.Max(1, forms.Count + 1), formHeaders.Length).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;

        // Sheet 2: Toàn bộ Phiếu nộp (Submissions)
        var wsSubs = wb.Worksheets.Add("Phiếu nộp Submissions");
        var subHeaders = new (string Title, double Width)[]
        {
            ("STT", 7),
            ("Mã hồ sơ", 20),
            ("Mã biểu mẫu", 18),
            ("Tên biểu mẫu", 34),
            ("Người nộp", 24),
            ("Email người nộp", 26),
            ("Trạng thái", 14),
            ("Thời gian nộp", 20),
            ("Người duyệt", 22),
            ("Thời gian duyệt", 20),
            ("Ghi chú xử lý", 30),
            ("Dữ liệu kê khai", 54)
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
            wsSubs.Cell(row, 8).Value = s.SubmittedAt.ToString("yyyy-MM-dd HH:mm");
            wsSubs.Cell(row, 9).Value = s.Reviewer ?? "—";
            wsSubs.Cell(row, 10).Value = s.ReviewedAt?.ToString("yyyy-MM-dd HH:mm") ?? "—";
            wsSubs.Cell(row, 11).Value = s.ReviewNote ?? "—";
            wsSubs.Cell(row, 12).Value = summaryText;
            wsSubs.Cell(row, 12).Style.Alignment.WrapText = true;

            if (i % 2 == 1)
                wsSubs.Range(row, 1, row, subHeaders.Length).Style.Fill.BackgroundColor = XLColor.FromHtml("#F8FAFC");
        }
        wsSubs.Range(1, 1, Math.Max(1, subs.Count + 1), subHeaders.Length).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;

        // Sheet 3: Tổng hợp theo Tổ chức
        var wsMeta = wb.Worksheets.Add("Thông tin Xuất");
        StyleHeaderRow(wsMeta, [("Chỉ tiêu", 30), ("Giá trị", 42)]);
        var metaRows = new (string Key, string Val)[]
        {
            ("Đơn vị / Tổ chức", orgName),
            ("Hệ thống", "MiniForm — Dynamic Forms & Submissions"),
            ("Thời gian xuất", DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss")),
            ("Tổng số biểu mẫu", forms.Count.ToString()),
            ("Biểu mẫu đã phát hành (Published)", forms.Count(f => f.Status == "Published").ToString()),
            ("Tổng số phiếu nộp", subs.Count.ToString()),
            ("Phiếu chờ duyệt (Pending)", subs.Count(s => s.Status == "Pending").ToString()),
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
        var subs = await db.FormSubmissions.Where(s => s.OrgId == Org && s.FormId == form.Id)
            .OrderByDescending(s => s.Id)
            .ToListAsync(ct);
        var fields = ParseSchema(form.SchemaJson);

        int pending = subs.Count(s => s.Status == "Pending");
        int approved = subs.Count(s => s.Status == "Approved");
        int rejected = subs.Count(s => s.Status == "Rejected");

        var pdfBytes = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(28);
                page.DefaultTextStyle(x => x.FontFamily(PdfFont).FontSize(9.5f).FontColor(SlateDark));

                page.Header().Column(col =>
                {
                    col.Item().Row(row =>
                    {
                        row.RelativeItem().Column(c =>
                        {
                            c.Item().Text(orgName.ToUpperInvariant()).FontSize(9).Bold().FontColor(BrandTeal);
                            c.Item().Text("BÁO CÁO TỔNG HỢP BIỂU MẪU & PHIẾU NỘP").FontSize(14).Bold().FontColor(SlateDark);
                            c.Item().Text($"{form.Code} — {form.Title}").FontSize(10.5f).SemiBold().FontColor(SlateMuted);
                        });
                        row.ConstantItem(155).AlignRight().Column(c =>
                        {
                            c.Item().AlignRight().Text($"Phiên bản: v{form.Version}").FontSize(8.5f).FontColor(SlateMuted);
                            c.Item().AlignRight().Text($"Trạng thái: {form.Status}").FontSize(8.5f).Bold().FontColor(BrandTeal);
                            c.Item().AlignRight().Text($"Ngày xuất: {DateTime.Now:dd/MM/yyyy HH:mm}").FontSize(8.5f).FontColor(SlateMuted);
                        });
                    });
                    col.Item().PaddingTop(6).LineHorizontal(1.5f).LineColor(BrandTeal);
                });

                page.Content().PaddingVertical(10).Column(col =>
                {
                    col.Spacing(10);

                    // Metadata & KPI strip
                    col.Item().Border(0.75f).BorderColor(BorderLight).Background(SurfaceAlt).Padding(8).Column(info =>
                    {
                        info.Spacing(4);
                        info.Item().Row(r =>
                        {
                            r.RelativeItem().Text(t => { t.Span("Danh mục: ").Bold(); t.Span(form.Category); });
                            r.RelativeItem().Text(t => { t.Span("Slug công khai: ").Bold(); t.Span(form.PublicSlug); });
                            r.RelativeItem().Text(t => { t.Span("Người tạo: ").Bold(); t.Span(form.CreatedBy); });
                        });
                        if (!string.IsNullOrWhiteSpace(form.Description))
                            info.Item().Text(t => { t.Span("Mô tả: ").Bold(); t.Span(form.Description); });
                    });

                    col.Item().Row(r =>
                    {
                        r.Spacing(8);
                        AddKpiBox(r.RelativeItem(), "Tổng phiếu nộp", subs.Count.ToString(), BrandTeal);
                        AddKpiBox(r.RelativeItem(), "Chờ duyệt", pending.ToString(), WarnColor);
                        AddKpiBox(r.RelativeItem(), "Đã phê duyệt", approved.ToString(), OkColor);
                        AddKpiBox(r.RelativeItem(), "Từ chối", rejected.ToString(), ErrColor);
                        AddKpiBox(r.RelativeItem(), "Số trường dữ liệu", fields.Count.ToString(), SlateDark);
                    });

                    // Schema fields table
                    col.Item().Text("1. Cấu trúc trường thông tin biểu mẫu").FontSize(10.5f).Bold().FontColor(BrandTeal);
                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.ConstantColumn(30);
                            cols.RelativeColumn(2.4f);
                            cols.RelativeColumn(1.6f);
                            cols.ConstantColumn(70);
                            cols.ConstantColumn(65);
                        });
                        table.Header(h =>
                        {
                            AddPdfTableHeader(h, "STT", "Nhãn hiển thị", "Khóa trường", "Kiểu", "Bắt buộc");
                        });
                        for (int i = 0; i < fields.Count; i++)
                        {
                            var fld = fields[i];
                            var bg = i % 2 == 1 ? SurfaceAlt : Colors.White;
                            AddPdfCell(table, (i + 1).ToString(), bg, alignCenter: true);
                            AddPdfCell(table, fld.Label, bg);
                            AddPdfCell(table, fld.Name, bg);
                            AddPdfCell(table, fld.Type, bg, alignCenter: true);
                            AddPdfCell(table, fld.Required ? "Bắt buộc" : "Tùy chọn", bg, alignCenter: true);
                        }
                    });

                    // Submissions list table
                    col.Item().PaddingTop(4).Text($"2. Danh sách Phiếu nộp ({subs.Count} hồ sơ)").FontSize(10.5f).Bold().FontColor(BrandTeal);
                    if (subs.Count == 0)
                    {
                        col.Item().Border(0.5f).BorderColor(BorderLight).Padding(10)
                            .Text("Chưa có phiếu nộp nào cho biểu mẫu này.").FontColor(SlateMuted).Italic();
                    }
                    else
                    {
                        col.Item().Table(table =>
                        {
                            table.ColumnsDefinition(cols =>
                            {
                                cols.ConstantColumn(28);
                                cols.RelativeColumn(1.4f);
                                cols.RelativeColumn(1.6f);
                                cols.RelativeColumn(1.6f);
                                cols.ConstantColumn(78);
                                cols.ConstantColumn(65);
                                cols.RelativeColumn(1.4f);
                            });
                            table.Header(h =>
                            {
                                AddPdfTableHeader(h, "STT", "Mã hồ sơ", "Người nộp", "Email", "Ngày nộp", "Trạng thái", "Người duyệt");
                            });
                            for (int i = 0; i < subs.Count; i++)
                            {
                                var s = subs[i];
                                var bg = i % 2 == 1 ? SurfaceAlt : Colors.White;
                                AddPdfCell(table, (i + 1).ToString(), bg, alignCenter: true);
                                AddPdfCell(table, s.SubmissionCode, bg, bold: true);
                                AddPdfCell(table, s.SubmitterName, bg);
                                AddPdfCell(table, s.SubmitterEmail ?? "—", bg);
                                AddPdfCell(table, s.SubmittedAt.ToString("dd/MM/yy HH:mm"), bg, alignCenter: true);
                                AddPdfCell(table, s.Status, bg, alignCenter: true, textColor: StatusColor(s.Status));
                                AddPdfCell(table, s.Reviewer ?? "—", bg);
                            }
                        });
                    }
                });

                page.Footer().Column(col =>
                {
                    col.Item().LineHorizontal(0.5f).LineColor(BorderLight);
                    col.Item().PaddingTop(4).Row(r =>
                    {
                        r.RelativeItem().Text($"MiniForm · {orgName} · Báo cáo tổng hợp biểu mẫu {form.Code}")
                            .FontSize(8).FontColor(SlateMuted);
                        r.ConstantItem(100).AlignRight().Text(t =>
                        {
                            t.DefaultTextStyle(s => s.FontSize(8).FontColor(SlateMuted));
                            t.Span("Trang ");
                            t.CurrentPageNumber();
                            t.Span(" / ");
                            t.TotalPages();
                        });
                    });
                });
            });
        }).GeneratePdf();

        return ($"{form.Code.ToLowerInvariant()}-summary.pdf", pdfBytes);
    }

    public async Task<(string FileName, byte[] Content)?> ExportSubmissionPdfAsync(long submissionId, CancellationToken ct = default)
    {
        var sub = await db.FormSubmissions.FirstOrDefaultAsync(s => s.OrgId == Org && s.Id == submissionId, ct);
        if (sub is null) return null;

        var form = await db.DynamicForms.FirstOrDefaultAsync(f => f.OrgId == Org && f.Id == sub.FormId, ct);
        var orgName = await db.Orgs.Where(o => o.Id == Org).Select(o => o.Name).FirstOrDefaultAsync(ct) ?? "MiniForm";
        var fields = form != null ? ParseSchema(form.SchemaJson) : [];
        var data = ParseData(sub.DataJson);

        // Merge schema fields with any extra keys in DataJson
        var rows = new List<(string Label, string Key, string Value)>();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var fld in fields)
        {
            seenKeys.Add(fld.Name);
            data.TryGetValue(fld.Name, out var val);
            rows.Add((fld.Label, fld.Name, FormatFieldValue(val)));
        }
        foreach (var kv in data)
        {
            if (!seenKeys.Contains(kv.Key))
                rows.Add((kv.Key, kv.Key, FormatFieldValue(kv.Value)));
        }

        var pdfBytes = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(28);
                page.DefaultTextStyle(x => x.FontFamily(PdfFont).FontSize(9.5f).FontColor(SlateDark));

                page.Header().Column(col =>
                {
                    col.Item().Row(row =>
                    {
                        row.RelativeItem().Column(c =>
                        {
                            c.Item().Text(orgName.ToUpperInvariant()).FontSize(9).Bold().FontColor(BrandTeal);
                            c.Item().Text("PHIẾU HỒ SƠ & PHÊ DUYỆT CHI TIẾT").FontSize(14).Bold().FontColor(SlateDark);
                            c.Item().Text(form != null ? $"{form.Code} — {form.Title}" : $"Biểu mẫu #{sub.FormId}")
                                .FontSize(10.5f).SemiBold().FontColor(SlateMuted);
                        });
                        row.ConstantItem(165).AlignRight().Column(c =>
                        {
                            c.Item().AlignRight().Text($"Mã hồ sơ: {sub.SubmissionCode}").FontSize(9).Bold().FontColor(SlateDark);
                            c.Item().AlignRight().Text($"Trạng thái: {StatusLabel(sub.Status)}").FontSize(9).Bold().FontColor(StatusColor(sub.Status));
                            c.Item().AlignRight().Text($"Ngày in: {DateTime.Now:dd/MM/yyyy HH:mm}").FontSize(8.5f).FontColor(SlateMuted);
                        });
                    });
                    col.Item().PaddingTop(6).LineHorizontal(1.5f).LineColor(BrandTeal);
                });

                page.Content().PaddingVertical(12).Column(col =>
                {
                    col.Spacing(12);

                    // Submitter box
                    col.Item().Border(0.75f).BorderColor(BorderLight).Background(SurfaceAlt).Padding(10).Column(info =>
                    {
                        info.Spacing(5);
                        info.Item().Text("I. THÔNG TIN NGƯỜI NỘP HỒ SƠ").FontSize(10).Bold().FontColor(BrandTeal);
                        info.Item().Row(r =>
                        {
                            r.RelativeItem().Text(t => { t.Span("Họ và tên: ").Bold(); t.Span(sub.SubmitterName); });
                            r.RelativeItem().Text(t => { t.Span("Email liên hệ: ").Bold(); t.Span(sub.SubmitterEmail ?? "—"); });
                        });
                        info.Item().Row(r =>
                        {
                            r.RelativeItem().Text(t => { t.Span("Thời gian nộp: ").Bold(); t.Span(sub.SubmittedAt.ToString("dd/MM/yyyy HH:mm:ss")); });
                            r.RelativeItem().Text(t => { t.Span("Phiên bản biểu mẫu: ").Bold(); t.Span(form != null ? $"v{form.Version} ({form.Category})" : "—"); });
                        });
                    });

                    // Field responses table
                    col.Item().Text("II. NỘI DUNG KÊ KHAI CHI TIẾT").FontSize(10).Bold().FontColor(BrandTeal);
                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.ConstantColumn(32);
                            cols.RelativeColumn(1.8f);
                            cols.RelativeColumn(2.8f);
                        });
                        table.Header(h =>
                        {
                            AddPdfTableHeader(h, "STT", "Chỉ tiêu / Trường thông tin", "Giá trị kê khai");
                        });
                        if (rows.Count == 0)
                        {
                            table.Cell().ColumnSpan(3).Border(0.5f).BorderColor(BorderLight).Padding(8)
                                .Text("Không có dữ liệu trường kê khai.").FontColor(SlateMuted).Italic();
                        }
                        else
                        {
                            for (int i = 0; i < rows.Count; i++)
                            {
                                var item = rows[i];
                                var bg = i % 2 == 1 ? SurfaceAlt : Colors.White;
                                AddPdfCell(table, (i + 1).ToString(), bg, alignCenter: true);
                                AddPdfCell(table, item.Label, bg, bold: true);
                                AddPdfCell(table, item.Value, bg);
                            }
                        }
                    });

                    // Review & approval box
                    col.Item().Border(0.75f).BorderColor(BorderLight).Padding(10).Column(rev =>
                    {
                        rev.Spacing(5);
                        rev.Item().Text("III. KẾT QUẢ THẨM ĐỊNH & PHÊ DUYỆT").FontSize(10).Bold().FontColor(BrandTeal);
                        rev.Item().Row(r =>
                        {
                            r.RelativeItem().Text(t =>
                            {
                                t.Span("Trạng thái: ").Bold();
                                t.Span(StatusLabel(sub.Status)).Bold().FontColor(StatusColor(sub.Status));
                            });
                            r.RelativeItem().Text(t => { t.Span("Người xử lý: ").Bold(); t.Span(sub.Reviewer ?? "Chưa phân công"); });
                        });
                        rev.Item().Row(r =>
                        {
                            r.RelativeItem().Text(t =>
                            {
                                t.Span("Thời gian xử lý: ").Bold();
                                t.Span(sub.ReviewedAt?.ToString("dd/MM/yyyy HH:mm:ss") ?? "Đang chờ xử lý");
                            });
                        });
                        rev.Item().Text(t =>
                        {
                            t.Span("Ghi chú thẩm định: ").Bold();
                            t.Span(string.IsNullOrWhiteSpace(sub.ReviewNote) ? "—" : sub.ReviewNote);
                        });
                    });

                    // Signature block
                    col.Item().PaddingTop(14).Row(sig =>
                    {
                        sig.RelativeItem().AlignCenter().Column(c =>
                        {
                            c.Item().AlignCenter().Text("NGƯỜI NỘP HỒ SƠ").Bold().FontSize(9);
                            c.Item().AlignCenter().Text("(Ký và ghi rõ họ tên)").FontSize(8).FontColor(SlateMuted);
                            c.Item().PaddingTop(36).AlignCenter().Text(sub.SubmitterName).SemiBold().FontSize(9);
                        });
                        sig.RelativeItem().AlignCenter().Column(c =>
                        {
                            c.Item().AlignCenter().Text("CÁN BỘ THẨM ĐỊNH").Bold().FontSize(9);
                            c.Item().AlignCenter().Text("(Ký và ghi rõ họ tên)").FontSize(8).FontColor(SlateMuted);
                            c.Item().PaddingTop(36).AlignCenter().Text(sub.Reviewer ?? "........................").SemiBold().FontSize(9);
                        });
                        sig.RelativeItem().AlignCenter().Column(c =>
                        {
                            c.Item().AlignCenter().Text("LÃNH ĐẠO PHÊ DUYỆT").Bold().FontSize(9);
                            c.Item().AlignCenter().Text("(Ký, đóng dấu)").FontSize(8).FontColor(SlateMuted);
                            c.Item().PaddingTop(36).AlignCenter().Text("........................").FontSize(9);
                        });
                    });
                });

                page.Footer().Column(col =>
                {
                    col.Item().LineHorizontal(0.5f).LineColor(BorderLight);
                    col.Item().PaddingTop(4).Row(r =>
                    {
                        r.RelativeItem().Text($"MiniForm · {orgName} · Hồ sơ {sub.SubmissionCode}")
                            .FontSize(8).FontColor(SlateMuted);
                        r.ConstantItem(100).AlignRight().Text(t =>
                        {
                            t.DefaultTextStyle(s => s.FontSize(8).FontColor(SlateMuted));
                            t.Span("Trang ");
                            t.CurrentPageNumber();
                            t.Span(" / ");
                            t.TotalPages();
                        });
                    });
                });
            });
        }).GeneratePdf();

        return ($"{sub.SubmissionCode.ToLowerInvariant()}-phieu-ho-so.pdf", pdfBytes);
    }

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

    private static void AddKpiBox(IContainer container, string label, string value, Color accent)
    {
        container.Border(0.75f).BorderColor(BorderLight).Background(Colors.White).Padding(7).Column(c =>
        {
            c.Item().Text(label).FontSize(8).FontColor(SlateMuted);
            c.Item().Text(value).FontSize(14).Bold().FontColor(accent);
        });
    }

    private static void AddPdfTableHeader(TableCellDescriptor header, params string[] titles)
    {
        foreach (var title in titles)
        {
            header.Cell().Background(BrandTeal).Border(0.5f).BorderColor(BrandTeal).Padding(5)
                .Text(title).FontSize(8.5f).Bold().FontColor(Colors.White);
        }
    }

    private static void AddPdfCell(TableDescriptor table, string text, Color bg, bool alignCenter = false, bool bold = false, Color? textColor = null)
    {
        var cell = table.Cell().Background(bg).Border(0.5f).BorderColor(BorderLight).Padding(5);
        var container = alignCenter ? cell.AlignCenter() : cell;
        var span = container.Text(text).FontSize(8.5f).FontColor(textColor ?? SlateDark);
        if (bold) span.Bold();
    }

    private static Color StatusColor(string status) => status switch
    {
        "Approved" or "Published" => OkColor,
        "Rejected" or "Archived" => ErrColor,
        _ => WarnColor
    };

    private static string StatusLabel(string status) => status switch
    {
        "Approved" => "ĐÃ PHÊ DUYỆT (Approved)",
        "Rejected" => "TỪ CHỐI (Rejected)",
        _ => "CHỜ THẨM ĐỊNH (Pending)"
    };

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
                _ => je.ToString()
            };
        }
        return val.ToString() ?? "—";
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
