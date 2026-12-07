using System.Text;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MiniForm.Data;
using MiniForm.Services;
using Xunit;

namespace MiniForm.Tests;

public class ExportTests
{
    private static async Task<(AppDbContext db, IFormExportService exp, SqliteConnection conn)> NewExportSvc()
    {
        var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        var opt = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options;
        var db = new AppDbContext(opt);
        await Seeder.SeedAsync(db);
        var tenant = new TenantContext { OrgId = TenantContext.DefaultOrgId };
        return (db, new FormExportService(db, tenant), conn);
    }

    [Fact]
    public async Task ExportFormsExcel_ProducesValidXlsx_WithMultiSheets()
    {
        var (_, exp, conn) = await NewExportSvc();
        using (conn)
        {
            var file = await exp.ExportFormsExcelAsync();
            Assert.NotNull(file.Content);
            Assert.True(file.Content.Length > 100);
            Assert.Equal(new byte[] { 0x50, 0x4B, 0x03, 0x04 }, file.Content[..4]);

            using var ms = new MemoryStream(file.Content);
            using var wb = new XLWorkbook(ms);
            Assert.True(wb.Worksheets.Contains("Danh sách Biểu mẫu"));
            Assert.True(wb.Worksheets.Contains("Phiếu nộp Submissions"));

            var wsForms = wb.Worksheet("Danh sách Biểu mẫu");
            Assert.Equal("Mã biểu mẫu", wsForms.Cell(1, 2).GetString());
            Assert.False(string.IsNullOrWhiteSpace(wsForms.Cell(2, 2).GetString()));

            var wsSubs = wb.Worksheet("Phiếu nộp Submissions");
            Assert.Equal("Mã hồ sơ", wsSubs.Cell(1, 2).GetString());
            Assert.False(string.IsNullOrWhiteSpace(wsSubs.Cell(2, 2).GetString()));
        }
    }

    [Fact]
    public async Task ExportFormSummaryPdf_ProducesValidPdf_AndNullWhenMissing()
    {
        var (db, exp, conn) = await NewExportSvc();
        using (conn)
        {
            var formId = await db.DynamicForms.Select(f => f.Id).FirstAsync();
            var pdf = await exp.ExportFormSummaryPdfAsync(formId);
            Assert.NotNull(pdf);
            Assert.Equal("%PDF-", Encoding.ASCII.GetString(pdf!.Value.Content[..5]));

            var missing = await exp.ExportFormSummaryPdfAsync(99999999L);
            Assert.Null(missing);
        }
    }

    [Fact]
    public async Task ExportSubmissionPdf_ProducesValidPdf_AndNullWhenMissing()
    {
        var (db, exp, conn) = await NewExportSvc();
        using (conn)
        {
            var subId = await db.FormSubmissions.Select(s => s.Id).FirstAsync();
            var pdf = await exp.ExportSubmissionPdfAsync(subId);
            Assert.NotNull(pdf);
            Assert.Equal("%PDF-", Encoding.ASCII.GetString(pdf!.Value.Content[..5]));

            var missing = await exp.ExportSubmissionPdfAsync(99999999L);
            Assert.Null(missing);
        }
    }
}
