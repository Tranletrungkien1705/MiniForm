using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MiniForm.Data;
using MiniForm.Services;
using Xunit;

namespace MiniForm.Tests;

public class EnterpriseWorkflowTests
{
    private static async Task<(AppDbContext db, FormService formSvc, MasterAndBiService biSvc, FormExportService expSvc, SqliteConnection conn)> CreateContextAsync()
    {
        var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        var opt = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options;
        var db = new AppDbContext(opt);
        await Seeder.SeedAsync(db);
        var tenant = new TenantContext { OrgId = TenantContext.DefaultOrgId };
        return (db, new FormService(db, tenant), new MasterAndBiService(db, tenant), new FormExportService(db, tenant), conn);
    }

    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);
    private static JsonElement ToJson(object obj) => JsonSerializer.SerializeToElement(obj, WebJson);

    [Fact]
    public async Task MultiLevelApproval_ReturnForRevision_AntiSelfApprove_And_Void_WithAuditTrail()
    {
        var (db, svc, _, _, conn) = await CreateContextAsync();
        using (conn)
        {
            var wf = await db.WorkflowDefinitions.FirstAsync(w => w.Code == "WF-FIN-2LEVEL");
            var created = ToJson(await svc.CreateFormAsync(new CreateDynamicFormDto(
                "FORM-WF-TEST",
                "Đề nghị Tạm ứng Đa cấp",
                "Test workflow 2 cấp",
                "Tài chính",
                [
                    new FormFieldDef("amount", "Số tiền", "currency", true, Min: 100000),
                    new FormFieldDef("invoice", "Số hóa đơn GTGT", "text", false, RequiredWhen: new FieldConditionRule("amount", "gte", "2000000"))
                ],
                DefaultWorkflowId: wf.Id
            ), "admin@minisso.dev"));

            var formId = created.GetProperty("id").GetInt64();
            var slug = created.GetProperty("publicSlug").GetString()!;
            await svc.PublishFormAsync(formId, "admin@minisso.dev");

            // Conditional requiredWhen: amount >= 2,000,000 requires invoice!
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.SubmitPublicFormAsync(slug, new SubmitFormDto(
                "Lê Văn Bình",
                "binh.lv@vinacore.vn",
                new Dictionary<string, JsonElement> { ["amount"] = JsonSerializer.SerializeToElement(5000000) }
            )));

            // Valid submit -> enters Level1Review
            var sub = ToJson((await svc.SubmitPublicFormAsync(slug, new SubmitFormDto(
                "Lê Văn Bình",
                "binh.lv@vinacore.vn",
                new Dictionary<string, JsonElement>
                {
                    ["amount"] = JsonSerializer.SerializeToElement(5000000),
                    ["invoice"] = JsonSerializer.SerializeToElement("HD-001")
                }
            )))!);
            var subId = sub.GetProperty("id").GetInt64();
            var subCode = sub.GetProperty("submissionCode").GetString()!;
            Assert.Equal("Level1Review", sub.GetProperty("status").GetString());

            // Anti-self-approval (Maker == Checker) must throw
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                svc.ActSubmissionAsync(subId, new SubmissionActionDto("Approve", "Tự duyệt"), "binh.lv@vinacore.vn"));

            // Step 1 Approve -> moves to Level2Review
            var step1 = ToJson((await svc.ActSubmissionAsync(subId, new SubmissionActionDto("Approve", "Đạt bước 1"), "sales@minisso.dev"))!);
            Assert.Equal("Level2Review", step1.GetProperty("status").GetString());
            Assert.Equal(2, step1.GetProperty("currentStepNo").GetInt32());

            // Step 2 ReturnForRevision
            var ret = ToJson((await svc.ActSubmissionAsync(subId, new SubmissionActionDto("ReturnForRevision", "Bổ sung ảnh chụp hóa đơn"), "ketoan@vinacore.vn"))!);
            Assert.Equal("ReturnedForRevision", ret.GetProperty("status").GetString());

            // Public Resubmit -> resumes Level2Review
            var resub = ToJson((await svc.ResubmitPublicSubmissionAsync(subCode, new Dictionary<string, JsonElement>
            {
                ["amount"] = JsonSerializer.SerializeToElement(5000000),
                ["invoice"] = JsonSerializer.SerializeToElement("HD-001-SIGNED")
            }, "Đã bổ sung"))!);
            Assert.Equal("Level2Review", resub.GetProperty("status").GetString());

            // Step 2 Approve -> Approved
            var finalApp = ToJson((await svc.ActSubmissionAsync(subId, new SubmissionActionDto("Approve", "Duyệt chi"), "ketoan@vinacore.vn"))!);
            Assert.Equal("Approved", finalApp.GetProperty("status").GetString());

            // Void approved decision -> Voided
            var voided = ToJson((await svc.ActSubmissionAsync(subId, new SubmissionActionDto("Void", "Phát hiện trùng chứng từ"), "admin@minisso.dev"))!);
            Assert.Equal("Voided", voided.GetProperty("status").GetString());

            // Verify immutable audit log chain
            var detail = ToJson((await svc.GetSubmissionAsync(subId))!);
            Assert.True(detail.GetProperty("auditTrail").GetArrayLength() >= 6);
        }
    }

    [Fact]
    public async Task FormVersioning_CreatesImmutableSnapshot_OnUpdatePublished()
    {
        var (_, svc, _, _, conn) = await CreateContextAsync();
        using (conn)
        {
            var created = ToJson(await svc.CreateFormAsync(new CreateDynamicFormDto(
                "FORM-VER-1", "Biểu mẫu Phiên bản", null, "Nhân sự",
                [new FormFieldDef("fullName", "Họ tên", "text", true)]
            ), "admin@minisso.dev"));
            var formId = created.GetProperty("id").GetInt64();
            await svc.PublishFormAsync(formId, "admin@minisso.dev");

            var updated = ToJson((await svc.UpdateFormAsync(formId, new UpdateDynamicFormDto(
                "Biểu mẫu Phiên bản v2", null, null,
                [
                    new FormFieldDef("fullName", "Họ và tên đầy đủ", "text", true),
                    new FormFieldDef("phone", "SĐT", "text", true, Pattern: @"^0\d{9}$")
                ],
                ChangeSummary: "Thêm SĐT"
            ), "admin@minisso.dev"))!);

            Assert.Equal(2, updated.GetProperty("version").GetInt32());
            var versions = ToJson((await svc.GetFormVersionsAsync(formId))!);
            Assert.Equal(2, versions.GetProperty("items").GetArrayLength());
        }
    }

    [Fact]
    public async Task MasterData_And_BiReports_And_PdfSharpCoreExports_Work()
    {
        var (_, _, biSvc, expSvc, conn) = await CreateContextAsync();
        using (conn)
        {
            var cat = await biSvc.UpsertCategoryAsync(null, new FormCategoryDto("CAT-TEST", "Kiểm thử", "#0f766e"));
            Assert.NotNull(cat);

            var unit = await biSvc.UpsertOrgUnitAsync(null, new OrgUnitDto("UNIT-QA", "Phòng QA", "Department", "CC-QA", "qa@vinacore.vn", 40_000_000m));
            Assert.NotNull(unit);

            var sla = await biSvc.UpsertSlaPolicyAsync(null, new SlaPolicyDto("SLA-QA-8H", "SLA QA 8h", "High", 2, 8));
            Assert.NotNull(sla);

            var bi = ToJson(await biSvc.GetBiReportAsync());
            Assert.True(bi.GetProperty("kpis").GetProperty("totalSubmissions").GetInt32() >= 42);
            Assert.True(bi.GetProperty("volumeByForm").GetArrayLength() >= 16);
            Assert.True(bi.GetProperty("approverBottlenecks").GetArrayLength() >= 1);

            var biPdf = await expSvc.ExportBiOverviewPdfAsync();
            Assert.Equal("%PDF-", Encoding.ASCII.GetString(biPdf.Content[..5]));

            var tblXlsx = expSvc.ExportTableExcel(new TableExportDto("Test", "Sheet1", "Sheet1", ["Mã", "Tên"], [["A", "B"]]));
            Assert.Equal(new byte[] { 0x50, 0x4B, 0x03, 0x04 }, tblXlsx.Content[..4]);

            var tblPdf = expSvc.ExportTablePdf(new TableExportDto("BÁO CÁO TEST", "Phụ đề", null, ["Mã", "Tên"], [["A", "Kiểm tra tiếng Việt có dấu"]]));
            Assert.Equal("%PDF-", Encoding.ASCII.GetString(tblPdf.Content[..5]));
        }
    }
}
