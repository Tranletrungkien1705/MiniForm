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
    public async Task Approval_NeedsAssigneeOrManager_RespectsLimit_AndRunsOnce()
    {
        var (db, svc, biSvc, _, conn) = await CreateContextAsync();
        using (conn)
        {
            var step = await db.ApprovalTasks.FirstAsync(t => t.Status == "Pending" && !db.ApprovalTasks.Any(n => n.SubmissionId == t.SubmissionId && n.Status == "Waiting"));
            var sub = await db.FormSubmissions.FirstAsync(s => s.Id == step.SubmissionId);
            step.AssignedTo = "nguoi.duyet@vinacore.vn"; sub.Status = "Level1Review"; sub.CurrentStepNo = step.StepNo; sub.NormalizedAmountVnd = 9_000_000m; sub.SubmitterEmail = "nop@vinacore.vn";
            await db.SaveChangesAsync();
            await biSvc.UpsertMemberRoleAsync(null, new MemberRoleDto("nguoi.duyet@vinacore.vn", "Người duyệt", null, "DepartmentApprover", 5_000_000m));
            var approve = new SubmissionActionDto("Approve", "Đạt");
            string[] staff = ["User"];

            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.ActSubmissionAsync(sub.Id, approve, "nguoi.la@vinacore.vn", staff));
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.ActSubmissionAsync(sub.Id, approve, "nguoi.duyet@vinacore.vn", staff)); // vượt hạn mức
            db.ChangeTracker.Clear();

            // Người khác vừa trả hồ sơ trong lúc quản lý đang mở: lần ghi sau phải bị từ chối.
            await db.FormSubmissions.FirstAsync(s => s.Id == sub.Id);
            await db.Database.ExecuteSqlRawAsync("UPDATE FormSubmissions SET Status = 'Rejected' WHERE Id = {0}", sub.Id);
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.ActSubmissionAsync(sub.Id, approve, "quanly@vinacore.vn", ["Manager"]));
            Assert.Equal("Rejected", (await db.FormSubmissions.AsNoTracking().FirstAsync(s => s.Id == sub.Id)).Status);
        }
    }

    [Theory]
    [InlineData("service", null, true)]
    [InlineData("VaiLa", null, true)]
    [InlineData("User", "CHUA-GAN", true)]
    [InlineData("User", "VINACORE", false)]
    [InlineData("Warehouse", null, false)]
    public void UnknownRoles_AndUnassignedAccounts_AreExternal(string role, string? tenant, bool external)
    {
        var id = new System.Security.Claims.ClaimsIdentity([new("role", role)], "test");
        if (tenant != null) id.AddClaim(new("tenant", tenant));
        Assert.Equal(external, AccessRules.IsExternal(new(id)));
    }

    [Theory]
    [InlineData(true, "Dealer")]
    [InlineData(false, "Dealer", "Admin")]
    [InlineData(false, "User")]
    [InlineData(false)]
    public void OnlyOutsideRoles_AreExternal(bool expected, params string[] roles) =>
        Assert.Equal(expected, AccessRules.IsExternal(new(new System.Security.Claims.ClaimsIdentity(roles.Select(r => new System.Security.Claims.Claim("role", r)), "test"))));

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
            var trackingToken = sub.GetProperty("trackingToken").GetString()!;
            Assert.Equal("Level1Review", sub.GetProperty("status").GetString());

            // Tracking without or with wrong token must be rejected
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => svc.TrackPublicSubmissionAsync(subCode, null));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => svc.TrackPublicSubmissionAsync(subCode, "WRONGTOKEN00"));
            var tracked = ToJson((await svc.TrackPublicSubmissionAsync(subCode, trackingToken))!);
            Assert.Equal(subCode, tracked.GetProperty("submissionCode").GetString());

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

            // Public Resubmit without valid token must fail; with valid token resumes Level2Review
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => svc.ResubmitPublicSubmissionAsync(subCode, new Dictionary<string, JsonElement>
            {
                ["amount"] = JsonSerializer.SerializeToElement(5000000),
                ["invoice"] = JsonSerializer.SerializeToElement("HD-001-SIGNED")
            }, "Đã bổ sung", "INVALIDTOKEN"));
            var resub = ToJson((await svc.ResubmitPublicSubmissionAsync(subCode, new Dictionary<string, JsonElement>
            {
                ["amount"] = JsonSerializer.SerializeToElement(5000000),
                ["invoice"] = JsonSerializer.SerializeToElement("HD-001-SIGNED")
            }, "Đã bổ sung", trackingToken))!);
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

    [Fact]
    public async Task Wave23_CrossFieldRules_AuthorityMatrix_Delegation_Revisions_SlaSweep_And_LedgerPdf()
    {
        var (db, svc, biSvc, expSvc, conn) = await CreateContextAsync();
        using (conn)
        {
            // 1. Cross-field validation & repeater_table
            var wf = await db.WorkflowDefinitions.FirstAsync(w => w.Code == "WF-FIN-2LEVEL");
            var step1Target = await db.WorkflowSteps.Where(s => s.WorkflowId == wf.Id && s.StepNo == 1).Select(s => s.ApproverTarget).FirstAsync();

            var created = ToJson(await svc.CreateFormAsync(new CreateDynamicFormDto(
                "FORM-W23",
                "Đề nghị Thanh toán & Bảng kê chi tiết",
                "Wave 2-3 test",
                "Tài chính",
                [
                    new FormFieldDef("budgetLimit", "Hạn mức ngân sách", "currency", true),
                    new FormFieldDef("amount", "Số tiền đề nghị", "currency", true),
                    new FormFieldDef("items", "Bảng kê hạng mục", "repeater_table", true, Columns: [
                        new RepeaterColumnDef("item", "Hạng mục", "text"),
                        new RepeaterColumnDef("cost", "Thành tiền", "number")
                    ])
                ],
                ValidationRules: [
                    new CrossValidationRuleDto("Kiểm tra vượt ngân sách", "amount", "lte", "budgetLimit", "Số tiền đề nghị vượt hạn mức ngân sách!")
                ]
            ), "admin@minisso.dev"));

            var formId = created.GetProperty("id").GetInt64();
            var slug = created.GetProperty("publicSlug").GetString()!;
            await svc.PublishFormAsync(formId, "admin@minisso.dev");

            // 2. AuthorityMatrix rule routing high amount >= 80M to WF-FIN-2LEVEL + Active Delegation auto-assignment
            await biSvc.UpsertAuthorityMatrixAsync(null, new AuthorityMatrixDto(
                "RULE-W23-80M", "Expense", null, "VND", 80_000_000m, 500_000_000m, null, "CFO", wf.Id, true, true));

            await biSvc.UpsertDelegationAsync(null, new DelegationDto(
                "DEL-W23-TEST", step1Target, "backup.approver@vinacore.vn", "All", 200_000_000m,
                DateTime.Now.AddHours(-2), DateTime.Now.AddDays(5), "Đi công tác", "Active"));

            // Cross-field violation must throw
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.SubmitPublicFormAsync(slug, new SubmitFormDto(
                "Trần Thị Minh",
                "minh.tt@vinacore.vn",
                new Dictionary<string, JsonElement>
                {
                    ["budgetLimit"] = JsonSerializer.SerializeToElement(50_000_000m),
                    ["amount"] = JsonSerializer.SerializeToElement(90_000_000m),
                    ["items"] = JsonSerializer.SerializeToElement(new[] { new { item = "Máy chủ", cost = 90_000_000 } })
                }
            )));

            // Valid submit -> triggers WF-FIN-2LEVEL + Delegation + Revision v1
            var subRes = ToJson((await svc.SubmitPublicFormAsync(slug, new SubmitFormDto(
                "Trần Thị Minh",
                "minh.tt@vinacore.vn",
                new Dictionary<string, JsonElement>
                {
                    ["budgetLimit"] = JsonSerializer.SerializeToElement(120_000_000m),
                    ["amount"] = JsonSerializer.SerializeToElement(95_000_000m),
                    ["items"] = JsonSerializer.SerializeToElement(new[] { new { item = "Thiết bị mạng", cost = 95_000_000 } })
                }
            )))!);

            var subId = subRes.GetProperty("id").GetInt64();
            var subCode = subRes.GetProperty("submissionCode").GetString()!;
            var trackingToken = subRes.GetProperty("trackingToken").GetString()!;
            Assert.Equal("Level1Review", subRes.GetProperty("status").GetString());

            // Verify BI report inclusive 'to' date (from == to == today at 00:00:00) includes today's submission
            var biToday = ToJson(await biSvc.GetBiReportAsync(DateTime.Today, DateTime.Today));
            Assert.True(biToday.GetProperty("kpis").GetProperty("totalSubmissions").GetInt32() >= 1);

            var task1 = await db.ApprovalTasks.FirstAsync(t => t.SubmissionId == subId && t.StepNo == 1);
            Assert.Equal("backup.approver@vinacore.vn", task1.AssignedTo);
            Assert.Equal(step1Target, task1.DelegatedFrom);

            // Return + Resubmit creates Revision v2
            await svc.ActSubmissionAsync(subId, new SubmissionActionDto("ReturnForRevision", "Bổ sung báo giá"), "backup.approver@vinacore.vn");
            await svc.ResubmitPublicSubmissionAsync(subCode, new Dictionary<string, JsonElement>
            {
                ["budgetLimit"] = JsonSerializer.SerializeToElement(120_000_000m),
                ["amount"] = JsonSerializer.SerializeToElement(92_000_000m),
                ["items"] = JsonSerializer.SerializeToElement(new[] { new { item = "Thiết bị mạng (đã chiết khấu)", cost = 92_000_000 } })
            }, "Cập nhật giá sau thương thảo", trackingToken);

            // Disabling AllowPublicTracking blocks tracking even with valid token
            var formEntity = await db.DynamicForms.FirstAsync(x => x.PublicSlug == slug);
            formEntity.AllowPublicTracking = false;
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => svc.TrackPublicSubmissionAsync(subCode, trackingToken));
            formEntity.AllowPublicTracking = true;
            await db.SaveChangesAsync();

            var revs = ToJson((await svc.GetSubmissionRevisionsAsync(subId))!);
            Assert.Equal(2, revs.GetProperty("items").GetArrayLength());

            // 3. Simulate overdue SLA task -> SweepSlaEscalationsAsync escalates it
            task1 = await db.ApprovalTasks.FirstAsync(t => t.SubmissionId == subId && t.StepNo == 1);
            task1.DueAt = DateTime.Now.AddHours(-5);
            await db.SaveChangesAsync();

            var sweep = ToJson(await svc.SweepSlaEscalationsAsync("sla-test"));
            Assert.True(sweep.GetProperty("escalatedCount").GetInt32() >= 1);
            Assert.Equal("Escalated", (await db.FormSubmissions.FirstAsync(s => s.Id == subId)).Status);

            // 4. Webhooks, MemberRoles & Template Ledger PDF + Enriched BI
            var wh = ToJson(await biSvc.UpsertWebhookAsync(null, new WebhookEndpointDto("WH-TEST", "MiniHR", "https://example.invalid/hook", "submission.approved")));
            var ping = ToJson((await biSvc.TestTriggerWebhookAsync(wh.GetProperty("id").GetInt64()))!);
            Assert.True(ping.GetProperty("ok").GetBoolean());

            await biSvc.UpsertMemberRoleAsync(null, new MemberRoleDto("verifier@vinacore.vn", "Người kiểm soát", null, "Auditor", 50_000_000m));

            var tpl = await db.Templates.FirstAsync();
            var ledgerPdf = await expSvc.ExportTemplateLedgerPdfAsync(tpl.Id);
            Assert.NotNull(ledgerPdf);
            Assert.Equal("%PDF-", Encoding.ASCII.GetString(ledgerPdf!.Value.Content[..5]));

            var bi = ToJson(await biSvc.GetBiReportAsync());
            Assert.True(bi.TryGetProperty("slaByCategory", out _));
            Assert.True(bi.TryGetProperty("slaByWorkflow", out _));
            Assert.True(bi.TryGetProperty("rejectionPareto", out _));
            Assert.True(bi.TryGetProperty("bc26Reconciliation", out _));
        }
    }
}
