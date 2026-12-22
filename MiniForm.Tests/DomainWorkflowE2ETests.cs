using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using Xunit;

namespace MiniForm.Tests;

public sealed class DomainWorkflowE2ETests : IClassFixture<FormPlatformWebFactory>
{
    private readonly FormPlatformWebFactory _factory;

    public DomainWorkflowE2ETests(FormPlatformWebFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Guest_IsBlockedWith401_OnAllAdminAndProtectedRoutes()
    {
        using var guestClient = _factory.CreateClient();

        (HttpMethod Method, string Path, object? Body)[] protectedEndpoints =
        [
            (HttpMethod.Get, "/api/whoami", null),
            (HttpMethod.Get, "/api/forms", null),
            (HttpMethod.Get, "/api/forms/dashboard", null),
            (HttpMethod.Post, "/api/forms", new { code = "ANON-1", title = "Blocked" }),
            (HttpMethod.Get, "/api/submissions", null),
            (HttpMethod.Post, "/api/submissions/1/act", new { action = "Approve", note = "Blocked" }),
            (HttpMethod.Get, "/api/v1/masters/categories", null),
            (HttpMethod.Get, "/api/v1/masters/org-units", null),
            (HttpMethod.Get, "/api/v1/reports/bi", null),
            (HttpMethod.Get, "/api/v1/export/forms.xlsx", null),
            (HttpMethod.Get, "/api/v1/export/bi.pdf", null)
        ];

        foreach (var (method, path, body) in protectedEndpoints)
        {
            using var req = new HttpRequestMessage(method, path);
            if (body is not null)
            {
                req.Content = JsonContent.Create(body);
            }
            var resp = await guestClient.SendAsync(req);
            Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
        }
    }

    [Fact]
    public async Task FormLifecycle_CreatePublishSubmitValidateApprove_AndExportXlsxPdf_EndToEnd()
    {
        using var guestClient = _factory.CreateClient();
        // Nhân viên thường không thấy khóa API và không chuyển/tạo được tổ chức
        using var staffClient = _factory.CreateRoleClient("Hành chính");
        var staffOrgs = await staffClient.GetStringAsync("/api/orgs");
        Assert.DoesNotContain("apiKey", staffOrgs);
        var orgId = JsonDocument.Parse(staffOrgs).RootElement.GetProperty("items")[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Forbidden, (await staffClient.PostAsync($"/api/orgs/{orgId}/switch", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staffClient.PostAsJsonAsync("/api/orgs/register", new { name = "X" })).StatusCode);
        using var tenantAdmin = _factory.CreateRoleClient("Admin");
        Assert.Equal(HttpStatusCode.OK, (await tenantAdmin.PostAsync($"/api/orgs/{orgId}/switch", null)).StatusCode);

        using var adminClient = _factory.CreateRoleClient("SystemTenantAdmin", "Quản lý duyệt");

        // 1. Form Schema Creation (with conditional RequiredWhen, Min/Max & cross-field rule)
        var formCode = $"FORM-E2E-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
        var createResp = await adminClient.PostAsJsonAsync("/api/forms", new
        {
            code = formCode,
            title = "Phiếu Đề nghị Mua sắm Thiết bị E2E",
            description = "Kiểm thử vòng đời biểu mẫu động đầu-cuối",
            category = "Tài chính",
            requireAuthSubmit = false,
            requirePiiConsent = true,
            fields = new object[]
            {
                new
                {
                    name = "department",
                    label = "Phòng ban",
                    type = "select",
                    required = true,
                    options = new[] { "Kỹ thuật", "Vận hành", "Kinh doanh" }
                },
                new
                {
                    name = "budgetLimit",
                    label = "Hạn mức được duyệt",
                    type = "currency",
                    required = true,
                    min = 100000,
                    max = 100000000
                },
                new
                {
                    name = "amount",
                    label = "Số tiền đề nghị",
                    type = "currency",
                    required = true,
                    min = 100000,
                    max = 50000000
                },
                new
                {
                    name = "invoiceNo",
                    label = "Số hóa đơn VAT",
                    type = "text",
                    required = false,
                    requiredWhen = new { field = "amount", op = "gte", value = "1000000" }
                }
            },
            validationRules = new object[]
            {
                new
                {
                    ruleName = "Không vượt hạn mức",
                    leftField = "amount",
                    op = "lte",
                    rightField = "budgetLimit",
                    errorMessage = "Số tiền đề nghị không được vượt hạn mức được duyệt."
                }
            }
        });
        Assert.Equal(HttpStatusCode.OK, createResp.StatusCode);
        var createdForm = await createResp.Content.ReadFromJsonAsync<JsonElement>();
        var formId = createdForm.GetProperty("id").GetInt64();
        var slug = createdForm.GetProperty("publicSlug").GetString()!;
        Assert.Equal("Draft", createdForm.GetProperty("status").GetString());
        Assert.Equal(1, createdForm.GetProperty("version").GetInt32());

        // Unpublished form must NOT be accessible publicly
        var prePubResp = await guestClient.GetAsync($"/api/public/forms/{slug}");
        Assert.Equal(HttpStatusCode.NotFound, prePubResp.StatusCode);

        // 2. Publish form
        var publishResp = await adminClient.PostAsync($"/api/forms/{formId}/publish", null);
        Assert.Equal(HttpStatusCode.OK, publishResp.StatusCode);
        var published = await publishResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Published", published.GetProperty("status").GetString());

        // Public schema read succeeds after publish
        var pubSchemaResp = await guestClient.GetAsync($"/api/public/forms/{slug}");
        Assert.Equal(HttpStatusCode.OK, pubSchemaResp.StatusCode);
        var pubSchema = await pubSchemaResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(4, pubSchema.GetProperty("fields").GetArrayLength());

        // 3. Response Validation checks (missing consent, conditional required, cross-field rule, max bound)
        var missingConsent = await guestClient.PostAsJsonAsync($"/api/public/forms/{slug}/submit", new
        {
            submitterName = "Nguyễn Văn An",
            submitterEmail = "an.nv@vinacore.vn",
            consentAccepted = false,
            data = new { department = "Kỹ thuật", budgetLimit = 5000000, amount = 500000 }
        });
        Assert.Equal(HttpStatusCode.BadRequest, missingConsent.StatusCode);

        var missingConditionalInvoice = await guestClient.PostAsJsonAsync($"/api/public/forms/{slug}/submit", new
        {
            submitterName = "Nguyễn Văn An",
            submitterEmail = "an.nv@vinacore.vn",
            consentAccepted = true,
            data = new { department = "Kỹ thuật", budgetLimit = 5000000, amount = 2500000 }
        });
        Assert.Equal(HttpStatusCode.BadRequest, missingConditionalInvoice.StatusCode);

        var crossRuleViolation = await guestClient.PostAsJsonAsync($"/api/public/forms/{slug}/submit", new
        {
            submitterName = "Nguyễn Văn An",
            submitterEmail = "an.nv@vinacore.vn",
            consentAccepted = true,
            data = new { department = "Kỹ thuật", budgetLimit = 2000000, amount = 3500000, invoiceNo = "VAT-001" }
        });
        Assert.Equal(HttpStatusCode.BadRequest, crossRuleViolation.StatusCode);

        var maxBoundViolation = await guestClient.PostAsJsonAsync($"/api/public/forms/{slug}/submit", new
        {
            submitterName = "Nguyễn Văn An",
            submitterEmail = "an.nv@vinacore.vn",
            consentAccepted = true,
            data = new { department = "Kỹ thuật", budgetLimit = 90000000, amount = 60000000, invoiceNo = "VAT-002" }
        });
        Assert.Equal(HttpStatusCode.BadRequest, maxBoundViolation.StatusCode);

        // 4. Valid Public Submission
        var validPublicSubmit = await guestClient.PostAsJsonAsync($"/api/public/forms/{slug}/submit", new
        {
            submitterName = "Nguyễn Văn An",
            submitterEmail = "an.nv@vinacore.vn",
            consentAccepted = true,
            data = new
            {
                department = "Kỹ thuật",
                budgetLimit = 10000000,
                amount = 4500000,
                invoiceNo = "VAT-E2E-001"
            }
        });
        Assert.Equal(HttpStatusCode.OK, validPublicSubmit.StatusCode);
        var pubSub = await validPublicSubmit.Content.ReadFromJsonAsync<JsonElement>();
        var subId = pubSub.GetProperty("id").GetInt64();
        var subCode = pubSub.GetProperty("submissionCode").GetString()!;
        var trackingToken = pubSub.GetProperty("trackingToken").GetString()!;
        Assert.StartsWith("SUB-", subCode);

        // 5. Authenticated Submission + Review/Approve Flow
        var authedSubmitResp = await adminClient.PostAsJsonAsync($"/api/public/forms/{slug}/submit", new
        {
            submitterName = "Trần Thu Hà",
            submitterEmail = "ha.tt@vinacore.vn",
            consentAccepted = true,
            data = new
            {
                department = "Vận hành",
                budgetLimit = 8000000,
                amount = 2000000,
                invoiceNo = "VAT-E2E-002"
            }
        });
        Assert.Equal(HttpStatusCode.OK, authedSubmitResp.StatusCode);
        var authedSub = await authedSubmitResp.Content.ReadFromJsonAsync<JsonElement>();
        var authedSubId = authedSub.GetProperty("id").GetInt64();

        // Approve public submission via authenticated endpoint (loop until Approved if multi-step)
        for (int step = 0; step < 3; step++)
        {
            var detailCheck = await adminClient.GetFromJsonAsync<JsonElement>($"/api/submissions/{subId}");
            var curStatus = detailCheck.GetProperty("status").GetString();
            if (curStatus == "Approved") break;

            var actResp = await adminClient.PostAsJsonAsync($"/api/submissions/{subId}/act", new
            {
                action = "Approve",
                note = $"Phê duyệt E2E bước {step + 1}"
            });
            Assert.Equal(HttpStatusCode.OK, actResp.StatusCode);
        }

        // Verify public tracking requires valid trackingToken and reflects Approved state
        var trackNoTokenResp = await guestClient.GetAsync($"/api/public/submissions/track/{subCode}");
        Assert.Equal(HttpStatusCode.Forbidden, trackNoTokenResp.StatusCode);

        var trackResp = await guestClient.GetAsync($"/api/public/submissions/track/{subCode}?trackingToken={Uri.EscapeDataString(trackingToken)}");
        Assert.Equal(HttpStatusCode.OK, trackResp.StatusCode);
        var tracked = await trackResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Approved", tracked.GetProperty("status").GetString());

        // List submissions filtered by formId includes both submissions
        var listSubsResp = await adminClient.GetFromJsonAsync<JsonElement>($"/api/submissions?formId={formId}&page=1&pageSize=15");
        Assert.True(listSubsResp.GetProperty("totalCount").GetInt32() >= 2);
        var subItems = listSubsResp.GetProperty("items").EnumerateArray().ToList();
        Assert.Contains(subItems, s => s.GetProperty("id").GetInt64() == subId);
        Assert.Contains(subItems, s => s.GetProperty("id").GetInt64() == authedSubId);

        // 6. Export .xlsx, .pdf, and .csv
        var formsXlsxResp = await adminClient.GetAsync("/api/v1/export/forms.xlsx");
        Assert.Equal(HttpStatusCode.OK, formsXlsxResp.StatusCode);
        var xlsxBytes = await formsXlsxResp.Content.ReadAsByteArrayAsync();
        Assert.Equal((byte)'P', xlsxBytes[0]);
        Assert.Equal((byte)'K', xlsxBytes[1]);
        using (var ms = new MemoryStream(xlsxBytes))
        using (var wb = new XLWorkbook(ms))
        {
            Assert.True(wb.Worksheets.Count >= 2);
        }

        var tableXlsxResp = await adminClient.PostAsJsonAsync("/api/v1/export/table.xlsx", new
        {
            title = "Xuất Bảng E2E MiniForm",
            sheetName = "E2E",
            columns = new[] { "Mã hồ sơ", "Trạng thái" },
            rows = new[] { new[] { subCode, "Approved" } }
        });
        Assert.Equal(HttpStatusCode.OK, tableXlsxResp.StatusCode);
        var tblXlsxBytes = await tableXlsxResp.Content.ReadAsByteArrayAsync();
        Assert.Equal((byte)'P', tblXlsxBytes[0]);
        Assert.Equal((byte)'K', tblXlsxBytes[1]);

        var formSummaryPdfResp = await adminClient.GetAsync($"/api/v1/export/forms/{formId}/summary.pdf");
        Assert.Equal(HttpStatusCode.OK, formSummaryPdfResp.StatusCode);
        var formPdfBytes = await formSummaryPdfResp.Content.ReadAsByteArrayAsync();
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(formPdfBytes, 0, 5));

        var subPdfResp = await adminClient.GetAsync($"/api/v1/export/submissions/{subId}/form.pdf");
        Assert.Equal(HttpStatusCode.OK, subPdfResp.StatusCode);
        var subPdfBytes = await subPdfResp.Content.ReadAsByteArrayAsync();
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(subPdfBytes, 0, 5));

        var biPdfResp = await adminClient.GetAsync("/api/v1/export/bi.pdf");
        Assert.Equal(HttpStatusCode.OK, biPdfResp.StatusCode);
        var biPdfBytes = await biPdfResp.Content.ReadAsByteArrayAsync();
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(biPdfBytes, 0, 5));

        var csvResp = await adminClient.GetAsync($"/api/forms/{formId}/export-csv");
        Assert.Equal(HttpStatusCode.OK, csvResp.StatusCode);
        var csvText = await csvResp.Content.ReadAsStringAsync();
        Assert.Contains(subCode, csvText);
    }
}
