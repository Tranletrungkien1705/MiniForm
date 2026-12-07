using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MiniForm.Models;

namespace MiniForm.Data;

public static class Seeder
{
    public static async Task SeedAsync(AppDbContext db)
    {
        await db.Database.EnsureCreatedAsync();
        await MigrateSchemaAsync(db);

        var org = TenantContext.DefaultOrgId;
        if (!await db.Orgs.AnyAsync(o => o.Id == org))
        {
            db.Orgs.Add(new Org { Id = org, Name = "VinaCore Issuer", ApiKey = "demo-form" });
            await db.SaveChangesAsync();
        }

        // 1. 6 dải phôi / ấn chỉ tuần tự — idempotent theo (OrgId, TemplateNo, Symbol)
        var templateDefs = new (string TemplateNo, string Symbol, long FromNo, long ToNo, long NextNo)[]
        {
            ("01GTKT0/001", "C22TAA", 1, 1000, 3),
            ("02GTTT0/002", "K25TBH", 1, 500, 2),
            ("01GTKT0/003", "C26TAA", 1, 2000, 3),
            ("03XKNB0/001", "K26XNB", 1, 800, 2),
            ("04HDGT0/001", "B26TBH", 1, 1500, 2),
            ("05PTTH0/001", "P26TTT", 1, 1000, 2)
        };
        var existingTemplates = await db.Templates.Where(t => t.OrgId == org).ToListAsync();
        var tplByKey = existingTemplates.ToDictionary(t => t.TemplateNo + "::" + t.Symbol, StringComparer.OrdinalIgnoreCase);
        bool addedTpl = false;
        foreach (var (tno, sym, fromNo, toNo, nextNo) in templateDefs)
        {
            var key = tno + "::" + sym;
            if (!tplByKey.ContainsKey(key))
            {
                var t = new FormTemplate { OrgId = org, TemplateNo = tno, Symbol = sym, FromNo = fromNo, ToNo = toNo, NextNo = nextNo, Status = "Active" };
                db.Templates.Add(t);
                tplByKey[key] = t;
                addedTpl = true;
            }
        }
        if (addedTpl) await db.SaveChangesAsync();

        // Số phôi mẫu đã cấp/hủy — idempotent theo (OrgId, TemplateId, No)
        var existingIssued = (await db.Issued.Where(i => i.OrgId == org)
            .Select(i => i.TemplateId + "::" + i.No).ToListAsync())
            .ToHashSet(StringComparer.Ordinal);
        void AddIssuedIfMissing(string tplKey, long no, string serial, string status, string? refNo, string? cancelReason, DateTime at)
        {
            if (!tplByKey.TryGetValue(tplKey, out var tpl)) return;
            var k = tpl.Id + "::" + no;
            if (existingIssued.Contains(k)) return;
            db.Issued.Add(new IssuedForm { OrgId = org, TemplateId = tpl.Id, No = no, Serial = serial, Status = status, RefNo = refNo, CancelReason = cancelReason, At = at });
            existingIssued.Add(k);
        }
        AddIssuedIfMissing("01GTKT0/001::C22TAA", 1, "C22TAA-0000001", "Used", "HD-2026-0001", null, DateTime.Now.AddDays(-2));
        AddIssuedIfMissing("01GTKT0/001::C22TAA", 2, "C22TAA-0000002", "Cancelled", "HD-2026-0002", "Sai thông tin mã số thuế người mua", DateTime.Now.AddDays(-1));
        AddIssuedIfMissing("02GTTT0/002::K25TBH", 1, "K25TBH-0000001", "Used", "PXK-2026-011", null, DateTime.Now.AddHours(-12));
        AddIssuedIfMissing("01GTKT0/003::C26TAA", 1, "C26TAA-0000001", "Used", "HD-2026-0105", null, DateTime.Now.AddHours(-8));
        AddIssuedIfMissing("01GTKT0/003::C26TAA", 2, "C26TAA-0000002", "Used", "HD-2026-0106", null, DateTime.Now.AddHours(-6));
        AddIssuedIfMissing("03XKNB0/001::K26XNB", 1, "K26XNB-0000001", "Used", "XKNB-2026-018", null, DateTime.Now.AddHours(-4));
        AddIssuedIfMissing("04HDGT0/001::B26TBH", 1, "B26TBH-0000001", "Used", "BH-2026-042", null, DateTime.Now.AddHours(-3));
        AddIssuedIfMissing("05PTTH0/001::P26TTT", 1, "P26TTT-0000001", "Used", "PT-2026-089", null, DateTime.Now.AddHours(-2));

        // 2. 8 biểu mẫu doanh nghiệp Việt Nam — idempotent theo (OrgId, Code)
        var onboardSchema = JsonSerializer.Serialize(new object[]
        {
            new { name = "fullName", label = "Họ và tên ứng viên", type = "text", required = true, placeholder = "VD: Nguyễn Minh Anh" },
            new { name = "department", label = "Phòng ban tiếp nhận", type = "select", required = true, options = new[] { "Kinh doanh", "Kế toán", "Kho vận", "Công nghệ Thông tin", "Nhân sự" } },
            new { name = "startDate", label = "Ngày nhận việc dự kiến", type = "date", required = true },
            new { name = "laptopRequired", label = "Cần cấp máy tính làm việc", type = "checkbox", required = false },
            new { name = "note", label = "Ghi chú thêm", type = "textarea", required = false, placeholder = "Yêu cầu tài khoản, thẻ xe…" }
        });
        var expenseSchema = JsonSerializer.Serialize(new object[]
        {
            new { name = "expenseTitle", label = "Nội dung chi / tạm ứng", type = "text", required = true, placeholder = "VD: Công tác phí Đà Nẵng" },
            new { name = "amount", label = "Số tiền đề nghị (VNĐ)", type = "number", required = true },
            new { name = "costCenter", label = "Trung tâm chi phí", type = "select", required = true, options = new[] { "Kinh doanh Miền Bắc", "Kinh doanh Miền Nam", "Vận hành Kho", "Hành chính" } },
            new { name = "needDate", label = "Ngày cần giải ngân", type = "date", required = true },
            new { name = "justification", label = "Diễn giải chứng từ", type = "textarea", required = false }
        });
        var surveySchema = JsonSerializer.Serialize(new object[]
        {
            new { name = "dealerName", label = "Tên Đại lý / Chi nhánh", type = "text", required = true },
            new { name = "score", label = "Mức độ hài lòng (1-5)", type = "number", required = true },
            new { name = "feedback", label = "Ý kiến đóng góp", type = "textarea", required = false }
        });
        var testDriveSchema = JsonSerializer.Serialize(new object[]
        {
            new { name = "customerPhone", label = "Số điện thoại liên hệ", type = "text", required = true, placeholder = "09xx xxx xxx" },
            new { name = "carModel", label = "Dòng xe đăng ký lái thử", type = "select", required = true, options = new[] { "Hyundai Tucson 2026", "Hyundai SantaFe Calligraphy", "Hyundai Accent AT", "Hyundai Creta", "Hyundai IONIQ 5" } },
            new { name = "dealerBranch", label = "Showroom trải nghiệm", type = "select", required = true, options = new[] { "Hyundai Đông Đô - Hà Nội", "Hyundai Giải Phóng", "Hyundai Trường Chinh - TP.HCM", "Hyundai Đà Nẵng" } },
            new { name = "preferredDate", label = "Ngày hẹn lái thử", type = "date", required = true },
            new { name = "hasLicense", label = "Đã có GPLX hạng B1/B2 còn hiệu lực", type = "checkbox", required = true }
        });
        var csatSchema = JsonSerializer.Serialize(new object[]
        {
            new { name = "roCode", label = "Mã lệnh sửa chữa (RO)", type = "text", required = true, placeholder = "RO-2604-0001" },
            new { name = "serviceAdvisorScore", label = "Điểm Cố vấn dịch vụ (1-5)", type = "number", required = true },
            new { name = "repairQualityScore", label = "Điểm chất lượng sửa chữa (1-5)", type = "number", required = true },
            new { name = "onTimeDelivery", label = "Giao xe đúng hẹn", type = "checkbox", required = false },
            new { name = "comment", label = "Nhận xét của khách hàng", type = "textarea", required = false }
        });
        var warrantySchema = JsonSerializer.Serialize(new object[]
        {
            new { name = "vin", label = "Số khung (VIN)", type = "text", required = true, placeholder = "KMH..." },
            new { name = "odoKm", label = "Số công-tơ-mét (Km)", type = "number", required = true },
            new { name = "issueCategory", label = "Hạng mục đề nghị bảo hành", type = "select", required = true, options = new[] { "Động cơ & Hộp số", "Hệ thống điện & Pin", "Hệ thống treo & Lái", "Điều hòa & Tiện nghi", "Thân vỏ & Sơn" } },
            new { name = "symptom", label = "Mô tả hiện tượng lỗi", type = "textarea", required = true }
        });
        var quoteB2BSchema = JsonSerializer.Serialize(new object[]
        {
            new { name = "companyName", label = "Tên doanh nghiệp / Đơn vị", type = "text", required = true },
            new { name = "taxCode", label = "Mã số thuế", type = "text", required = true },
            new { name = "carModel", label = "Mẫu xe dự kiến mua lô", type = "select", required = true, options = new[] { "Hyundai Solati", "Hyundai Porter H150", "Hyundai Mighty EX8", "Hyundai Accent Fleet", "Hyundai Elantra" } },
            new { name = "quantity", label = "Số lượng xe dự kiến", type = "number", required = true },
            new { name = "deliveryQuarter", label = "Thời điểm nhận xe dự kiến", type = "text", required = false, placeholder = "Quý 2/2026" }
        });
        var vipCardSchema = JsonSerializer.Serialize(new object[]
        {
            new { name = "plateNo", label = "Biển số xe đang sở hữu", type = "text", required = true, placeholder = "30K-123.45" },
            new { name = "tier", label = "Hạng thẻ đề xuất", type = "select", required = true, options = new[] { "Silver Member", "Gold Member", "Platinum VIP" } },
            new { name = "homeDealer", label = "Đại lý chăm sóc chính", type = "text", required = true },
            new { name = "receiveSms", label = "Nhận nhắc lịch bảo dưỡng qua Zalo/SMS", type = "checkbox", required = false }
        });

        var formDefs = new DynamicForm[]
        {
            new() { OrgId = org, Code = "FORM-ONBOARD", Title = "Phiếu Tiếp nhận Nhân sự Mới", Description = "Thu thập thông tin đầu vào, cấp phát trang thiết bị và tài khoản nội bộ cho nhân viên mới.", Category = "Nhân sự", SchemaJson = onboardSchema, Status = "Published", PublicSlug = "tiep-nhan-nhan-su", Version = 2, CreatedBy = "admin@minisso.dev", CreatedAt = DateTime.Now.AddDays(-18), UpdatedAt = DateTime.Now.AddDays(-3), PublishedAt = DateTime.Now.AddDays(-3) },
            new() { OrgId = org, Code = "FORM-EXPENSE", Title = "Đề nghị Thanh toán & Tạm ứng", Description = "Biểu mẫu trình ký tạm ứng công tác phí, chi phí tiếp khách và mua sắm văn phòng.", Category = "Tài chính", SchemaJson = expenseSchema, Status = "Published", PublicSlug = "de-nghi-tam-ung", Version = 1, CreatedBy = "admin@minisso.dev", CreatedAt = DateTime.Now.AddDays(-15), UpdatedAt = DateTime.Now.AddDays(-6), PublishedAt = DateTime.Now.AddDays(-6) },
            new() { OrgId = org, Code = "FORM-SURVEY", Title = "Khảo sát Chất lượng Dịch vụ Đại lý", Description = "Bản nháp khảo sát định kỳ quý đối với hệ thống đại lý ủy quyền.", Category = "CSKH", SchemaJson = surveySchema, Status = "Draft", PublicSlug = "khao-sat-dai-ly", Version = 1, CreatedBy = "sales@minisso.dev", CreatedAt = DateTime.Now.AddDays(-10), UpdatedAt = DateTime.Now.AddDays(-1) },
            new() { OrgId = org, Code = "FORM-TESTDRIVE", Title = "Đăng ký Lái thử Xe Hyundai", Description = "Biểu mẫu công khai tiếp nhận khách hàng đặt lịch lái thử xe tại showroom toàn quốc.", Category = "Bán hàng", SchemaJson = testDriveSchema, Status = "Published", PublicSlug = "dang-ky-lai-thu-xe", Version = 1, CreatedBy = "sales@minisso.dev", CreatedAt = DateTime.Now.AddDays(-14), UpdatedAt = DateTime.Now.AddDays(-12), PublishedAt = DateTime.Now.AddDays(-12) },
            new() { OrgId = org, Code = "FORM-CSAT", Title = "Phiếu Khảo sát CSAT sau Sửa chữa", Description = "Đo lường mức độ hài lòng của khách hàng sau khi nghiệm thu và bàn giao xe xưởng dịch vụ.", Category = "CSKH", SchemaJson = csatSchema, Status = "Published", PublicSlug = "khao-sat-csat-sau-sua-chua", Version = 2, CreatedBy = "admin@minisso.dev", CreatedAt = DateTime.Now.AddDays(-12), UpdatedAt = DateTime.Now.AddDays(-9), PublishedAt = DateTime.Now.AddDays(-9) },
            new() { OrgId = org, Code = "FORM-WARRANTY", Title = "Đề nghị Bảo hành Điện tử", Description = "Tiếp nhận yêu cầu thẩm định bảo hành phụ tùng và cụm chi tiết theo tiêu chuẩn hãng.", Category = "Bảo hành", SchemaJson = warrantySchema, Status = "Published", PublicSlug = "de-nghi-bao-hanh-dien-tu", Version = 1, CreatedBy = "admin@minisso.dev", CreatedAt = DateTime.Now.AddDays(-11), UpdatedAt = DateTime.Now.AddDays(-8), PublishedAt = DateTime.Now.AddDays(-8) },
            new() { OrgId = org, Code = "FORM-QUOTE-B2B", Title = "Yêu cầu Báo giá Doanh nghiệp (B2B)", Description = "Tiếp nhận nhu cầu mua xe lô cho doanh nghiệp vận tải, taxi, cho thuê xe và cơ quan.", Category = "Bán hàng", SchemaJson = quoteB2BSchema, Status = "Published", PublicSlug = "yeu-cau-bao-gia-doanh-nghiep", Version = 1, CreatedBy = "sales@minisso.dev", CreatedAt = DateTime.Now.AddDays(-9), UpdatedAt = DateTime.Now.AddDays(-7), PublishedAt = DateTime.Now.AddDays(-7) },
            new() { OrgId = org, Code = "FORM-VIP-CARD", Title = "Đăng ký Thẻ Hội viên Thân thiết", Description = "Đăng ký tích điểm bảo dưỡng, ưu đãi phụ tùng và cứu hộ 24/7 cho chủ xe.", Category = "CSKH", SchemaJson = vipCardSchema, Status = "Published", PublicSlug = "dang-ky-the-hoi-vien", Version = 1, CreatedBy = "admin@minisso.dev", CreatedAt = DateTime.Now.AddDays(-6), UpdatedAt = DateTime.Now.AddDays(-4), PublishedAt = DateTime.Now.AddDays(-4) }
        };
        var existingForms = await db.DynamicForms.Where(f => f.OrgId == org).ToListAsync();
        var formByCode = existingForms.ToDictionary(f => f.Code, StringComparer.OrdinalIgnoreCase);
        bool addedForms = false;
        foreach (var fd in formDefs)
        {
            if (!formByCode.ContainsKey(fd.Code))
            {
                db.DynamicForms.Add(fd);
                formByCode[fd.Code] = fd;
                addedForms = true;
            }
        }
        if (addedForms) await db.SaveChangesAsync();

        // 3. 20 hồ sơ nộp (Pending / Approved / Rejected) — idempotent theo (OrgId, SubmissionCode)
        var existingSubCodes = (await db.FormSubmissions.Where(s => s.OrgId == org)
            .Select(s => s.SubmissionCode).ToListAsync())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        void AddSub(string formCode, string subCode, string name, string email, object dataObj, string status, string? reviewer, string? reviewNote, int hoursAgo, int? reviewedHoursAgo = null)
        {
            if (existingSubCodes.Contains(subCode)) return;
            if (!formByCode.TryGetValue(formCode, out var form)) return;
            db.FormSubmissions.Add(new FormSubmission
            {
                OrgId = org,
                FormId = form.Id,
                SubmissionCode = subCode,
                SubmitterName = name,
                SubmitterEmail = email,
                DataJson = JsonSerializer.Serialize(dataObj),
                Status = status,
                Reviewer = reviewer,
                ReviewNote = reviewNote,
                SubmittedAt = DateTime.Now.AddHours(-hoursAgo),
                ReviewedAt = reviewedHoursAgo.HasValue ? DateTime.Now.AddHours(-reviewedHoursAgo.Value) : null
            });
            existingSubCodes.Add(subCode);
        }

        AddSub("FORM-ONBOARD", "SUB-2026-0001", "Trần Hoàng Long", "long.th@vinacore.vn",
            new { fullName = "Trần Hoàng Long", department = "Công nghệ Thông tin", startDate = DateTime.Today.AddDays(5).ToString("yyyy-MM-dd"), laptopRequired = true, note = "Cần quyền Git & VPN" },
            "Pending", null, null, 3);
        AddSub("FORM-ONBOARD", "SUB-2026-0002", "Nguyễn Ngọc Bích", "bich.nn@vinacore.vn",
            new { fullName = "Nguyễn Ngọc Bích", department = "Kinh doanh", startDate = DateTime.Today.AddDays(-2).ToString("yyyy-MM-dd"), laptopRequired = false, note = "Đã có máy cá nhân" },
            "Approved", "admin@minisso.dev", "Đã bàn giao thẻ nhân viên và email", 96, 72);
        AddSub("FORM-EXPENSE", "SUB-2026-0003", "Lê Minh Tuấn", "tuan.lm@vinacore.vn",
            new { expenseTitle = "Công tác phí triển khai hệ thống Đà Nẵng", amount = 8500000, costCenter = "Kinh doanh Miền Bắc", needDate = DateTime.Today.AddDays(2).ToString("yyyy-MM-dd"), justification = "Vé máy bay + khách sạn 3 đêm" },
            "Pending", null, null, 2);
        AddSub("FORM-EXPENSE", "SUB-2026-0004", "Phạm Văn Hải", "hai.pv@vinacore.vn",
            new { expenseTitle = "Mua sắm thiết bị test không có hóa đơn GTGT", amount = 4200000, costCenter = "Vận hành Kho", needDate = DateTime.Today.ToString("yyyy-MM-dd"), justification = "Chờ bổ sung hóa đơn đỏ" },
            "Rejected", "admin@minisso.dev", "Thiếu hóa đơn GTGT hợp lệ theo quy chế tài chính", 48, 24);
        AddSub("FORM-TESTDRIVE", "SUB-2026-0005", "Nguyễn Quốc Bảo", "bao.nq@gmail.com",
            new { customerPhone = "0912345678", carModel = "Hyundai Tucson 2026", dealerBranch = "Hyundai Đông Đô - Hà Nội", preferredDate = DateTime.Today.AddDays(3).ToString("yyyy-MM-dd"), hasLicense = true },
            "Approved", "sales@minisso.dev", "Đã xếp xe Tucson Turbo và TVBH Nguyễn An tiếp đón", 60, 50);
        AddSub("FORM-TESTDRIVE", "SUB-2026-0006", "Vũ Thị Lan Hương", "huong.vtl@gmail.com",
            new { customerPhone = "0988776655", carModel = "Hyundai SantaFe Calligraphy", dealerBranch = "Hyundai Trường Chinh - TP.HCM", preferredDate = DateTime.Today.AddDays(4).ToString("yyyy-MM-dd"), hasLicense = true },
            "Pending", null, null, 5);
        AddSub("FORM-TESTDRIVE", "SUB-2026-0007", "Đỗ Đức Mạnh", "manh.dd@outlook.com",
            new { customerPhone = "0903112233", carModel = "Hyundai IONIQ 5", dealerBranch = "Hyundai Giải Phóng", preferredDate = DateTime.Today.AddDays(1).ToString("yyyy-MM-dd"), hasLicense = false },
            "Rejected", "sales@minisso.dev", "Khách chưa có GPLX hạng B1/B2 hợp lệ để tự cầm lái", 36, 30);
        AddSub("FORM-TESTDRIVE", "SUB-2026-0008", "Hoàng Gia Huy", "huy.hg@yahoo.com",
            new { customerPhone = "0934556677", carModel = "Hyundai Creta", dealerBranch = "Hyundai Đà Nẵng", preferredDate = DateTime.Today.AddDays(2).ToString("yyyy-MM-dd"), hasLicense = true },
            "Approved", "sales@minisso.dev", "Đã xác nhận lịch 09:30 sáng thứ Bảy", 70, 64);
        AddSub("FORM-CSAT", "SUB-2026-0009", "Trần Thanh Tùng", "tung.tt@gmail.com",
            new { roCode = "RO-2604-0102", serviceAdvisorScore = 5, repairQualityScore = 5, onTimeDelivery = true, comment = "Rửa xe sạch sẽ, cố vấn giải thích chi phí rất rõ ràng." },
            "Approved", "admin@minisso.dev", "Đã ghi nhận điểm CSAT 5/5 vào KPI xưởng", 42, 40);
        AddSub("FORM-CSAT", "SUB-2026-0010", "Bùi Minh Hằng", "hang.bm@gmail.com",
            new { roCode = "RO-2604-0118", serviceAdvisorScore = 4, repairQualityScore = 5, onTimeDelivery = true, comment = "Phụ tùng thay thế đúng hẹn." },
            "Approved", "admin@minisso.dev", "Đã chuyển phản hồi cho bộ phận CSKH", 30, 28);
        AddSub("FORM-CSAT", "SUB-2026-0011", "Phạm Gia Khánh", "khanh.pg@gmail.com",
            new { roCode = "RO-2604-0129", serviceAdvisorScore = 3, repairQualityScore = 4, onTimeDelivery = false, comment = "Chờ giao xe hơi lâu hơn 30 phút so với dự kiến." },
            "Pending", null, null, 4);
        AddSub("FORM-WARRANTY", "SUB-2026-0012", "Nguyễn Văn Sơn", "son.nv@dongdo-auto.vn",
            new { vin = "KMHJB81DBPU102938", odoKm = 28500, issueCategory = "Hệ thống treo & Lái", symptom = "Tiếng kêu lạch cạch thước lái khi đánh lái chậm" },
            "Approved", "admin@minisso.dev", "Đủ điều kiện bảo hành 5 năm/100.000km, duyệt thay cụm thước lái", 84, 72);
        AddSub("FORM-WARRANTY", "SUB-2026-0013", "Lê Thị Thu Hà", "ha.ltt@giaiphong-auto.vn",
            new { vin = "KMHS381EDPU204511", odoKm = 46200, issueCategory = "Hệ thống điện & Pin", symptom = "Màn hình trung tâm mất kết nối Apple CarPlay ngắt quãng" },
            "Pending", null, null, 6);
        AddSub("FORM-WARRANTY", "SUB-2026-0014", "Đặng Xuân Trường", "truong.dx@truongchinh-auto.vn",
            new { vin = "KMHCN41CPJU883120", odoKm = 112000, issueCategory = "Động cơ & Hộp số", symptom = "Đề nghị thay bộ ly hợp do mòn tự nhiên" },
            "Rejected", "admin@minisso.dev", "Xe đã vượt mốc 100.000km và chi tiết hao mòn tự nhiên không thuộc phạm vi bảo hành", 52, 44);
        AddSub("FORM-QUOTE-B2B", "SUB-2026-0015", "Công ty CP Vận tải Sao Việt", "muasam@saoviet-trans.vn",
            new { companyName = "Công ty CP Vận tải Sao Việt", taxCode = "0105678912", carModel = "Hyundai Solati", quantity = 12, deliveryQuarter = "Quý 2/2026" },
            "Approved", "sales@minisso.dev", "Đã gửi báo giá chính sách B2B chiết khấu lô 12 xe", 66, 54);
        AddSub("FORM-QUOTE-B2B", "SUB-2026-0016", "Công ty TNHH Logistics An Phát", "procurement@anphatlog.vn",
            new { companyName = "Công ty TNHH Logistics An Phát", taxCode = "0312345678", carModel = "Hyundai Mighty EX8", quantity = 8, deliveryQuarter = "Quý 3/2026" },
            "Pending", null, null, 7);
        AddSub("FORM-QUOTE-B2B", "SUB-2026-0017", "Hợp tác xã Vận tải Miền Trung", "htx.mientrung@gmail.com",
            new { companyName = "HTX Vận tải Miền Trung", taxCode = "0400112233", carModel = "Hyundai Accent Fleet", quantity = 2, deliveryQuarter = "Tháng 5/2026" },
            "Rejected", "sales@minisso.dev", "Chính sách báo giá lô B2B áp dụng từ tối thiểu 5 xe trở lên", 40, 32);
        AddSub("FORM-VIP-CARD", "SUB-2026-0018", "Trịnh Quang Vinh", "vinh.tq@gmail.com",
            new { plateNo = "30K-686.88", tier = "Platinum VIP", homeDealer = "Hyundai Đông Đô - Hà Nội", receiveSms = true },
            "Approved", "admin@minisso.dev", "Đã phát hành thẻ điện tử Platinum VIP #VIP-8868", 24, 18);
        AddSub("FORM-VIP-CARD", "SUB-2026-0019", "Mai Phương Thảo", "thao.mp@gmail.com",
            new { plateNo = "51K-345.67", tier = "Gold Member", homeDealer = "Hyundai Trường Chinh - TP.HCM", receiveSms = true },
            "Pending", null, null, 1);
        AddSub("FORM-VIP-CARD", "SUB-2026-0020", "Ngô Đức Trọng", "trong.nd@gmail.com",
            new { plateNo = "43A-222.19", tier = "Silver Member", homeDealer = "Hyundai Đà Nẵng", receiveSms = false },
            "Rejected", "admin@minisso.dev", "Biển số xe chưa trùng khớp dữ liệu chủ xe trên hệ thống DMS", 20, 14);

        await db.SaveChangesAsync();
    }

