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

        await SeedRichEnterpriseDataAsync(db);
    }

    /// <summary>Backfill thêm 8+ biểu mẫu nghiệp vụ vận hành đa kênh &amp; 22+ hồ sơ nộp — 100% idempotent theo Code/SubmissionCode.</summary>
    public static async Task SeedRichEnterpriseDataAsync(AppDbContext db)
    {
        var org = TenantContext.DefaultOrgId;

        var import1688Schema = JsonSerializer.Serialize(new object[]
        {
            new { name = "lotCode", label = "Mã lô hàng đề xuất", type = "text", required = true, placeholder = "VD: LOT-1688-2026-12" },
            new { name = "supplierShop", label = "Nhà cung cấp / Xưởng 1688", type = "text", required = true },
            new { name = "borderGate", label = "Cửa khẩu thông quan dự kiến", type = "select", required = true, options = new[] { "Cửa khẩu Hữu Nghị (Lạng Sơn)", "Cửa khẩu Tân Thanh (Lạng Sơn)", "Cửa khẩu Móng Cái (Quảng Ninh)", "Cửa khẩu Lào Cai" } },
            new { name = "totalCny", label = "Tổng giá trị hàng (CNY)", type = "number", required = true },
            new { name = "destWarehouse", label = "Kho nhập hàng", type = "select", required = true, options = new[] { "Kho Long Biên (Hà Nội)", "Kho Thủ Đức (TP.HCM)", "Kho Đà Nẵng" } },
            new { name = "urgent", label = "Ưu tiên thông quan nhanh phục vụ chiến dịch", type = "checkbox", required = false }
        });

        var csat2472Schema = JsonSerializer.Serialize(new object[]
        {
            new { name = "touchpoint", label = "Mốc khảo sát sau dịch vụ", type = "select", required = true, options = new[] { "24 giờ sau giao xe/đơn", "72 giờ sau sửa chữa/lắp đặt" } },
            new { name = "ticketNo", label = "Mã đơn / Lệnh sửa chữa", type = "text", required = true },
            new { name = "npsScore", label = "Điểm hài lòng chung (1-10)", type = "number", required = true },
            new { name = "recommend", label = "Sẵn sàng giới thiệu cho người quen", type = "checkbox", required = false },
            new { name = "issueNote", label = "Điểm cần cải thiện", type = "textarea", required = false }
        });

        var kocRegSchema = JsonSerializer.Serialize(new object[]
        {
            new { name = "channelName", label = "Tên kênh TikTok / YouTube / Facebook", type = "text", required = true },
            new { name = "platform", label = "Nền tảng chính", type = "select", required = true, options = new[] { "TikTok Shop", "Shopee Video", "Facebook Reels", "YouTube Shorts" } },
            new { name = "followers", label = "Số lượng người theo dõi (Followers)", type = "number", required = true },
            new { name = "phone", label = "Số điện thoại Zalo liên hệ", type = "text", required = true },
            new { name = "sampleRequired", label = "Đăng ký nhận hộp sản phẩm mẫu quay review", type = "checkbox", required = false }
        });

        var rmaSchema = JsonSerializer.Serialize(new object[]
        {
            new { name = "orderCode", label = "Mã đơn hàng / Serial tem MiniStamp", type = "text", required = true },
            new { name = "requestType", label = "Hình thức yêu cầu", type = "select", required = true, options = new[] { "Đổi mới 1-1 trong 7 ngày", "Bảo hành sửa chữa chính hãng", "Hoàn tiền do lỗi vận chuyển" } },
            new { name = "reason", label = "Mô tả lỗi / Tình trạng thực tế", type = "textarea", required = true },
            new { name = "pickupHub", label = "Điểm tiếp nhận gần nhất", type = "select", required = true, options = new[] { "Kho Long Biên", "Kho Thủ Đức", "Kho Đà Nẵng", "Gửi qua bưu cục 3PL" } }
        });

        var discountHtcSchema = JsonSerializer.Serialize(new object[]
        {
            new { name = "dealerCode", label = "Mã đại lý / Showroom MiniHTC", type = "text", required = true },
            new { name = "orderRef", label = "Số đơn hàng / Hợp đồng", type = "text", required = true },
            new { name = "discountPercent", label = "Tỷ lệ chiết khấu đề xuất (%)", type = "number", required = true },
            new { name = "discountAmount", label = "Giá trị chiết khấu quy đổi (VNĐ)", type = "number", required = true },
            new { name = "justification", label = "Lý do áp dụng ngoài khung chuẩn", type = "textarea", required = true }
        });

        var b2bAcceptSchema = JsonSerializer.Serialize(new object[]
        {
            new { name = "contractNo", label = "Số hợp đồng B2B", type = "text", required = true },
            new { name = "partnerName", label = "Tên doanh nghiệp nghiệm thu", type = "text", required = true },
            new { name = "deliveredQty", label = "Số lượng đã bàn giao đủ", type = "number", required = true },
            new { name = "handoverDate", label = "Ngày ký biên bản nghiệm thu", type = "date", required = true },
            new { name = "invoiceIssued", label = "Đã xuất hóa đơn VAT QinvoiceLite kèm theo", type = "checkbox", required = false }
        });

        var codVietQrSchema = JsonSerializer.Serialize(new object[]
        {
            new { name = "orderCode", label = "Mã đơn hàng COD ban đầu", type = "text", required = true },
            new { name = "vietQrTransId", label = "Mã giao dịch VietQR đối soát", type = "text", required = true },
            new { name = "paidAmount", label = "Số tiền thực nhận (VNĐ)", type = "number", required = true },
            new { name = "voucherApplied", label = "Áp dụng mã giảm 15K đổi COD sang VietQR", type = "checkbox", required = false }
        });

        var wmsTransferSchema = JsonSerializer.Serialize(new object[]
        {
            new { name = "fromHub", label = "Kho xuất điều chuyển", type = "select", required = true, options = new[] { "Kho Long Biên (HN)", "Cảng Hải Phòng", "Kho Thủ Đức (HCM)", "Cảng Cát Lái" } },
            new { name = "toHub", label = "Kho nhận hàng", type = "select", required = true, options = new[] { "Kho Đà Nẵng", "Kho Thủ Đức (HCM)", "Kho Long Biên (HN)", "Kho Cần Thơ" } },
            new { name = "skuCount", label = "Số mã SKU / Kiện hàng", type = "number", required = true },
            new { name = "etaDate", label = "Ngày dự kiến nhập kho đích", type = "date", required = true }
        });

        var richFormDefs = new DynamicForm[]
        {
            new() { OrgId = org, Code = "FORM-IMPORT-1688", Title = "Phiếu Đề xuất Nhập Lô Hàng 1688", Description = "Trình duyệt kế hoạch nhập lô hàng từ xưởng 1688 qua cửa khẩu phía Bắc về kho trung chuyển.", Category = "Thu mua & XNK", SchemaJson = import1688Schema, Status = "Published", PublicSlug = "de-xuat-nhap-lo-1688", Version = 1, CreatedBy = "xnk@vinacore.vn", CreatedAt = DateTime.Now.AddDays(-16), UpdatedAt = DateTime.Now.AddDays(-5), PublishedAt = DateTime.Now.AddDays(-5) },
            new() { OrgId = org, Code = "FORM-CSAT-2472", Title = "Khảo sát Hài lòng sau Dịch vụ 24h/72h", Description = "Đo lường chỉ số NPS và phản hồi chất lượng sau 24h giao hàng hoặc 72h bảo dưỡng.", Category = "CSKH", SchemaJson = csat2472Schema, Status = "Published", PublicSlug = "khao-sat-hai-long-24h-72h", Version = 2, CreatedBy = "cskh@vinacore.vn", CreatedAt = DateTime.Now.AddDays(-14), UpdatedAt = DateTime.Now.AddDays(-4), PublishedAt = DateTime.Now.AddDays(-4) },
            new() { OrgId = org, Code = "FORM-KOC-REG", Title = "Đơn Đăng ký KOC/Affiliate", Description = "Tiếp nhận hồ sơ nhà sáng tạo nội dung đăng ký hợp tác livestream và gắn giỏ hàng affiliate.", Category = "Marketing", SchemaJson = kocRegSchema, Status = "Published", PublicSlug = "dang-ky-koc-affiliate", Version = 1, CreatedBy = "koc@vinacore.vn", CreatedAt = DateTime.Now.AddDays(-13), UpdatedAt = DateTime.Now.AddDays(-6), PublishedAt = DateTime.Now.AddDays(-6) },
            new() { OrgId = org, Code = "FORM-RMA-RETURN", Title = "Phiếu Yêu cầu Bảo hành & Đổi trả", Description = "Tiếp nhận yêu cầu đổi trả 1-1 hoặc bảo hành phụ kiện có mã tem QR MiniStamp.", Category = "Bảo hành", SchemaJson = rmaSchema, Status = "Published", PublicSlug = "yeu-cau-bao-hanh-doi-tra", Version = 1, CreatedBy = "care@vinacore.vn", CreatedAt = DateTime.Now.AddDays(-12), UpdatedAt = DateTime.Now.AddDays(-3), PublishedAt = DateTime.Now.AddDays(-3) },
            new() { OrgId = org, Code = "FORM-DISCOUNT-HTC", Title = "Phiếu Duyệt Chiết khấu Bán hàng MiniHTC", Description = "Trình phê duyệt chính sách chiết khấu thương mại vượt khung chuẩn cho đại lý MiniHTC.", Category = "Bán hàng", SchemaJson = discountHtcSchema, Status = "Published", PublicSlug = "duyet-chiet-khau-minihtc", Version = 1, CreatedBy = "sales@vinacore.vn", CreatedAt = DateTime.Now.AddDays(-10), UpdatedAt = DateTime.Now.AddDays(-2), PublishedAt = DateTime.Now.AddDays(-2) },
            new() { OrgId = org, Code = "FORM-B2B-ACCEPT", Title = "Biên bản Nghiệm thu B2B", Description = "Xác nhận bàn giao đủ số lượng, chất lượng lô hàng doanh nghiệp và kích hoạt xuất hóa đơn VAT.", Category = "B2B", SchemaJson = b2bAcceptSchema, Status = "Published", PublicSlug = "bien-ban-nghiem-thu-b2b", Version = 1, CreatedBy = "b2b@vinacore.vn", CreatedAt = DateTime.Now.AddDays(-8), UpdatedAt = DateTime.Now.AddDays(-2), PublishedAt = DateTime.Now.AddDays(-2) },
            new() { OrgId = org, Code = "FORM-COD-VIETQR", Title = "Phiếu Đối soát Đổi COD sang VietQR", Description = "Ghi nhận giao dịch khách hàng chuyển từ thu hộ COD sang quét VietQR hưởng voucher 15K.", Category = "Tài chính", SchemaJson = codVietQrSchema, Status = "Published", PublicSlug = "doi-soat-cod-vietqr", Version = 1, CreatedBy = "ketoan@vinacore.vn", CreatedAt = DateTime.Now.AddDays(-7), UpdatedAt = DateTime.Now.AddDays(-1), PublishedAt = DateTime.Now.AddDays(-1) },
            new() { OrgId = org, Code = "FORM-WMS-TRANSFER", Title = "Phiếu Điều chuyển Kho Liên vùng", Description = "Đề xuất luân chuyển tồn kho giữa Long Biên, Hải Phòng, Đà Nẵng và Thủ Đức.", Category = "Kho vận", SchemaJson = wmsTransferSchema, Status = "Draft", PublicSlug = "dieu-chuyen-kho-lien-vung", Version = 1, CreatedBy = "wms@vinacore.vn", CreatedAt = DateTime.Now.AddDays(-5), UpdatedAt = DateTime.Now.AddDays(-1) }
        };

        var formMap = new Dictionary<string, DynamicForm>(StringComparer.OrdinalIgnoreCase);
        bool addedForms = false;
        foreach (var fd in richFormDefs)
        {
            var existing = await db.DynamicForms.IgnoreQueryFilters()
                .FirstOrDefaultAsync(f => (f.OrgId == org && f.Code == fd.Code) || f.PublicSlug == fd.PublicSlug);
            if (existing == null)
            {
                db.DynamicForms.Add(fd);
                existing = fd;
                addedForms = true;
            }
            formMap[fd.Code] = existing;
        }
        if (addedForms) await db.SaveChangesAsync();

        var existingSubs = (await db.FormSubmissions.IgnoreQueryFilters()
            .Where(s => s.OrgId == org)
            .Select(s => s.SubmissionCode)
            .ToListAsync())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        void AddRichSub(string formCode, string subCode, string name, string email, object dataObj, string status, string? reviewer, string? reviewNote, int hoursAgo, int? reviewedHoursAgo = null)
        {
            if (existingSubs.Contains(subCode)) return;
            if (!formMap.TryGetValue(formCode, out var form)) return;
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
            existingSubs.Add(subCode);
        }

        AddRichSub("FORM-IMPORT-1688", "SUB-2026-0021", "Nguyễn Minh Tú", "tu.nm@vinacore.vn",
            new { lotCode = "LOT-1688-2026-12A", supplierShop = "Shenzhen SmartAuto Parts Co.", borderGate = "Cửa khẩu Hữu Nghị (Lạng Sơn)", totalCny = 185000, destWarehouse = "Kho Long Biên (Hà Nội)", urgent = true },
            "Pending", null, null, 3);
        AddRichSub("FORM-IMPORT-1688", "SUB-2026-0022", "Lý Thị Thanh Trúc", "truc.ltt@vinacore.vn",
            new { lotCode = "LOT-1688-2026-11C", supplierShop = "Guangzhou CarCare Factory", borderGate = "Cửa khẩu Tân Thanh (Lạng Sơn)", totalCny = 94500, destWarehouse = "Kho Thủ Đức (TP.HCM)", urgent = false },
            "Approved", "quan.tm@vinacore.vn", "Đã duyệt hạn mức nhập kho tháng 12, chuyển XNK mở tờ khai", 96, 80);
        AddRichSub("FORM-IMPORT-1688", "SUB-2026-0023", "Trần Quốc Việt", "viet.tq@vinacore.vn",
            new { lotCode = "LOT-1688-2026-11D", supplierShop = "Yiwu Lighting Accessories", borderGate = "Cửa khẩu Móng Cái (Quảng Ninh)", totalCny = 260000, destWarehouse = "Kho Long Biên (Hà Nội)", urgent = true },
            "Rejected", "thao.np@vinacore.vn", "Tồn kho mã đèn LED hiện đủ bán 60 ngày, hoãn nhập sang tháng sau", 72, 60);

        AddRichSub("FORM-CSAT-2472", "SUB-2026-0024", "Phạm Hoàng Nam", "nam.ph@gmail.com",
            new { touchpoint = "24 giờ sau giao xe/đơn", ticketNo = "DH-2604-1012", npsScore = 10, recommend = true, issueNote = "Giao hàng nhanh, đổi sang VietQR giảm 15K rất tiện." },
            "Approved", "cskh@vinacore.vn", "Đã cộng điểm thành viên cho khách hàng", 48, 44);
        AddRichSub("FORM-CSAT-2472", "SUB-2026-0025", "Võ Thị Thu Thủy", "thuy.vt@gmail.com",
            new { touchpoint = "72 giờ sau sửa chữa/lắp đặt", ticketNo = "RO-2604-0211", npsScore = 9, recommend = true, issueNote = "KTV hướng dẫn kiểm tra áp suất lốp chu đáo." },
            "Approved", "cskh@vinacore.vn", "Đã ghi nhận KPI Xưởng MiniService", 36, 30);
        AddRichSub("FORM-CSAT-2472", "SUB-2026-0026", "Đinh Văn Hùng", "hung.dv@yahoo.com",
            new { touchpoint = "72 giờ sau sửa chữa/lắp đặt", ticketNo = "RO-2604-0225", npsScore = 5, recommend = false, issueNote = "Ốp nhựa taplo lắp chưa khít, cần hẹn kiểm tra lại." },
            "Pending", null, null, 4);

        AddRichSub("FORM-KOC-REG", "SUB-2026-0027", "Nguyễn Thảo My (MyReviewXe)", "my.koc@tiktok.vn",
            new { channelName = "MyReviewXe Official", platform = "TikTok Shop", followers = 285000, phone = "0908112244", sampleRequired = true },
            "Approved", "linh.dn@vinacore.vn", "Đạt tiêu chuẩn KOC hạng Vàng, duyệt gửi combo mẫu + mã hoa hồng 12%", 64, 52);
        AddRichSub("FORM-KOC-REG", "SUB-2026-0028", "Lê Tuấn Khang", "khang.lt@gmail.com",
            new { channelName = "Khang Gara Vlog", platform = "YouTube Shorts", followers = 64000, phone = "0917223355", sampleRequired = true },
            "Pending", null, null, 6);
        AddRichSub("FORM-KOC-REG", "SUB-2026-0029", "Trần Ngọc Diệp", "diep.tn@gmail.com",
            new { channelName = "Diệp Daily", platform = "Facebook Reels", followers = 1800, phone = "0933445566", sampleRequired = true },
            "Rejected", "linh.dn@vinacore.vn", "Kênh chưa đạt ngưỡng tối thiểu 10.000 followers cho đợt cấp mẫu", 50, 42);

        AddRichSub("FORM-RMA-RETURN", "SUB-2026-0030", "Hoàng Anh Đức", "duc.ha@gmail.com",
            new { orderCode = "DH-2604-0877 / ST-99210", requestType = "Đổi mới 1-1 trong 7 ngày", reason = "Camera hành trình bị sọc màn hình khi khởi động", pickupHub = "Kho Long Biên" },
            "Approved", "care@vinacore.vn", "Xác nhận tem MiniStamp hợp lệ, xuất kho đổi mới 1-1", 40, 32);
        AddRichSub("FORM-RMA-RETURN", "SUB-2026-0031", "Bùi Thị Lan", "lan.bt@gmail.com",
            new { orderCode = "DH-2604-0915 / ST-99402", requestType = "Bảo hành sửa chữa chính hãng", reason = "Bơm lốp điện tử không lên nguồn sau 4 tháng sử dụng", pickupHub = "Kho Thủ Đức" },
            "Pending", null, null, 5);
        AddRichSub("FORM-RMA-RETURN", "SUB-2026-0032", "Ngô Quốc Trung", "trung.nq@gmail.com",
            new { orderCode = "DH-2604-0501", requestType = "Hoàn tiền do lỗi vận chuyển", reason = "Tem bảo hành bị rách do tự ý tháo mở", pickupHub = "Gửi qua bưu cục 3PL" },
            "Rejected", "care@vinacore.vn", "Sản phẩm có dấu hiệu tự ý tháo mở làm rách tem niêm phong", 28, 20);

        AddRichSub("FORM-DISCOUNT-HTC", "SUB-2026-0033", "Phạm Thu Hà", "ha.pt@minihtc.vn",
            new { dealerCode = "HTC-HN-01", orderRef = "SO-HTC-2026-441", discountPercent = 8.5, discountAmount = 42500000, justification = "Đơn hàng lô 15 xe cho doanh nghiệp vận tải hành khách" },
            "Pending", null, null, 2);
        AddRichSub("FORM-DISCOUNT-HTC", "SUB-2026-0034", "Nguyễn Hải Đăng", "dang.nh@minihtc.vn",
            new { dealerCode = "HTC-HCM-03", orderRef = "SO-HTC-2026-419", discountPercent = 6.0, discountAmount = 28800000, justification = "Chiết khấu ký hợp đồng nguyên tắc Quý 4 tại MiniShowroom" },
            "Approved", "quan.tm@vinacore.vn", "Đồng ý duyệt chiết khấu 6% theo biên bản thỏa thuận B2B", 76, 68);
        AddRichSub("FORM-DISCOUNT-HTC", "SUB-2026-0035", "Lê Thị Kim Oanh", "oanh.ltk@minihtc.vn",
            new { dealerCode = "HTC-DN-02", orderRef = "SO-HTC-2026-428", discountPercent = 14.0, discountAmount = 56000000, justification = "Đề xuất giảm sâu vượt trần biên lợi nhuận" },
            "Rejected", "quan.tm@vinacore.vn", "Vượt trần chiết khấu tối đa 10% của khu vực Miền Trung", 54, 46);

        AddRichSub("FORM-B2B-ACCEPT", "SUB-2026-0036", "Công ty CP Logistics Phương Đông", "muasam@phuongdonglog.vn",
            new { contractNo = "HDKT-B2B-2026-18", partnerName = "Công ty CP Logistics Phương Đông", deliveredQty = 40, handoverDate = DateTime.Today.AddDays(-3).ToString("yyyy-MM-dd"), invoiceIssued = true },
            "Approved", "b2b@vinacore.vn", "Đã ký biên bản nghiệm thu và phát hành hóa đơn QinvoiceLite", 88, 74);
        AddRichSub("FORM-B2B-ACCEPT", "SUB-2026-0037", "Công ty TNHH Vận tải Biển Đông", "procurement@biendongtrans.vn",
            new { contractNo = "HDKT-B2B-2026-24", partnerName = "Công ty TNHH Vận tải Biển Đông", deliveredQty = 25, handoverDate = DateTime.Today.ToString("yyyy-MM-dd"), invoiceIssued = false },
            "Pending", null, null, 1);

        AddRichSub("FORM-COD-VIETQR", "SUB-2026-0038", "Trịnh Quang Hải", "hai.tq@gmail.com",
            new { orderCode = "DH-2604-1012", vietQrTransId = "FT263419082112", paidAmount = 1435000, voucherApplied = true },
            "Approved", "ketoan@vinacore.vn", "Đã khớp sao kê VietQR + áp dụng voucher 15K", 32, 26);
        AddRichSub("FORM-COD-VIETQR", "SUB-2026-0039", "Ngô Thanh Tâm", "tam.nt@gmail.com",
            new { orderCode = "DH-2604-1024", vietQrTransId = "FT263419082994", paidAmount = 2185000, voucherApplied = true },
            "Pending", null, null, 2);
        AddRichSub("FORM-COD-VIETQR", "SUB-2026-0040", "Đặng Văn Long", "long.dv@gmail.com",
            new { orderCode = "DH-2604-0999", vietQrTransId = "FT263419000001", paidAmount = 450000, voucherApplied = false },
            "Rejected", "ketoan@vinacore.vn", "Số tiền chuyển thiếu 150.000đ so với giá trị đơn sau giảm", 24, 18);

        AddRichSub("FORM-WMS-TRANSFER", "SUB-2026-0041", "Phan Văn Tài", "tai.pv@vinacore.vn",
            new { fromHub = "Cảng Hải Phòng", toHub = "Kho Long Biên (HN)", skuCount = 120, etaDate = DateTime.Today.AddDays(2).ToString("yyyy-MM-dd") },
            "Approved", "thao.np@vinacore.vn", "Đã điều xe tải 5 tấn nhận hàng tại Cảng Hải Phòng", 44, 38);
        AddRichSub("FORM-WMS-TRANSFER", "SUB-2026-0042", "Phạm Thu Dung", "dung.pt@vinacore.vn",
            new { fromHub = "Kho Thủ Đức (HCM)", toHub = "Kho Đà Nẵng", skuCount = 45, etaDate = DateTime.Today.AddDays(4).ToString("yyyy-MM-dd") },
            "Pending", null, null, 3);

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
