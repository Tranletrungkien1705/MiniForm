using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MiniForm.Data;
using MiniForm.Services;
using Xunit;

namespace MiniForm.Tests;

public class FormServiceTests
{
    private static async Task<(AppDbContext db, IFormService svc, SqliteConnection conn)> NewSvc()
    {
        var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        var opt = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options;
        var db = new AppDbContext(opt);
        await Seeder.SeedAsync(db);
        var tenant = new TenantContext { OrgId = TenantContext.DefaultOrgId };
        return (db, new FormService(db, tenant), conn);
    }

    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);
    private static JsonElement ToJson(object obj) => JsonSerializer.SerializeToElement(obj, WebJson);

    [Fact]
    public async Task DynamicForm_Builder_Publish_PublicSubmit_Review_CsvExport_Workflow()
    {
        var (db, svc, conn) = await NewSvc();
        using (conn)
        {
            var created = ToJson(await svc.CreateFormAsync(new CreateDynamicFormDto(
                "FORM-TEST", "Phiếu Đề nghị Cấp Thiết bị", "Mô tả", "CNTT",
                [new FormFieldDef("device", "Tên thiết bị", "text", true), new FormFieldDef("qty", "Số lượng", "number", true)]
            ), "admin@minisso.dev"));

            var formId = created.GetProperty("id").GetInt64();
            var slug = created.GetProperty("publicSlug").GetString()!;

            // Chưa publish → public trả null
            Assert.Null(await svc.GetPublicFormAsync(slug));

            await svc.PublishFormAsync(formId);
            var pub = await svc.GetPublicFormAsync(slug);
            Assert.NotNull(pub);

            // Thiếu trường bắt buộc → InvalidOperationException
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                svc.SubmitPublicFormAsync(slug, new SubmitFormDto("Nguyễn A", "a@vinacore.vn", new())));

            // Nộp hợp lệ (kèm payload có ký tự công thức '=' để test CSV injection neutralization)
            var payload = new Dictionary<string, JsonElement>
            {
                ["device"] = JsonSerializer.SerializeToElement("=CMD('calc')"),
                ["qty"] = JsonSerializer.SerializeToElement(2)
            };
            var sub = ToJson((await svc.SubmitPublicFormAsync(slug, new SubmitFormDto("Nguyễn A", "a@vinacore.vn", payload)))!);
            var subId = sub.GetProperty("id").GetInt64();
            Assert.Equal("Pending", sub.GetProperty("status").GetString());

            // Duyệt hồ sơ
            var rev = ToJson((await svc.ReviewSubmissionAsync(subId, new ReviewSubmissionDto(true, "Đã duyệt"), "admin@minisso.dev"))!);
            Assert.Equal("Approved", rev.GetProperty("status").GetString());

            // Duyệt lại lần 2 bị chặn
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                svc.ReviewSubmissionAsync(subId, new ReviewSubmissionDto(false, "Đổi ý"), "admin@minisso.dev"));

            // Export CSV an toàn công thức & có UTF-8 BOM
            var exp = await svc.ExportFormCsvAsync(formId);
            Assert.NotNull(exp);
            var csv = Encoding.UTF8.GetString(exp!.Value.Content);
            Assert.Contains("\"'=CMD('calc')\"", csv);
        }
    }

    [Fact]
    public async Task FormTemplate_Allocate_And_Cancel_Workflow()
    {
        var (db, svc, conn) = await NewSvc();
        using (conn)
        {
            var reg = ToJson(await svc.RegisterAsync(new RegisterTemplateDto("01GTKT0/999", "T26ABC", 1, 2)));
            var tid = reg.GetProperty("id").GetInt64();

            var a1 = ToJson((await svc.AllocateAsync(tid, "INV-01"))!);
            Assert.Equal("T26ABC-0000001", a1.GetProperty("serial").GetString());

            var c1 = ToJson((await svc.CancelAsync(tid, 1, "Hủy test"))!);
            Assert.Equal("Cancelled", c1.GetProperty("status").GetString());

            var a2 = ToJson((await svc.AllocateAsync(tid, "INV-02"))!);
            Assert.Equal("Closed", a2.GetProperty("templateStatus").GetString());

            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.AllocateAsync(tid, "INV-03"));
        }
    }

    [Fact]
    public async Task Seeder_Backfill_IsIdempotent_And_PopulatesRichData()
    {
        var (db, _, conn) = await NewSvc();
        using (conn)
        {
            var f1 = await db.DynamicForms.CountAsync();
            var s1 = await db.FormSubmissions.CountAsync();

            Assert.True(f1 >= 16);
            Assert.True(s1 >= 42);

            await Seeder.SeedAsync(db);
            Assert.Equal(f1, await db.DynamicForms.CountAsync());
            Assert.Equal(s1, await db.FormSubmissions.CountAsync());
        }
    }
}