    private static async Task MigrateSchemaAsync(AppDbContext db)
    {
        if (db.Database.IsNpgsql())
        {
            await db.Database.ExecuteSqlRawAsync(
                """
                CREATE TABLE IF NOT EXISTS "DynamicForms" (
                    "Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                    "OrgId" uuid NOT NULL,
                    "Code" text NOT NULL DEFAULT '',
                    "Title" text NOT NULL DEFAULT '',
                    "Description" text NULL,
                    "Category" text NOT NULL DEFAULT 'Nghiệp vụ',
                    "SchemaJson" text NOT NULL DEFAULT '[]',
                    "Status" text NOT NULL DEFAULT 'Draft',
                    "PublicSlug" text NOT NULL DEFAULT '',
                    "Version" integer NOT NULL DEFAULT 1,
                    "CreatedBy" text NOT NULL DEFAULT 'system',
                    "CreatedAt" timestamp NOT NULL DEFAULT now(),
                    "UpdatedAt" timestamp NOT NULL DEFAULT now(),
                    "PublishedAt" timestamp NULL
                )
                """);
            await db.Database.ExecuteSqlRawAsync(
                """CREATE UNIQUE INDEX IF NOT EXISTS "IX_DynamicForms_OrgId_Code" ON "DynamicForms" ("OrgId", "Code")""");
            await db.Database.ExecuteSqlRawAsync(
                """CREATE UNIQUE INDEX IF NOT EXISTS "IX_DynamicForms_PublicSlug" ON "DynamicForms" ("PublicSlug")""");
            await db.Database.ExecuteSqlRawAsync(
                """
                CREATE TABLE IF NOT EXISTS "FormSubmissions" (
                    "Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                    "OrgId" uuid NOT NULL,
                    "FormId" bigint NOT NULL,
                    "SubmissionCode" text NOT NULL DEFAULT '',
                    "SubmitterName" text NOT NULL DEFAULT '',
                    "SubmitterEmail" text NULL,
                    "DataJson" text NOT NULL DEFAULT '{{}}',
                    "Status" text NOT NULL DEFAULT 'Pending',
                    "Reviewer" text NULL,
                    "ReviewNote" text NULL,
                    "SubmittedAt" timestamp NOT NULL DEFAULT now(),
                    "ReviewedAt" timestamp NULL
                )
                """);
            await db.Database.ExecuteSqlRawAsync(
                """CREATE UNIQUE INDEX IF NOT EXISTS "IX_FormSubmissions_OrgId_SubmissionCode" ON "FormSubmissions" ("OrgId", "SubmissionCode")""");
        }
        else if (db.Database.IsSqlite())
        {
            await db.Database.ExecuteSqlRawAsync(
                """
                CREATE TABLE IF NOT EXISTS "DynamicForms" (
                    "Id" INTEGER NOT NULL CONSTRAINT "PK_DynamicForms" PRIMARY KEY AUTOINCREMENT,
                    "OrgId" TEXT NOT NULL,
                    "Code" TEXT NOT NULL DEFAULT '',
                    "Title" TEXT NOT NULL DEFAULT '',
                    "Description" TEXT NULL,
                    "Category" TEXT NOT NULL DEFAULT 'Nghiệp vụ',
                    "SchemaJson" TEXT NOT NULL DEFAULT '[]',
                    "Status" TEXT NOT NULL DEFAULT 'Draft',
                    "PublicSlug" TEXT NOT NULL DEFAULT '',
                    "Version" INTEGER NOT NULL DEFAULT 1,
                    "CreatedBy" TEXT NOT NULL DEFAULT 'system',
                    "CreatedAt" TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
                    "UpdatedAt" TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
                    "PublishedAt" TEXT NULL
                )
                """);
            await db.Database.ExecuteSqlRawAsync(
                """CREATE UNIQUE INDEX IF NOT EXISTS "IX_DynamicForms_OrgId_Code" ON "DynamicForms" ("OrgId", "Code")""");
            await db.Database.ExecuteSqlRawAsync(
                """CREATE UNIQUE INDEX IF NOT EXISTS "IX_DynamicForms_PublicSlug" ON "DynamicForms" ("PublicSlug")""");
            await db.Database.ExecuteSqlRawAsync(
                """
                CREATE TABLE IF NOT EXISTS "FormSubmissions" (
                    "Id" INTEGER NOT NULL CONSTRAINT "PK_FormSubmissions" PRIMARY KEY AUTOINCREMENT,
                    "OrgId" TEXT NOT NULL,
                    "FormId" INTEGER NOT NULL,
                    "SubmissionCode" TEXT NOT NULL DEFAULT '',
                    "SubmitterName" TEXT NOT NULL DEFAULT '',
                    "SubmitterEmail" TEXT NULL,
                    "DataJson" TEXT NOT NULL DEFAULT '{{}}',
                    "Status" TEXT NOT NULL DEFAULT 'Pending',
                    "Reviewer" TEXT NULL,
                    "ReviewNote" TEXT NULL,
                    "SubmittedAt" TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
                    "ReviewedAt" TEXT NULL
                )
                """);
            await db.Database.ExecuteSqlRawAsync(
                """CREATE UNIQUE INDEX IF NOT EXISTS "IX_FormSubmissions_OrgId_SubmissionCode" ON "FormSubmissions" ("OrgId", "SubmissionCode")""");
        }
    }
}
