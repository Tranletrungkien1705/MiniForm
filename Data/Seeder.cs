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
            db.Orgs.Add(new Org { Id = org, Name = "VinaCore Issuer", ApiKey = "demo-form" });

        if (!await db.Templates.AnyAsync())
        {
            var t1 = new FormTemplate { OrgId = org, TemplateNo = "01GTKT0/001", Symbol = "C22TAA", FromNo = 1, ToNo = 1000, NextNo = 3, Status = "Active" };
            var t2 = new FormTemplate { OrgId = org, TemplateNo = "02GTTT0/002", Symbol = "K25TBH", FromNo = 1, ToNo = 500, NextNo = 2, Status = "Active" };
            db.Templates.AddRange(t1, t2);
            await db.SaveChangesAsync();

            db.Issued.AddRange(
                new IssuedForm { OrgId = org, TemplateId = t1.Id, No = 1, Serial = "C22TAA-0000001", Status = "Used", RefNo = "HD-2026-0001", At = DateTime.Now.AddDays(-2) },
                new IssuedForm { OrgId = org, TemplateId = t1.Id, No = 2, Serial = "C22TAA-0000002", Status = "Cancelled", RefNo = "HD-2026-0002", CancelReason = "Sai thông tin mã số thuế người mua", At = DateTime.Now.AddDays(-1) },
                new IssuedForm { OrgId = org, TemplateId = t2.Id, No = 1, Serial = "K25TBH-0000001", Status = "Used", RefNo = "PXK-2026-011", At = DateTime.Now.AddHours(-5) }
            );
        }

        if (!await db.DynamicForms.AnyAsync())
        {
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

            var f1 = new DynamicForm
            {
                OrgId = org, Code = "FORM-ONBOARD", Title = "Phiếu Tiếp nhận Nhân sự Mới",
                Description = "Thu thập thông tin đầu vào, cấp phát trang thiết bị và tài khoản nội bộ cho nhân viên mới.",
                Category = "Nhân sự", SchemaJson = onboardSchema, Status = "Published", PublicSlug = "tiep-nhan-nhan-su",
                Version = 2, CreatedBy = "admin@minisso.dev", CreatedAt = DateTime.Now.AddDays(-10), UpdatedAt = DateTime.Now.AddDays(-3), PublishedAt = DateTime.Now.AddDays(-3)
            };
            var f2 = new DynamicForm
            {
                OrgId = org, Code = "FORM-EXPENSE", Title = "Đề nghị Thanh toán & Tạm ứng",
                Description = "Biểu mẫu trình ký tạm ứng công tác phí, chi phí tiếp khách và mua sắm văn phòng.",
                Category = "Tài chính", SchemaJson = expenseSchema, Status = "Published", PublicSlug = "de-nghi-tam-ung",
                Version = 1, CreatedBy = "admin@minisso.dev", CreatedAt = DateTime.Now.AddDays(-7), UpdatedAt = DateTime.Now.AddDays(-6), PublishedAt = DateTime.Now.AddDays(-6)
            };
            var f3 = new DynamicForm
            {
                OrgId = org, Code = "FORM-SURVEY", Title = "Khảo sát Chất lượng Dịch vụ Đại lý",
                Description = "Bản nháp khảo sát định kỳ quý đối với hệ thống đại lý ủy quyền.",
                Category = "CSKH", SchemaJson = surveySchema, Status = "Draft", PublicSlug = "khao-sat-dai-ly",
                Version = 1, CreatedBy = "sales@minisso.dev", CreatedAt = DateTime.Now.AddDays(-2), UpdatedAt = DateTime.Now.AddDays(-1)
            };

            db.DynamicForms.AddRange(f1, f2, f3);
            await db.SaveChangesAsync();

            db.FormSubmissions.AddRange(
                new FormSubmission
                {
                    OrgId = org, FormId = f1.Id, SubmissionCode = "SUB-2026-0001", SubmitterName = "Trần Hoàng Long", SubmitterEmail = "long.th@vinacore.vn",
                    DataJson = JsonSerializer.Serialize(new { fullName = "Trần Hoàng Long", department = "Công nghệ Thông tin", startDate = DateTime.Today.AddDays(5).ToString("yyyy-MM-dd"), laptopRequired = true, note = "Cần quyền Git & VPN" }),
                    Status = "Pending", SubmittedAt = DateTime.Now.AddHours(-3)
                },
                new FormSubmission
                {
                    OrgId = org, FormId = f1.Id, SubmissionCode = "SUB-2026-0002", SubmitterName = "Nguyễn Ngọc Bích", SubmitterEmail = "bich.nn@vinacore.vn",
                    DataJson = JsonSerializer.Serialize(new { fullName = "Nguyễn Ngọc Bích", department = "Kinh doanh", startDate = DateTime.Today.AddDays(-2).ToString("yyyy-MM-dd"), laptopRequired = false, note = "Đã có máy cá nhân" }),
                    Status = "Approved", Reviewer = "admin@minisso.dev", ReviewNote = "Đã bàn giao thẻ nhân viên và email", SubmittedAt = DateTime.Now.AddDays(-4), ReviewedAt = DateTime.Now.AddDays(-3)
                },
                new FormSubmission
                {
                    OrgId = org, FormId = f2.Id, SubmissionCode = "SUB-2026-0003", SubmitterName = "Lê Minh Tuấn", SubmitterEmail = "tuan.lm@vinacore.vn",
                    DataJson = JsonSerializer.Serialize(new { expenseTitle = "Công tác phí triển khai hệ thống Đà Nẵng", amount = 8500000, costCenter = "Kinh doanh Miền Bắc", needDate = DateTime.Today.AddDays(2).ToString("yyyy-MM-dd"), justification = "Vé máy bay + khách sạn 3 đêm" }),
                    Status = "Pending", SubmittedAt = DateTime.Now.AddHours(-1)
                },
                new FormSubmission
                {
                    OrgId = org, FormId = f2.Id, SubmissionCode = "SUB-2026-0004", SubmitterName = "Phạm Văn Hải", SubmitterEmail = "hai.pv@vinacore.vn",
                    DataJson = JsonSerializer.Serialize(new { expenseTitle = "Mua sắm thiết bị test không có hóa đơn GTGT", amount = 4200000, costCenter = "Vận hành Kho", needDate = DateTime.Today.ToString("yyyy-MM-dd"), justification = "Chờ bổ sung hóa đơn đỏ" }),
                    Status = "Rejected", Reviewer = "admin@minisso.dev", ReviewNote = "Thiếu hóa đơn GTGT hợp lệ theo quy chế tài chính", SubmittedAt = DateTime.Now.AddDays(-2), ReviewedAt = DateTime.Now.AddDays(-1)
                }
            );
        }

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
