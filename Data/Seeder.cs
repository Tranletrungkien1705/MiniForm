using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MiniForm.Models;

namespace MiniForm.Data;

public static class Seeder
{
    // Dữ liệu mẫu (demo) chỉ nạp khi KHÔNG chạy Production. Email lấy từ biến môi trường, không viết cứng.
    private static bool IsProduction =>
        string.Equals(Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT"), "Production", StringComparison.OrdinalIgnoreCase);
    private static readonly string SeedAdminEmail =
        Environment.GetEnvironmentVariable("SEED_ADMIN_EMAIL") ?? "demo.admin@example.invalid";
    private static readonly string SeedApproverEmail =
        Environment.GetEnvironmentVariable("SEED_APPROVER_EMAIL") ?? "demo.approver@example.invalid";

    private static WebhookEndpoint WebhookSeed(Guid orgId, string code, string app, string urlEnv, string events) => new()
    {
        OrgId = orgId, EndpointCode = code, TargetApp = app, SubscribedEvents = events,
        TargetUrl = Environment.GetEnvironmentVariable(urlEnv) ?? "",
        SuccessRatePct = 0m, LastTriggeredAt = null, IsActive = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(urlEnv))
    };

    public static async Task SeedAsync(AppDbContext db)
    {
        // Hai tiến trình khởi động cùng lúc (rolling deploy) phải lần lượt tạo bảng và nạp dữ liệu
        await using var startupLock = await VinaCore.Core.Data.VinaSafeMigrator.LockStartupAsync(Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.GetConnectionString(db.Database) ?? "", "miniform");
        await db.Database.EnsureCreatedAsync();
        await VinaCore.Data.VinaEfSchemaHealer.EnsureSchemaAsync(db);
        await MigrateSchemaAsync(db);

        var orgId = TenantContext.DefaultOrgId;
        var defaultOrg = await db.Orgs.FirstOrDefaultAsync(o => o.Id == orgId);
        if (defaultOrg == null)
        {
            defaultOrg = new Org
            {
                Id = orgId,
                OrgCode = "VINACORE",
                Name = "VinaCore Issuer",
                TaxCode = "0108889991",
                ApiKey = "demo-form",
                PlanTier = "Enterprise",
                MonthlySubQuota = 25000,
                IsActive = true
            };
            db.Orgs.Add(defaultOrg);
            await db.SaveChangesAsync();
        }

        // Secondary org for multi-org management visibility
        var htcOrgId = new Guid("22222222-2222-2222-2222-222222222222");
        if (!await db.Orgs.AnyAsync(o => o.Id == htcOrgId))
        {
            db.Orgs.Add(new Org
            {
                Id = htcOrgId,
                OrgCode = "HTCNET",
                Name = "Hệ thống Đại lý Ô tô Miền Bắc",
                TaxCode = "0106667788",
                ApiKey = "htc-dealer-form",
                PlanTier = "Business",
                MonthlySubQuota = 10000,
                IsActive = true
            });
            await db.SaveChangesAsync();
        }

        // 0. Master Data: FormCategories
        var catDefs = new (string Code, string Name, string Color, int Sla, int Retention, int Sort)[]
        {
            ("CAT-HR", "Nhân sự", "#4f46e5", 24, 1825, 1),
            ("CAT-FIN", "Tài chính", "#059669", 12, 3650, 2),
            ("CAT-CSKH", "CSKH", "#0284c7", 8, 1095, 3),
            ("CAT-SALES", "Bán hàng", "#d97706", 24, 1825, 4),
            ("CAT-WARRANTY", "Bảo hành", "#dc2626", 16, 1825, 5),
            ("CAT-IMPORT", "Thu mua & XNK", "#7c3aed", 24, 3650, 6),
            ("CAT-MKT", "Marketing", "#db2777", 48, 730, 7),
            ("CAT-B2B", "B2B", "#0f766e", 24, 3650, 8),
            ("CAT-WMS", "Kho vận", "#ea580c", 12, 1825, 9)
        };
        var existingCats = await db.FormCategories.Where(c => c.OrgId == orgId).ToListAsync();
        var catByName = existingCats.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
        bool addedCat = false;
        foreach (var c in catDefs)
        {
            if (!catByName.ContainsKey(c.Name))
            {
                var entity = new FormCategory
                {
                    OrgId = orgId, Code = c.Code, Name = c.Name, ColorHex = c.Color,
                    DefaultSlaHours = c.Sla, RetentionDays = c.Retention, SortOrder = c.Sort, IsActive = true
                };
                db.FormCategories.Add(entity);
                catByName[c.Name] = entity;
                addedCat = true;
            }
        }
        if (addedCat) await db.SaveChangesAsync();

        // 0b. Master Data: OrgUnits (Phòng ban & Nhóm duyệt)
        var unitDefs = new (string Code, string Name, string Type, string CostCenter, string Manager, decimal Budget)[]
        {
            ("UNIT-HQ", "Trụ sở Chính VinaCore", "Company", "CC-HQ-00", SeedAdminEmail, 500_000_000m),
            ("UNIT-FIN", "Phòng Tài chính & Kế toán", "Department", "CC-FIN-01", "ketoan@vinacore.vn", 250_000_000m),
            ("UNIT-SALES-N", "Khối Kinh doanh Miền Bắc", "Branch", "CC-SAL-HN", "sales@minisso.dev", 180_000_000m),
            ("UNIT-SALES-S", "Khối Kinh doanh Miền Nam", "Branch", "CC-SAL-HCM", SeedApproverEmail, 220_000_000m),
            ("UNIT-WMS-LB", "Trung tâm Kho vận Long Biên", "Warehouse", "CC-WMS-LB", "thao.np@vinacore.vn", 120_000_000m),
            ("UNIT-CSKH", "Trung tâm Chăm sóc Khách hàng", "ApproverGroup", "CC-CSKH-01", "cskh@vinacore.vn", 60_000_000m),
            ("UNIT-HR", "Phòng Nhân sự & Hành chính", "Department", "CC-HR-01", "hr@vinacore.vn", 80_000_000m),
            ("UNIT-SHOW-DD", "Showroom Hyundai Đông Đô", "Showroom", "CC-SR-DD", "sales@minisso.dev", 150_000_000m)
        };
        var existingUnits = await db.OrgUnits.Where(u => u.OrgId == orgId).ToListAsync();
        var unitByCode = existingUnits.ToDictionary(u => u.UnitCode, StringComparer.OrdinalIgnoreCase);
        bool addedUnit = false;
        foreach (var u in unitDefs)
        {
            if (!unitByCode.ContainsKey(u.Code))
            {
                var entity = new OrgUnit
                {
                    OrgId = orgId, UnitCode = u.Code, UnitName = u.Name, UnitType = u.Type,
                    CostCenterCode = u.CostCenter, ManagerEmail = u.Manager, MonthlyBudgetLimitVnd = u.Budget, IsActive = true
                };
                db.OrgUnits.Add(entity);
                unitByCode[u.Code] = entity;
                addedUnit = true;
            }
        }
        if (addedUnit) await db.SaveChangesAsync();

        // 0c. Master Data: SLA Policies
        var slaDefs = new (string Code, string Name, string Priority, int Resp, int Approval, string EscalateTo)[]
        {
            ("SLA-CRIT-4H", "SLA Khẩn cấp CSAT/Bảo hành (4 giờ)", "Critical", 1, 4, "SystemTenantAdmin"),
            ("SLA-FIN-12H", "SLA Tài chính & Chiết khấu (12 giờ)", "High", 2, 12, "FinanceController"),
            ("SLA-STD-24H", "SLA Tiêu chuẩn Vận hành (24 giờ)", "Normal", 4, 24, "ProcessOwner"),
            ("SLA-B2B-48H", "SLA Hợp đồng & Báo giá B2B (48 giờ)", "Low", 8, 48, "SystemTenantAdmin")
        };
        var existingSla = await db.SlaPolicies.Where(s => s.OrgId == orgId).ToListAsync();
        var slaByCode = existingSla.ToDictionary(s => s.PolicyCode, StringComparer.OrdinalIgnoreCase);
        bool addedSla = false;
        foreach (var s in slaDefs)
        {
            if (!slaByCode.ContainsKey(s.Code))
            {
                var entity = new SlaPolicy
                {
                    OrgId = orgId, PolicyCode = s.Code, Name = s.Name, Priority = s.Priority,
                    TargetResponseHours = s.Resp, TargetApprovalHours = s.Approval,
                    BusinessHoursOnly = true, WarnAtPercent = 75, EscalateAtPercent = 100,
                    EscalateToRole = s.EscalateTo, AutoActionOnBreach = "Escalate", IsActive = true
                };
                db.SlaPolicies.Add(entity);
                slaByCode[s.Code] = entity;
                addedSla = true;
            }
        }
        if (addedSla) await db.SaveChangesAsync();

        // 0d. Master Data: WorkflowDefinitions & WorkflowSteps
        var wfDefs = new (string Code, string Name, string Mode, (int No, string Name, string Type, string Target, int SlaHours)[] Steps)[]
        {
            ("WF-FIN-2LEVEL", "Phê duyệt Tài chính 2 cấp (Trưởng BP -> Kế toán/CFO)", "Sequential", new[]
            {
                (1, "Cấp 1: Trưởng bộ phận kiểm tra mục đích", "DeptManager", "sales@minisso.dev", 8),
                (2, "Cấp 2: Kế toán trưởng / CFO phê duyệt chi", "Role", "ketoan@vinacore.vn", 12)
            }),
            ("WF-DISCOUNT-2LEVEL", "Phê duyệt Chiết khấu & B2B 2 cấp (ASM -> GĐ Kinh doanh)", "Sequential", new[]
            {
                (1, "Cấp 1: Quản lý Khu vực thẩm định đơn hàng", "Role", "sales@minisso.dev", 12),
                (2, "Cấp 2: Ban Giám đốc duyệt vượt khung", "Role", SeedApproverEmail, 24)
            }),
            ("WF-CSAT-FAST", "Xử lý Khiếu nại & CSAT Khẩn 2 cấp (CSKH -> GĐ Dịch vụ)", "RuleBased", new[]
            {
                (1, "Cấp 1: Tiếp nhận & liên hệ khách hàng", "Role", "cskh@vinacore.vn", 4),
                (2, "Cấp 2: Xác nhận khắc phục hoàn tất", "Role", "care@vinacore.vn", 12)
            }),
            ("WF-OPS-1LEVEL", "Phê duyệt Vận hành & Kho vận 1 cấp", "Sequential", new[]
            {
                (1, "Cấp 1: Quản lý Vận hành xác nhận", "DeptManager", "thao.np@vinacore.vn", 24)
            })
        };
        var existingWfs = await db.WorkflowDefinitions.Where(w => w.OrgId == orgId).ToListAsync();
        var wfByCode = existingWfs.ToDictionary(w => w.Code, StringComparer.OrdinalIgnoreCase);
        bool addedWf = false;
        foreach (var w in wfDefs)
        {
            if (!wfByCode.ContainsKey(w.Code))
            {
                var entity = new WorkflowDefinition
                {
                    OrgId = orgId, Code = w.Code, Name = w.Name, RoutingMode = w.Mode,
                    AllowSelfApproval = false, ResumeFromReturnedStep = true, IsActive = true
                };
                db.WorkflowDefinitions.Add(entity);
                wfByCode[w.Code] = entity;
                addedWf = true;
            }
        }
        if (addedWf) await db.SaveChangesAsync();

        var existingWfSteps = await db.WorkflowSteps.Where(s => s.OrgId == orgId).ToListAsync();
        bool addedSteps = false;
        foreach (var w in wfDefs)
        {
            if (!wfByCode.TryGetValue(w.Code, out var wf)) continue;
            foreach (var st in w.Steps)
            {
                if (!existingWfSteps.Any(x => x.WorkflowId == wf.Id && x.StepNo == st.No))
                {
                    db.WorkflowSteps.Add(new WorkflowStep
                    {
                        OrgId = orgId, WorkflowId = wf.Id, StepNo = st.No, StepName = st.Name,
                        ApproverType = st.Type, ApproverTarget = st.Target, ApprovalMode = "AnyOne",
                        SlaHours = st.SlaHours, AllowReturnForFix = true, AllowDelegate = true
                    });
                    addedSteps = true;
                }
            }
        }
        if (addedSteps) await db.SaveChangesAsync();

        // 0e. Master Data: LookupDatasets & Items
        var lookupDefs = new (string Code, string Name, (string Code, string Label, string Extra)[] Items)[]
        {
            ("DEALER_BRANCH", "Danh sách Showroom & Đại lý", new[]
            {
                ("HTC-HN-01", "Hyundai Đông Đô - Hà Nội", "Miền Bắc"),
                ("HTC-HN-02", "Hyundai Giải Phóng", "Miền Bắc"),
                ("HTC-HCM-03", "Hyundai Trường Chinh - TP.HCM", "Miền Nam"),
                ("HTC-DN-02", "Hyundai Đà Nẵng", "Miền Trung")
            }),
            ("WAREHOUSE_HUB", "Danh sách Kho trung chuyển", new[]
            {
                ("WMS-LB", "Kho Long Biên (Hà Nội)", "Miền Bắc"),
                ("WMS-TD", "Kho Thủ Đức (TP.HCM)", "Miền Nam"),
                ("WMS-DN", "Kho Đà Nẵng", "Miền Trung"),
                ("WMS-HP", "Cảng Hải Phòng", "Miền Bắc")
            }),
            ("COST_CENTER", "Trung tâm Chi phí Ngân sách", new[]
            {
                ("CC-SAL-HN", "Kinh doanh Miền Bắc", "180000000"),
                ("CC-SAL-HCM", "Kinh doanh Miền Nam", "220000000"),
                ("CC-WMS-LB", "Vận hành Kho", "120000000"),
                ("CC-HQ-00", "Hành chính", "80000000")
            })
        };
        var existingDs = await db.LookupDatasets.Where(d => d.OrgId == orgId).ToListAsync();
        var dsByCode = existingDs.ToDictionary(d => d.Code, StringComparer.OrdinalIgnoreCase);
        bool addedDs = false;
        foreach (var ld in lookupDefs)
        {
            if (!dsByCode.ContainsKey(ld.Code))
            {
                var ds = new LookupDataset { OrgId = orgId, Code = ld.Code, Name = ld.Name, SourceType = "Static", IsActive = true };
                db.LookupDatasets.Add(ds);
                dsByCode[ld.Code] = ds;
                addedDs = true;
            }
        }
        if (addedDs) await db.SaveChangesAsync();

        var existingItems = await db.LookupItems.Where(i => i.OrgId == orgId).ToListAsync();
        bool addedItems = false;
        foreach (var ld in lookupDefs)
        {
            if (!dsByCode.TryGetValue(ld.Code, out var ds)) continue;
            int idx = 1;
            foreach (var it in ld.Items)
            {
                if (!existingItems.Any(x => x.DatasetId == ds.Id && x.ItemCode == it.Code))
                {
                    db.LookupItems.Add(new LookupItem
                    {
                        OrgId = orgId, DatasetId = ds.Id, ItemCode = it.Code, Label = it.Label,
                        ExtraValue = it.Extra, SortOrder = idx, IsActive = true
                    });
                    addedItems = true;
                }
                idx++;
            }
        }
        if (addedItems) await db.SaveChangesAsync();

        // 0f. Master Data: AuthorityMatrix, Delegations, MemberRoles, Webhooks
        if (!await db.AuthorityMatrices.AnyAsync(a => a.OrgId == orgId))
        {
            db.AuthorityMatrices.AddRange(
                new ApprovalAuthorityMatrix { OrgId = orgId, RuleCode = "AUTH-EXP-L1", ScopeType = "Expense", OrgUnitId = unitByCode.GetValueOrDefault("UNIT-FIN")?.Id, CurrencyCode = "VND", MinAmount = 0, MaxAmount = 5_000_000m, RequiredRole = "DepartmentApprover", WorkflowId = wfByCode.GetValueOrDefault("WF-OPS-1LEVEL")?.Id, RequireDualSign = false },
                new ApprovalAuthorityMatrix { OrgId = orgId, RuleCode = "AUTH-EXP-L2", ScopeType = "Expense", OrgUnitId = unitByCode.GetValueOrDefault("UNIT-FIN")?.Id, CurrencyCode = "VND", MinAmount = 5_000_001m, MaxAmount = 50_000_000m, RequiredRole = "FinanceController", WorkflowId = wfByCode.GetValueOrDefault("WF-FIN-2LEVEL")?.Id, RequireDualSign = true },
                new ApprovalAuthorityMatrix { OrgId = orgId, RuleCode = "AUTH-DISC-L2", ScopeType = "Discount", OrgUnitId = unitByCode.GetValueOrDefault("UNIT-SALES-N")?.Id, CurrencyCode = "VND", MinAmount = 0, MaxAmount = 100_000_000m, MaxDiscountPercent = 10m, RequiredRole = "SystemTenantAdmin", WorkflowId = wfByCode.GetValueOrDefault("WF-DISCOUNT-2LEVEL")?.Id, RequireDualSign = true }
            );
            await db.SaveChangesAsync();
        }

        if (!await db.ApprovalDelegations.AnyAsync(d => d.OrgId == orgId))
        {
            db.ApprovalDelegations.AddRange(
                new ApprovalDelegation { OrgId = orgId, DelegationCode = "DEL-2026-01", DelegatorEmail = SeedApproverEmail, DelegateeEmail = SeedAdminEmail, Scope = "All", MaxLimitVnd = 50_000_000m, ValidFrom = DateTime.Now.AddDays(-2), ValidTo = DateTime.Now.AddDays(5), Reason = "Công tác kiểm tra đại lý Miền Trung", Status = "Active" },
                new ApprovalDelegation { OrgId = orgId, DelegationCode = "DEL-2026-02", DelegatorEmail = "thao.np@vinacore.vn", DelegateeEmail = "sales@minisso.dev", Scope = "Category", MaxLimitVnd = 20_000_000m, ValidFrom = DateTime.Now.AddDays(3), ValidTo = DateTime.Now.AddDays(10), Reason = "Nghỉ phép định kỳ", Status = "Scheduled" }
            );
            await db.SaveChangesAsync();
        }

        if (!await db.MemberRoles.AnyAsync(m => m.OrgId == orgId))
        {
            db.MemberRoles.AddRange(
                new TenantMemberRole { OrgId = orgId, UserEmail = SeedAdminEmail, DisplayName = "Quản trị Hệ thống", OrgUnitId = unitByCode.GetValueOrDefault("UNIT-HQ")?.Id, RoleName = "SystemTenantAdmin", MaxApprovalLimitVnd = 500_000_000m },
                new TenantMemberRole { OrgId = orgId, UserEmail = "ketoan@vinacore.vn", DisplayName = "Nguyễn Thu Trang (Kế toán trưởng)", OrgUnitId = unitByCode.GetValueOrDefault("UNIT-FIN")?.Id, RoleName = "FinanceController", MaxApprovalLimitVnd = 100_000_000m },
                new TenantMemberRole { OrgId = orgId, UserEmail = "sales@minisso.dev", DisplayName = "Trần Hoàng Minh (ASM)", OrgUnitId = unitByCode.GetValueOrDefault("UNIT-SALES-N")?.Id, RoleName = "DepartmentApprover", MaxApprovalLimitVnd = 30_000_000m },
                new TenantMemberRole { OrgId = orgId, UserEmail = SeedApproverEmail, DisplayName = "Trần Minh Quân (GĐ Vùng)", OrgUnitId = unitByCode.GetValueOrDefault("UNIT-SALES-S")?.Id, RoleName = "ProcessOwner", MaxApprovalLimitVnd = 200_000_000m },
                new TenantMemberRole { OrgId = orgId, UserEmail = "cskh@vinacore.vn", DisplayName = "Lê Minh Châu (Trưởng CSKH)", OrgUnitId = unitByCode.GetValueOrDefault("UNIT-CSKH")?.Id, RoleName = "DepartmentApprover", MaxApprovalLimitVnd = 20_000_000m },
                new TenantMemberRole { OrgId = orgId, UserEmail = "thao.np@vinacore.vn", DisplayName = "Nguyễn Phương Thảo (Quản lý Kho)", OrgUnitId = unitByCode.GetValueOrDefault("UNIT-WMS-LB")?.Id, RoleName = "OperationsAgent", MaxApprovalLimitVnd = 25_000_000m }
            );
            await db.SaveChangesAsync();
        }

        if (!await db.WebhookEndpoints.AnyAsync(w => w.OrgId == orgId))
        {
            db.WebhookEndpoints.AddRange(
                // URL lấy từ cấu hình (env WEBHOOK_URL_*); SuccessRatePct/LastTriggeredAt chỉ được tính từ log gọi thật.
                WebhookSeed(orgId, "WH-QINVOICE", "QinvoiceLite", "WEBHOOK_URL_QINVOICE", "submission.approved,submission.voided"),
                WebhookSeed(orgId, "WH-MINIHTC", "MiniHTC", "WEBHOOK_URL_MINIHTC", "submission.approved"),
                WebhookSeed(orgId, "WH-DROPSHIP", "DropshipOpsVN", "WEBHOOK_URL_DROPSHIP", "submission.approved")
            );
            await db.SaveChangesAsync();
        }

        // 1. 6 dải phôi / ấn chỉ tuần tự — idempotent theo (OrgId, TemplateNo, Symbol)
        var templateDefs = new (string TemplateNo, string Symbol, string FormType, long FromNo, long ToNo, long NextNo)[]
        {
            ("01GTKT0/001", "C22TAA", "Invoice", 1, 1000, 3),
            ("02GTTT0/002", "K25TBH", "Receipt", 1, 500, 2),
            ("01GTKT0/003", "C26TAA", "Invoice", 1, 2000, 3),
            ("03XKNB0/001", "K26XNB", "DeliveryNote", 1, 800, 2),
            ("04HDGT0/001", "B26TBH", "Contract", 1, 1500, 2),
            ("05PTTH0/001", "P26TTT", "Receipt", 1, 1000, 2)
        };
        var existingTemplates = await db.Templates.Where(t => t.OrgId == orgId).ToListAsync();
        var tplByKey = existingTemplates.ToDictionary(t => t.TemplateNo + "::" + t.Symbol, StringComparer.OrdinalIgnoreCase);
        bool addedTpl = false;
        foreach (var (tno, sym, ftype, fromNo, toNo, nextNo) in templateDefs)
        {
            var key = tno + "::" + sym;
            if (!tplByKey.ContainsKey(key))
            {
                var t = new FormTemplate { OrgId = orgId, TemplateNo = tno, Symbol = sym, FormType = ftype, FromNo = fromNo, ToNo = toNo, NextNo = nextNo, LowStockThresholdPct = 15, Status = "Active" };
                db.Templates.Add(t);
                tplByKey[key] = t;
                addedTpl = true;
            }
        }
        if (addedTpl) await db.SaveChangesAsync();

        var existingIssued = (await db.Issued.Where(i => i.OrgId == orgId)
            .Select(i => i.TemplateId + "::" + i.No).ToListAsync())
            .ToHashSet(StringComparer.Ordinal);
        void AddIssuedIfMissing(string tplKey, long no, string serial, string status, string? refNo, string? cancelReason, DateTime at)
        {
            if (!tplByKey.TryGetValue(tplKey, out var tpl)) return;
            var k = tpl.Id + "::" + no;
            if (existingIssued.Contains(k)) return;
            db.Issued.Add(new IssuedForm { OrgId = orgId, TemplateId = tpl.Id, No = no, Serial = serial, Status = status, RefNo = refNo, CancelReason = cancelReason, CancelledBy = cancelReason != null ? "ketoan@vinacore.vn" : null, At = at });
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

        // 2. 8 biểu mẫu doanh nghiệp đầu tiên
        var onboardSchema = JsonSerializer.Serialize(new object[]
        {
            new { name = "fullName", label = "Họ và tên ứng viên", type = "text", required = true, placeholder = "VD: Nguyễn Minh Anh", isPii = true },
            new { name = "department", label = "Phòng ban tiếp nhận", type = "select", required = true, options = new[] { "Kinh doanh", "Kế toán", "Kho vận", "Công nghệ Thông tin", "Nhân sự" } },
            new { name = "startDate", label = "Ngày nhận việc dự kiến", type = "date", required = true },
            new { name = "laptopRequired", label = "Cần cấp máy tính làm việc", type = "checkbox", required = false },
            new { name = "note", label = "Ghi chú thêm", type = "textarea", required = false, placeholder = "Yêu cầu tài khoản, thẻ xe…", visibleWhen = new { field = "laptopRequired", op = "eq", value = "true" } }
        });
        var expenseSchema = JsonSerializer.Serialize(new object[]
        {
            new { name = "expenseTitle", label = "Nội dung chi / tạm ứng", type = "text", required = true, placeholder = "VD: Công tác phí Đà Nẵng" },
            new { name = "amount", label = "Số tiền đề nghị (VNĐ)", type = "currency", required = true, min = 50000 },
            new { name = "costCenter", label = "Trung tâm chi phí", type = "select", required = true, options = new[] { "Kinh doanh Miền Bắc", "Kinh doanh Miền Nam", "Vận hành Kho", "Hành chính" } },
            new { name = "needDate", label = "Ngày cần giải ngân", type = "date", required = true },
            new { name = "justification", label = "Diễn giải chứng từ", type = "textarea", required = false, requiredWhen = new { field = "amount", op = "gte", value = "2000000" } }
        });
        var surveySchema = JsonSerializer.Serialize(new object[]
        {
            new { name = "dealerName", label = "Tên Đại lý / Chi nhánh", type = "text", required = true },
            new { name = "score", label = "Mức độ hài lòng (1-5)", type = "number", required = true, min = 1, max = 5 },
            new { name = "feedback", label = "Ý kiến đóng góp", type = "textarea", required = false }
        });
        var testDriveSchema = JsonSerializer.Serialize(new object[]
        {
            new { name = "customerPhone", label = "Số điện thoại liên hệ", type = "text", required = true, placeholder = "09xx xxx xxx", pattern = @"^0\d{9,10}$", errorMessage = "Số điện thoại phải bắt đầu bằng 0 và gồm 10-11 chữ số", isPii = true },
            new { name = "carModel", label = "Dòng xe đăng ký lái thử", type = "select", required = true, options = new[] { "Hyundai Tucson 2026", "Hyundai SantaFe Calligraphy", "Hyundai Accent AT", "Hyundai Creta", "Hyundai IONIQ 5" } },
            new { name = "dealerBranch", label = "Showroom trải nghiệm", type = "select", required = true, options = new[] { "Hyundai Đông Đô - Hà Nội", "Hyundai Giải Phóng", "Hyundai Trường Chinh - TP.HCM", "Hyundai Đà Nẵng" } },
            new { name = "preferredDate", label = "Ngày hẹn lái thử", type = "date", required = true },
            new { name = "hasLicense", label = "Đã có GPLX hạng B1/B2 còn hiệu lực", type = "checkbox", required = true }
        });
        var csatSchema = JsonSerializer.Serialize(new object[]
        {
            new { name = "roCode", label = "Mã lệnh sửa chữa (RO)", type = "text", required = true, placeholder = "RO-2604-0001" },
            new { name = "serviceAdvisorScore", label = "Điểm Cố vấn dịch vụ (1-5)", type = "number", required = true, min = 1, max = 5 },
            new { name = "repairQualityScore", label = "Điểm chất lượng sửa chữa (1-5)", type = "number", required = true, min = 1, max = 5 },
            new { name = "onTimeDelivery", label = "Giao xe đúng hẹn", type = "checkbox", required = false },
            new { name = "comment", label = "Nhận xét của khách hàng", type = "textarea", required = false }
        });
        var warrantySchema = JsonSerializer.Serialize(new object[]
        {
            new { name = "vin", label = "Số khung (VIN)", type = "text", required = true, placeholder = "KMH...", isPii = true },
            new { name = "odoKm", label = "Số công-tơ-mét (Km)", type = "number", required = true, min = 0 },
            new { name = "issueCategory", label = "Hạng mục đề nghị bảo hành", type = "select", required = true, options = new[] { "Động cơ & Hộp số", "Hệ thống điện & Pin", "Hệ thống treo & Lái", "Điều hòa & Tiện nghi", "Thân vỏ & Sơn" } },
            new { name = "symptom", label = "Mô tả hiện tượng lỗi", type = "textarea", required = true }
        });
        var quoteB2BSchema = JsonSerializer.Serialize(new object[]
        {
            new { name = "companyName", label = "Tên doanh nghiệp / Đơn vị", type = "text", required = true },
            new { name = "taxCode", label = "Mã số thuế", type = "text", required = true, pattern = @"^\d{10}(-\d{3})?$", errorMessage = "Mã số thuế gồm 10 chữ số (hoặc 10-3)" },
            new { name = "carModel", label = "Mẫu xe dự kiến mua lô", type = "select", required = true, options = new[] { "Hyundai Solati", "Hyundai Porter H150", "Hyundai Mighty EX8", "Hyundai Accent Fleet", "Hyundai Elantra" } },
            new { name = "quantity", label = "Số lượng xe dự kiến", type = "number", required = true, min = 1 },
            new { name = "deliveryQuarter", label = "Thời điểm nhận xe dự kiến", type = "text", required = false, placeholder = "Quý 2/2026" }
        });
        var vipCardSchema = JsonSerializer.Serialize(new object[]
        {
            new { name = "plateNo", label = "Biển số xe đang sở hữu", type = "text", required = true, placeholder = "30K-123.45", isPii = true },
            new { name = "tier", label = "Hạng thẻ đề xuất", type = "select", required = true, options = new[] { "Silver Member", "Gold Member", "Platinum VIP" } },
            new { name = "homeDealer", label = "Đại lý chăm sóc chính", type = "text", required = true },
            new { name = "receiveSms", label = "Nhận nhắc lịch bảo dưỡng qua Zalo/SMS", type = "checkbox", required = false }
        });

        long? WfId(string code) => wfByCode.TryGetValue(code, out var w) ? w.Id : null;
        long? CatId(string name) => catByName.TryGetValue(name, out var c) ? c.Id : null;
        long? UnitId(string code) => unitByCode.TryGetValue(code, out var u) ? u.Id : null;

        var formDefs = new DynamicForm[]
        {
            new() { OrgId = orgId, Code = "FORM-ONBOARD", Title = "Phiếu Tiếp nhận Nhân sự Mới", Description = "Thu thập thông tin đầu vào, cấp phát trang thiết bị và tài khoản nội bộ cho nhân viên mới.", Category = "Nhân sự", CategoryId = CatId("Nhân sự"), OrgUnitId = UnitId("UNIT-HR"), DefaultWorkflowId = WfId("WF-OPS-1LEVEL"), SchemaJson = onboardSchema, Status = "Published", PublicSlug = "tiep-nhan-nhan-su", Version = 2, CreatedBy = SeedAdminEmail, CreatedAt = DateTime.Now.AddDays(-18), UpdatedAt = DateTime.Now.AddDays(-3), PublishedAt = DateTime.Now.AddDays(-3) },
            new() { OrgId = orgId, Code = "FORM-EXPENSE", Title = "Đề nghị Thanh toán & Tạm ứng", Description = "Biểu mẫu trình ký tạm ứng công tác phí, chi phí tiếp khách và mua sắm văn phòng.", Category = "Tài chính", CategoryId = CatId("Tài chính"), OrgUnitId = UnitId("UNIT-FIN"), DefaultWorkflowId = WfId("WF-FIN-2LEVEL"), SchemaJson = expenseSchema, Status = "Published", PublicSlug = "de-nghi-tam-ung", Version = 1, CreatedBy = SeedAdminEmail, CreatedAt = DateTime.Now.AddDays(-15), UpdatedAt = DateTime.Now.AddDays(-6), PublishedAt = DateTime.Now.AddDays(-6) },
            new() { OrgId = orgId, Code = "FORM-SURVEY", Title = "Khảo sát Chất lượng Dịch vụ Đại lý", Description = "Bản nháp khảo sát định kỳ quý đối với hệ thống đại lý ủy quyền.", Category = "CSKH", CategoryId = CatId("CSKH"), OrgUnitId = UnitId("UNIT-CSKH"), DefaultWorkflowId = WfId("WF-CSAT-FAST"), SchemaJson = surveySchema, Status = "Draft", PublicSlug = "khao-sat-dai-ly", Version = 1, CreatedBy = "sales@minisso.dev", CreatedAt = DateTime.Now.AddDays(-10), UpdatedAt = DateTime.Now.AddDays(-1) },
            new() { OrgId = orgId, Code = "FORM-TESTDRIVE", Title = "Đăng ký Lái thử Xe Hyundai", Description = "Biểu mẫu công khai tiếp nhận khách hàng đặt lịch lái thử xe tại showroom toàn quốc.", Category = "Bán hàng", CategoryId = CatId("Bán hàng"), OrgUnitId = UnitId("UNIT-SHOW-DD"), DefaultWorkflowId = WfId("WF-OPS-1LEVEL"), SchemaJson = testDriveSchema, Status = "Published", PublicSlug = "dang-ky-lai-thu-xe", Version = 1, CreatedBy = "sales@minisso.dev", CreatedAt = DateTime.Now.AddDays(-14), UpdatedAt = DateTime.Now.AddDays(-12), PublishedAt = DateTime.Now.AddDays(-12) },
            new() { OrgId = orgId, Code = "FORM-CSAT", Title = "Phiếu Khảo sát CSAT sau Sửa chữa", Description = "Đo lường mức độ hài lòng của khách hàng sau khi nghiệm thu và bàn giao xe xưởng dịch vụ.", Category = "CSKH", CategoryId = CatId("CSKH"), OrgUnitId = UnitId("UNIT-CSKH"), DefaultWorkflowId = WfId("WF-CSAT-FAST"), SchemaJson = csatSchema, Status = "Published", PublicSlug = "khao-sat-csat-sau-sua-chua", Version = 2, CreatedBy = SeedAdminEmail, CreatedAt = DateTime.Now.AddDays(-12), UpdatedAt = DateTime.Now.AddDays(-9), PublishedAt = DateTime.Now.AddDays(-9) },
            new() { OrgId = orgId, Code = "FORM-WARRANTY", Title = "Đề nghị Bảo hành Điện tử", Description = "Tiếp nhận yêu cầu thẩm định bảo hành phụ tùng và cụm chi tiết theo tiêu chuẩn hãng.", Category = "Bảo hành", CategoryId = CatId("Bảo hành"), OrgUnitId = UnitId("UNIT-CSKH"), DefaultWorkflowId = WfId("WF-CSAT-FAST"), SchemaJson = warrantySchema, Status = "Published", PublicSlug = "de-nghi-bao-hanh-dien-tu", Version = 1, CreatedBy = SeedAdminEmail, CreatedAt = DateTime.Now.AddDays(-11), UpdatedAt = DateTime.Now.AddDays(-8), PublishedAt = DateTime.Now.AddDays(-8) },
            new() { OrgId = orgId, Code = "FORM-QUOTE-B2B", Title = "Yêu cầu Báo giá Doanh nghiệp (B2B)", Description = "Tiếp nhận nhu cầu mua xe lô cho doanh nghiệp vận tải, taxi, cho thuê xe và cơ quan.", Category = "Bán hàng", CategoryId = CatId("Bán hàng"), OrgUnitId = UnitId("UNIT-SALES-N"), DefaultWorkflowId = WfId("WF-DISCOUNT-2LEVEL"), SchemaJson = quoteB2BSchema, Status = "Published", PublicSlug = "yeu-cau-bao-gia-doanh-nghiep", Version = 1, CreatedBy = "sales@minisso.dev", CreatedAt = DateTime.Now.AddDays(-9), UpdatedAt = DateTime.Now.AddDays(-7), PublishedAt = DateTime.Now.AddDays(-7) },
            new() { OrgId = orgId, Code = "FORM-VIP-CARD", Title = "Đăng ký Thẻ Hội viên Thân thiết", Description = "Đăng ký tích điểm bảo dưỡng, ưu đãi phụ tùng và cứu hộ 24/7 cho chủ xe.", Category = "CSKH", CategoryId = CatId("CSKH"), OrgUnitId = UnitId("UNIT-CSKH"), DefaultWorkflowId = WfId("WF-OPS-1LEVEL"), SchemaJson = vipCardSchema, Status = "Published", PublicSlug = "dang-ky-the-hoi-vien", Version = 1, CreatedBy = SeedAdminEmail, CreatedAt = DateTime.Now.AddDays(-6), UpdatedAt = DateTime.Now.AddDays(-4), PublishedAt = DateTime.Now.AddDays(-4) }
        };
        var existingForms = await db.DynamicForms.Where(f => f.OrgId == orgId).ToListAsync();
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
            else
            {
                var ex = formByCode[fd.Code];
                if (ex.CategoryId == null) ex.CategoryId = fd.CategoryId;
                if (ex.OrgUnitId == null) ex.OrgUnitId = fd.OrgUnitId;
                if (ex.DefaultWorkflowId == null) ex.DefaultWorkflowId = fd.DefaultWorkflowId;
            }
        }
        if (addedForms) await db.SaveChangesAsync();

        // 3. 20 hồ sơ nộp ban đầu
        var existingSubCodes = (await db.FormSubmissions.Where(s => s.OrgId == orgId)
            .Select(s => s.SubmissionCode).ToListAsync())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        void AddSub(string formCode, string subCode, string name, string email, object dataObj, string status, string? reviewer, string? reviewNote, int hoursAgo, int? reviewedHoursAgo = null, decimal? amountVnd = null, int stepNo = 1, int totalSteps = 1)
        {
            if (existingSubCodes.Contains(subCode)) return;
            if (!formByCode.TryGetValue(formCode, out var form)) return;
            var json = JsonSerializer.Serialize(dataObj);
            var subAt = DateTime.Now.AddHours(-hoursAgo);
            db.FormSubmissions.Add(new FormSubmission
            {
                OrgId = orgId,
                FormId = form.Id,
                OrgUnitId = form.OrgUnitId,
                WorkflowId = form.DefaultWorkflowId,
                SubmissionCode = subCode,
                SubmitterName = name,
                SubmitterEmail = email,
                DataJson = json,
                Status = status,
                CurrentStepNo = stepNo,
                TotalSteps = totalSteps,
                Priority = amountVnd >= 20_000_000m ? "High" : "Normal",
                DueAt = subAt.AddHours(24),
                FirstActionAt = reviewedHoursAgo.HasValue ? DateTime.Now.AddHours(-reviewedHoursAgo.Value) : null,
                FinalDecisionAt = status is "Approved" or "Rejected" && reviewedHoursAgo.HasValue ? DateTime.Now.AddHours(-reviewedHoursAgo.Value) : null,
                NormalizedAmountVnd = amountVnd,
                CurrencyCode = "VND",
                PayloadSha256 = Sha256Hex(json),
                ConsentedAt = subAt,
                ConsentVersion = "PDPD-2026.1",
                Reviewer = reviewer,
                ReviewNote = reviewNote,
                SubmittedAt = subAt,
                ReviewedAt = reviewedHoursAgo.HasValue ? DateTime.Now.AddHours(-reviewedHoursAgo.Value) : null
            });
            existingSubCodes.Add(subCode);
        }

        AddSub("FORM-ONBOARD", "SUB-2026-0001", "Trần Hoàng Long", "long.th@vinacore.vn",
            new { fullName = "Trần Hoàng Long", department = "Công nghệ Thông tin", startDate = DateTime.Today.AddDays(5).ToString("yyyy-MM-dd"), laptopRequired = true, note = "Cần quyền Git & VPN" },
            "Pending", null, null, 3);
        AddSub("FORM-ONBOARD", "SUB-2026-0002", "Nguyễn Ngọc Bích", "bich.nn@vinacore.vn",
            new { fullName = "Nguyễn Ngọc Bích", department = "Kinh doanh", startDate = DateTime.Today.AddDays(-2).ToString("yyyy-MM-dd"), laptopRequired = false, note = "Đã có máy cá nhân" },
            "Approved", SeedAdminEmail, "Đã bàn giao thẻ nhân viên và email", 96, 72);
        AddSub("FORM-EXPENSE", "SUB-2026-0003", "Lê Minh Tuấn", "tuan.lm@vinacore.vn",
            new { expenseTitle = "Công tác phí triển khai hệ thống Đà Nẵng", amount = 8500000, costCenter = "Kinh doanh Miền Bắc", needDate = DateTime.Today.AddDays(2).ToString("yyyy-MM-dd"), justification = "Vé máy bay + khách sạn 3 đêm" },
            "Level1Review", null, null, 2, null, 8_500_000m, 1, 2);
        AddSub("FORM-EXPENSE", "SUB-2026-0004", "Phạm Văn Hải", "hai.pv@vinacore.vn",
            new { expenseTitle = "Mua sắm thiết bị test không có hóa đơn GTGT", amount = 4200000, costCenter = "Vận hành Kho", needDate = DateTime.Today.ToString("yyyy-MM-dd"), justification = "Chờ bổ sung hóa đơn đỏ" },
            "ReturnedForRevision", "ketoan@vinacore.vn", "Thiếu hóa đơn GTGT hợp lệ — vui lòng bổ sung PDF hóa đơn điện tử", 48, 24, 4_200_000m, 2, 2);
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
            "Approved", SeedAdminEmail, "Đã ghi nhận điểm CSAT 5/5 vào KPI xưởng", 42, 40);
        AddSub("FORM-CSAT", "SUB-2026-0010", "Bùi Minh Hằng", "hang.bm@gmail.com",
            new { roCode = "RO-2604-0118", serviceAdvisorScore = 4, repairQualityScore = 5, onTimeDelivery = true, comment = "Phụ tùng thay thế đúng hẹn." },
            "Approved", SeedAdminEmail, "Đã chuyển phản hồi cho bộ phận CSKH", 30, 28);
        AddSub("FORM-CSAT", "SUB-2026-0011", "Phạm Gia Khánh", "khanh.pg@gmail.com",
            new { roCode = "RO-2604-0129", serviceAdvisorScore = 3, repairQualityScore = 4, onTimeDelivery = false, comment = "Chờ giao xe hơi lâu hơn 30 phút so với dự kiến." },
            "Pending", null, null, 4);
        AddSub("FORM-WARRANTY", "SUB-2026-0012", "Nguyễn Văn Sơn", "son.nv@dongdo-auto.vn",
            new { vin = "KMHJB81DBPU102938", odoKm = 28500, issueCategory = "Hệ thống treo & Lái", symptom = "Tiếng kêu lạch cạch thước lái khi đánh lái chậm" },
            "Approved", SeedAdminEmail, "Đủ điều kiện bảo hành 5 năm/100.000km, duyệt thay cụm thước lái", 84, 72);
        AddSub("FORM-WARRANTY", "SUB-2026-0013", "Lê Thị Thu Hà", "ha.ltt@giaiphong-auto.vn",
            new { vin = "KMHS381EDPU204511", odoKm = 46200, issueCategory = "Hệ thống điện & Pin", symptom = "Màn hình trung tâm mất kết nối Apple CarPlay ngắt quãng" },
            "Level2Review", "cskh@vinacore.vn", "Cấp 1 đã kiểm tra log lỗi, chuyển Cấp 2 duyệt thay màn hình", 18, 6, null, 2, 2);
        AddSub("FORM-WARRANTY", "SUB-2026-0014", "Đặng Xuân Trường", "truong.dx@truongchinh-auto.vn",
            new { vin = "KMHCN41CPJU883120", odoKm = 112000, issueCategory = "Động cơ & Hộp số", symptom = "Đề nghị thay bộ ly hợp do mòn tự nhiên" },
            "Rejected", SeedAdminEmail, "Xe đã vượt mốc 100.000km và chi tiết hao mòn tự nhiên không thuộc phạm vi bảo hành", 52, 44);
        AddSub("FORM-QUOTE-B2B", "SUB-2026-0015", "Công ty CP Vận tải Sao Việt", "muasam@saoviet-trans.vn",
            new { companyName = "Công ty CP Vận tải Sao Việt", taxCode = "0105678912", carModel = "Hyundai Solati", quantity = 12, deliveryQuarter = "Quý 2/2026" },
            "Approved", "sales@minisso.dev", "Đã gửi báo giá chính sách B2B chiết khấu lô 12 xe", 66, 54);
        AddSub("FORM-QUOTE-B2B", "SUB-2026-0016", "Công ty TNHH Logistics An Phát", "procurement@anphatlog.vn",
            new { companyName = "Công ty TNHH Logistics An Phát", taxCode = "0312345678", carModel = "Hyundai Mighty EX8", quantity = 8, deliveryQuarter = "Quý 3/2026" },
            "Level1Review", null, null, 7, null, null, 1, 2);
        AddSub("FORM-QUOTE-B2B", "SUB-2026-0017", "Hợp tác xã Vận tải Miền Trung", "htx.mientrung@gmail.com",
            new { companyName = "HTX Vận tải Miền Trung", taxCode = "0400112233", carModel = "Hyundai Accent Fleet", quantity = 2, deliveryQuarter = "Tháng 5/2026" },
            "Rejected", "sales@minisso.dev", "Chính sách báo giá lô B2B áp dụng từ tối thiểu 5 xe trở lên", 40, 32);
        AddSub("FORM-VIP-CARD", "SUB-2026-0018", "Trịnh Quang Vinh", "vinh.tq@gmail.com",
            new { plateNo = "30K-686.88", tier = "Platinum VIP", homeDealer = "Hyundai Đông Đô - Hà Nội", receiveSms = true },
            "Approved", SeedAdminEmail, "Đã phát hành thẻ điện tử Platinum VIP #VIP-8868", 24, 18);
        AddSub("FORM-VIP-CARD", "SUB-2026-0019", "Mai Phương Thảo", "thao.mp@gmail.com",
            new { plateNo = "51K-345.67", tier = "Gold Member", homeDealer = "Hyundai Trường Chinh - TP.HCM", receiveSms = true },
            "Pending", null, null, 1);
        AddSub("FORM-VIP-CARD", "SUB-2026-0020", "Ngô Đức Trọng", "trong.nd@gmail.com",
            new { plateNo = "43A-222.19", tier = "Silver Member", homeDealer = "Hyundai Đà Nẵng", receiveSms = false },
            "Rejected", SeedAdminEmail, "Biển số xe chưa trùng khớp dữ liệu chủ xe trên hệ thống DMS", 20, 14);

        await db.SaveChangesAsync();

        if (!IsProduction)
            await SeedRichEnterpriseDataAsync(db, catByName, unitByCode, wfByCode);
        await EnsureFormVersionsAndWorkflowTasksAsync(db);
    }

    public static async Task SeedRichEnterpriseDataAsync(
        AppDbContext db,
        Dictionary<string, FormCategory>? catByName = null,
        Dictionary<string, OrgUnit>? unitByCode = null,
        Dictionary<string, WorkflowDefinition>? wfByCode = null)
    {
        var org = TenantContext.DefaultOrgId;
        catByName ??= (await db.FormCategories.Where(c => c.OrgId == org).ToListAsync()).ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
        unitByCode ??= (await db.OrgUnits.Where(u => u.OrgId == org).ToListAsync()).ToDictionary(u => u.UnitCode, StringComparer.OrdinalIgnoreCase);
        wfByCode ??= (await db.WorkflowDefinitions.Where(w => w.OrgId == org).ToListAsync()).ToDictionary(w => w.Code, StringComparer.OrdinalIgnoreCase);

        long? WfId(string code) => wfByCode.TryGetValue(code, out var w) ? w.Id : null;
        long? CatId(string name) => catByName.TryGetValue(name, out var c) ? c.Id : null;
        long? UnitId(string code) => unitByCode.TryGetValue(code, out var u) ? u.Id : null;

        var import1688Schema = JsonSerializer.Serialize(new object[]
        {
            new { name = "lotCode", label = "Mã lô hàng đề xuất", type = "text", required = true, placeholder = "VD: LOT-1688-2026-12" },
            new { name = "supplierShop", label = "Nhà cung cấp / Xưởng 1688", type = "text", required = true },
            new { name = "borderGate", label = "Cửa khẩu thông quan dự kiến", type = "select", required = true, options = new[] { "Cửa khẩu Hữu Nghị (Lạng Sơn)", "Cửa khẩu Tân Thanh (Lạng Sơn)", "Cửa khẩu Móng Cái (Quảng Ninh)", "Cửa khẩu Lào Cai" } },
            new { name = "totalCny", label = "Tổng giá trị hàng (CNY)", type = "number", required = true, min = 1 },
            new { name = "destWarehouse", label = "Kho nhập hàng", type = "select", required = true, options = new[] { "Kho Long Biên (Hà Nội)", "Kho Thủ Đức (TP.HCM)", "Kho Đà Nẵng" } },
            new { name = "urgent", label = "Ưu tiên thông quan nhanh phục vụ chiến dịch", type = "checkbox", required = false }
        });

        var csat2472Schema = JsonSerializer.Serialize(new object[]
        {
            new { name = "touchpoint", label = "Mốc khảo sát sau dịch vụ", type = "select", required = true, options = new[] { "24 giờ sau giao xe/đơn", "72 giờ sau sửa chữa/lắp đặt" } },
            new { name = "ticketNo", label = "Mã đơn / Lệnh sửa chữa", type = "text", required = true },
            new { name = "npsScore", label = "Điểm hài lòng chung (1-10)", type = "number", required = true, min = 1, max = 10 },
            new { name = "recommend", label = "Sẵn sàng giới thiệu cho người quen", type = "checkbox", required = false },
            new { name = "issueNote", label = "Điểm cần cải thiện", type = "textarea", required = false, requiredWhen = new { field = "npsScore", op = "lte", value = "6" } }
        });

        var kocRegSchema = JsonSerializer.Serialize(new object[]
        {
            new { name = "channelName", label = "Tên kênh TikTok / YouTube / Facebook", type = "text", required = true },
            new { name = "platform", label = "Nền tảng chính", type = "select", required = true, options = new[] { "TikTok Shop", "Shopee Video", "Facebook Reels", "YouTube Shorts" } },
            new { name = "followers", label = "Số lượng người theo dõi (Followers)", type = "number", required = true, min = 0 },
            new { name = "phone", label = "Số điện thoại Zalo liên hệ", type = "text", required = true, isPii = true },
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
            new { name = "discountPercent", label = "Tỷ lệ chiết khấu đề xuất (%)", type = "number", required = true, min = 0, max = 25 },
            new { name = "discountAmount", label = "Giá trị chiết khấu quy đổi (VNĐ)", type = "currency", required = true, min = 0 },
            new { name = "justification", label = "Lý do áp dụng ngoài khung chuẩn", type = "textarea", required = true }
        });

        var b2bAcceptSchema = JsonSerializer.Serialize(new object[]
        {
            new { name = "contractNo", label = "Số hợp đồng B2B", type = "text", required = true },
            new { name = "partnerName", label = "Tên doanh nghiệp nghiệm thu", type = "text", required = true },
            new { name = "deliveredQty", label = "Số lượng đã bàn giao đủ", type = "number", required = true, min = 1 },
            new { name = "handoverDate", label = "Ngày ký biên bản nghiệm thu", type = "date", required = true },
            new { name = "invoiceIssued", label = "Đã xuất hóa đơn VAT QinvoiceLite kèm theo", type = "checkbox", required = false }
        });

        var codVietQrSchema = JsonSerializer.Serialize(new object[]
        {
            new { name = "orderCode", label = "Mã đơn hàng COD ban đầu", type = "text", required = true },
            new { name = "vietQrTransId", label = "Mã giao dịch VietQR đối soát", type = "text", required = true },
            new { name = "paidAmount", label = "Số tiền thực nhận (VNĐ)", type = "currency", required = true, min = 1000 },
            new { name = "voucherApplied", label = "Áp dụng mã giảm 15K đổi COD sang VietQR", type = "checkbox", required = false }
        });

        var wmsTransferSchema = JsonSerializer.Serialize(new object[]
        {
            new { name = "fromHub", label = "Kho xuất điều chuyển", type = "select", required = true, options = new[] { "Kho Long Biên (HN)", "Cảng Hải Phòng", "Kho Thủ Đức (HCM)", "Cảng Cát Lái" } },
            new { name = "toHub", label = "Kho nhận hàng", type = "select", required = true, options = new[] { "Kho Đà Nẵng", "Kho Thủ Đức (HCM)", "Kho Long Biên (HN)", "Kho Cần Thơ" } },
            new { name = "skuCount", label = "Số mã SKU / Kiện hàng", type = "number", required = true, min = 1 },
            new { name = "etaDate", label = "Ngày dự kiến nhập kho đích", type = "date", required = true }
        });

        var richFormDefs = new DynamicForm[]
        {
            new() { OrgId = org, Code = "FORM-IMPORT-1688", Title = "Phiếu Đề xuất Nhập Lô Hàng 1688", Description = "Trình duyệt kế hoạch nhập lô hàng từ xưởng 1688 qua cửa khẩu phía Bắc về kho trung chuyển.", Category = "Thu mua & XNK", CategoryId = CatId("Thu mua & XNK"), OrgUnitId = UnitId("UNIT-WMS-LB"), DefaultWorkflowId = WfId("WF-FIN-2LEVEL"), SchemaJson = import1688Schema, Status = "Published", PublicSlug = "de-xuat-nhap-lo-1688", Version = 1, CreatedBy = "xnk@vinacore.vn", CreatedAt = DateTime.Now.AddDays(-16), UpdatedAt = DateTime.Now.AddDays(-5), PublishedAt = DateTime.Now.AddDays(-5) },
            new() { OrgId = org, Code = "FORM-CSAT-2472", Title = "Khảo sát Hài lòng sau Dịch vụ 24h/72h", Description = "Đo lường chỉ số NPS và phản hồi chất lượng sau 24h giao hàng hoặc 72h bảo dưỡng.", Category = "CSKH", CategoryId = CatId("CSKH"), OrgUnitId = UnitId("UNIT-CSKH"), DefaultWorkflowId = WfId("WF-CSAT-FAST"), SchemaJson = csat2472Schema, Status = "Published", PublicSlug = "khao-sat-hai-long-24h-72h", Version = 2, CreatedBy = "cskh@vinacore.vn", CreatedAt = DateTime.Now.AddDays(-14), UpdatedAt = DateTime.Now.AddDays(-4), PublishedAt = DateTime.Now.AddDays(-4) },
            new() { OrgId = org, Code = "FORM-KOC-REG", Title = "Đơn Đăng ký KOC/Affiliate", Description = "Tiếp nhận hồ sơ nhà sáng tạo nội dung đăng ký hợp tác livestream và gắn giỏ hàng affiliate.", Category = "Marketing", CategoryId = CatId("Marketing"), OrgUnitId = UnitId("UNIT-SALES-N"), DefaultWorkflowId = WfId("WF-OPS-1LEVEL"), SchemaJson = kocRegSchema, Status = "Published", PublicSlug = "dang-ky-koc-affiliate", Version = 1, CreatedBy = "koc@vinacore.vn", CreatedAt = DateTime.Now.AddDays(-13), UpdatedAt = DateTime.Now.AddDays(-6), PublishedAt = DateTime.Now.AddDays(-6) },
            new() { OrgId = org, Code = "FORM-RMA-RETURN", Title = "Phiếu Yêu cầu Bảo hành & Đổi trả", Description = "Tiếp nhận yêu cầu đổi trả 1-1 hoặc bảo hành phụ kiện có mã tem QR MiniStamp.", Category = "Bảo hành", CategoryId = CatId("Bảo hành"), OrgUnitId = UnitId("UNIT-CSKH"), DefaultWorkflowId = WfId("WF-CSAT-FAST"), SchemaJson = rmaSchema, Status = "Published", PublicSlug = "yeu-cau-bao-hanh-doi-tra", Version = 1, CreatedBy = "care@vinacore.vn", CreatedAt = DateTime.Now.AddDays(-12), UpdatedAt = DateTime.Now.AddDays(-3), PublishedAt = DateTime.Now.AddDays(-3) },
            new() { OrgId = org, Code = "FORM-DISCOUNT-HTC", Title = "Phiếu Duyệt Chiết khấu Bán hàng MiniHTC", Description = "Trình phê duyệt chính sách chiết khấu thương mại vượt khung chuẩn cho đại lý MiniHTC.", Category = "Bán hàng", CategoryId = CatId("Bán hàng"), OrgUnitId = UnitId("UNIT-SALES-N"), DefaultWorkflowId = WfId("WF-DISCOUNT-2LEVEL"), SchemaJson = discountHtcSchema, Status = "Published", PublicSlug = "duyet-chiet-khau-minihtc", Version = 1, CreatedBy = "sales@vinacore.vn", CreatedAt = DateTime.Now.AddDays(-10), UpdatedAt = DateTime.Now.AddDays(-2), PublishedAt = DateTime.Now.AddDays(-2) },
            new() { OrgId = org, Code = "FORM-B2B-ACCEPT", Title = "Biên bản Nghiệm thu B2B", Description = "Xác nhận bàn giao đủ số lượng, chất lượng lô hàng doanh nghiệp và kích hoạt xuất hóa đơn VAT.", Category = "B2B", CategoryId = CatId("B2B"), OrgUnitId = UnitId("UNIT-SALES-S"), DefaultWorkflowId = WfId("WF-DISCOUNT-2LEVEL"), SchemaJson = b2bAcceptSchema, Status = "Published", PublicSlug = "bien-ban-nghiem-thu-b2b", Version = 1, CreatedBy = "b2b@vinacore.vn", CreatedAt = DateTime.Now.AddDays(-8), UpdatedAt = DateTime.Now.AddDays(-2), PublishedAt = DateTime.Now.AddDays(-2) },
            new() { OrgId = org, Code = "FORM-COD-VIETQR", Title = "Phiếu Đối soát Đổi COD sang VietQR", Description = "Ghi nhận giao dịch khách hàng chuyển từ thu hộ COD sang quét VietQR hưởng voucher 15K.", Category = "Tài chính", CategoryId = CatId("Tài chính"), OrgUnitId = UnitId("UNIT-FIN"), DefaultWorkflowId = WfId("WF-FIN-2LEVEL"), SchemaJson = codVietQrSchema, Status = "Published", PublicSlug = "doi-soat-cod-vietqr", Version = 1, CreatedBy = "ketoan@vinacore.vn", CreatedAt = DateTime.Now.AddDays(-7), UpdatedAt = DateTime.Now.AddDays(-1), PublishedAt = DateTime.Now.AddDays(-1) },
            new() { OrgId = org, Code = "FORM-WMS-TRANSFER", Title = "Phiếu Điều chuyển Kho Liên vùng", Description = "Đề xuất luân chuyển tồn kho giữa Long Biên, Hải Phòng, Đà Nẵng và Thủ Đức.", Category = "Kho vận", CategoryId = CatId("Kho vận"), OrgUnitId = UnitId("UNIT-WMS-LB"), DefaultWorkflowId = WfId("WF-OPS-1LEVEL"), SchemaJson = wmsTransferSchema, Status = "Draft", PublicSlug = "dieu-chuyen-kho-lien-vung", Version = 1, CreatedBy = "wms@vinacore.vn", CreatedAt = DateTime.Now.AddDays(-5), UpdatedAt = DateTime.Now.AddDays(-1) }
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
            else
            {
                if (existing.CategoryId == null) existing.CategoryId = fd.CategoryId;
                if (existing.OrgUnitId == null) existing.OrgUnitId = fd.OrgUnitId;
                if (existing.DefaultWorkflowId == null) existing.DefaultWorkflowId = fd.DefaultWorkflowId;
            }
            formMap[fd.Code] = existing;
        }
        if (addedForms) await db.SaveChangesAsync();

        var existingSubs = (await db.FormSubmissions.IgnoreQueryFilters()
            .Where(s => s.OrgId == org)
            .Select(s => s.SubmissionCode)
            .ToListAsync())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        void AddRichSub(string formCode, string subCode, string name, string email, object dataObj, string status, string? reviewer, string? reviewNote, int hoursAgo, int? reviewedHoursAgo = null, decimal? amountVnd = null, string currency = "VND", int stepNo = 1, int totalSteps = 1)
        {
            if (existingSubs.Contains(subCode)) return;
            if (!formMap.TryGetValue(formCode, out var form)) return;
            var json = JsonSerializer.Serialize(dataObj);
            var subAt = DateTime.Now.AddHours(-hoursAgo);
            db.FormSubmissions.Add(new FormSubmission
            {
                OrgId = org,
                FormId = form.Id,
                OrgUnitId = form.OrgUnitId,
                WorkflowId = form.DefaultWorkflowId,
                SubmissionCode = subCode,
                SubmitterName = name,
                SubmitterEmail = email,
                DataJson = json,
                Status = status,
                CurrentStepNo = stepNo,
                TotalSteps = totalSteps,
                Priority = status == "Escalated" || amountVnd >= 30_000_000m ? "Critical" : "Normal",
                DueAt = status == "Escalated" ? DateTime.Now.AddHours(-6) : subAt.AddHours(24),
                FirstActionAt = reviewedHoursAgo.HasValue ? DateTime.Now.AddHours(-reviewedHoursAgo.Value) : null,
                FinalDecisionAt = status is "Approved" or "Rejected" && reviewedHoursAgo.HasValue ? DateTime.Now.AddHours(-reviewedHoursAgo.Value) : null,
                NormalizedAmountVnd = amountVnd,
                CurrencyCode = currency,
                PayloadSha256 = Sha256Hex(json),
                ConsentedAt = subAt,
                ConsentVersion = "PDPD-2026.1",
                Reviewer = reviewer,
                ReviewNote = reviewNote,
                SubmittedAt = subAt,
                ReviewedAt = reviewedHoursAgo.HasValue ? DateTime.Now.AddHours(-reviewedHoursAgo.Value) : null
            });
            existingSubs.Add(subCode);
        }

        AddRichSub("FORM-IMPORT-1688", "SUB-2026-0021", "Nguyễn Minh Tú", "tu.nm@vinacore.vn",
            new { lotCode = "LOT-1688-2026-12A", supplierShop = "Shenzhen SmartAuto Parts Co.", borderGate = "Cửa khẩu Hữu Nghị (Lạng Sơn)", totalCny = 185000, destWarehouse = "Kho Long Biên (Hà Nội)", urgent = true },
            "Level2Review", "sales@minisso.dev", "Cấp 1 đã kiểm tra giá vốn 1688, chuyển Kế toán duyệt hạn mức ngoại tệ", 16, 4, 185000m * 3550m, "CNY", 2, 2);
        AddRichSub("FORM-IMPORT-1688", "SUB-2026-0022", "Lý Thị Thanh Trúc", "truc.ltt@vinacore.vn",
            new { lotCode = "LOT-1688-2026-11C", supplierShop = "Guangzhou CarCare Factory", borderGate = "Cửa khẩu Tân Thanh (Lạng Sơn)", totalCny = 94500, destWarehouse = "Kho Thủ Đức (TP.HCM)", urgent = false },
            "Approved", SeedApproverEmail, "Đã duyệt hạn mức nhập kho tháng 12, chuyển XNK mở tờ khai", 96, 80, 94500m * 3550m, "CNY", 2, 2);
        AddRichSub("FORM-IMPORT-1688", "SUB-2026-0023", "Trần Quốc Việt", "viet.tq@vinacore.vn",
            new { lotCode = "LOT-1688-2026-11D", supplierShop = "Yiwu Lighting Accessories", borderGate = "Cửa khẩu Móng Cái (Quảng Ninh)", totalCny = 260000, destWarehouse = "Kho Long Biên (Hà Nội)", urgent = true },
            "Rejected", "thao.np@vinacore.vn", "Tồn kho mã đèn LED hiện đủ bán 60 ngày, hoãn nhập sang tháng sau", 72, 60, 260000m * 3550m, "CNY", 1, 2);

        AddRichSub("FORM-CSAT-2472", "SUB-2026-0024", "Phạm Hoàng Nam", "nam.ph@gmail.com",
            new { touchpoint = "24 giờ sau giao xe/đơn", ticketNo = "DH-2604-1012", npsScore = 10, recommend = true, issueNote = "Giao hàng nhanh, đổi sang VietQR giảm 15K rất tiện." },
            "Approved", "cskh@vinacore.vn", "Đã cộng điểm thành viên cho khách hàng", 48, 44);
        AddRichSub("FORM-CSAT-2472", "SUB-2026-0025", "Võ Thị Thu Thủy", "thuy.vt@gmail.com",
            new { touchpoint = "72 giờ sau sửa chữa/lắp đặt", ticketNo = "RO-2604-0211", npsScore = 9, recommend = true, issueNote = "KTV hướng dẫn kiểm tra áp suất lốp chu đáo." },
            "Approved", "cskh@vinacore.vn", "Đã ghi nhận KPI Xưởng MiniService", 36, 30);
        AddRichSub("FORM-CSAT-2472", "SUB-2026-0026", "Đinh Văn Hùng", "hung.dv@yahoo.com",
            new { touchpoint = "72 giờ sau sửa chữa/lắp đặt", ticketNo = "RO-2604-0225", npsScore = 5, recommend = false, issueNote = "Ốp nhựa taplo lắp chưa khít, cần hẹn kiểm tra lại." },
            "Escalated", "cskh@vinacore.vn", "NPS <= 6 quá hạn SLA 4h — tự động leo thang Giám đốc Dịch vụ", 10, 2);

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

        AddRichSub("FORM-DISCOUNT-HTC", "SUB-2026-0033", "Phạm Thu Hà", "ha.pt@vinacore.vn",
            new { dealerCode = "HTC-HN-01", orderRef = "SO-HTC-2026-441", discountPercent = 8.5, discountAmount = 42500000, justification = "Đơn hàng lô 15 xe cho doanh nghiệp vận tải hành khách" },
            "Level2Review", "sales@minisso.dev", "ASM đã xác nhận nhu cầu lô 15 xe, chuyển GĐ Kinh doanh duyệt mức 8.5%", 14, 3, 42_500_000m, "VND", 2, 2);
        AddRichSub("FORM-DISCOUNT-HTC", "SUB-2026-0034", "Nguyễn Hải Đăng", "dang.nh@vinacore.vn",
            new { dealerCode = "HTC-HCM-03", orderRef = "SO-HTC-2026-419", discountPercent = 6.0, discountAmount = 28800000, justification = "Chiết khấu ký hợp đồng nguyên tắc Quý 4 tại MiniShowroom" },
            "Approved", SeedApproverEmail, "Đồng ý duyệt chiết khấu 6% theo biên bản thỏa thuận B2B", 76, 68, 28_800_000m, "VND", 2, 2);
        AddRichSub("FORM-DISCOUNT-HTC", "SUB-2026-0035", "Lê Thị Kim Oanh", "oanh.ltk@vinacore.vn",
            new { dealerCode = "HTC-DN-02", orderRef = "SO-HTC-2026-428", discountPercent = 14.0, discountAmount = 56000000, justification = "Đề xuất giảm sâu vượt trần biên lợi nhuận" },
            "Rejected", SeedApproverEmail, "Vượt trần chiết khấu tối đa 10% của khu vực Miền Trung", 54, 46, 56_000_000m, "VND", 2, 2);

        AddRichSub("FORM-B2B-ACCEPT", "SUB-2026-0036", "Công ty CP Logistics Phương Đông", "muasam@phuongdonglog.vn",
            new { contractNo = "HDKT-B2B-2026-18", partnerName = "Công ty CP Logistics Phương Đông", deliveredQty = 40, handoverDate = DateTime.Today.AddDays(-3).ToString("yyyy-MM-dd"), invoiceIssued = true },
            "Approved", "b2b@vinacore.vn", "Đã ký biên bản nghiệm thu và phát hành hóa đơn QinvoiceLite", 88, 74);
        AddRichSub("FORM-B2B-ACCEPT", "SUB-2026-0037", "Công ty TNHH Vận tải Biển Đông", "procurement@biendongtrans.vn",
            new { contractNo = "HDKT-B2B-2026-24", partnerName = "Công ty TNHH Vận tải Biển Đông", deliveredQty = 25, handoverDate = DateTime.Today.ToString("yyyy-MM-dd"), invoiceIssued = false },
            "Submitted", null, null, 1, null, null, "VND", 1, 2);

        AddRichSub("FORM-COD-VIETQR", "SUB-2026-0038", "Trịnh Quang Hải", "hai.tq@gmail.com",
            new { orderCode = "DH-2604-1012", vietQrTransId = "FT263419082112", paidAmount = 1435000, voucherApplied = true },
            "Approved", "ketoan@vinacore.vn", "Đã khớp sao kê VietQR + áp dụng voucher 15K", 32, 26, 1_435_000m, "VND", 2, 2);
        AddRichSub("FORM-COD-VIETQR", "SUB-2026-0039", "Ngô Thanh Tâm", "tam.nt@gmail.com",
            new { orderCode = "DH-2604-1024", vietQrTransId = "FT263419082994", paidAmount = 2185000, voucherApplied = true },
            "Pending", null, null, 2, null, 2_185_000m, "VND", 1, 2);
        AddRichSub("FORM-COD-VIETQR", "SUB-2026-0040", "Đặng Văn Long", "long.dv@gmail.com",
            new { orderCode = "DH-2604-0999", vietQrTransId = "FT263419000001", paidAmount = 450000, voucherApplied = false },
            "Rejected", "ketoan@vinacore.vn", "Số tiền chuyển thiếu 150.000đ so với giá trị đơn sau giảm", 24, 18, 450_000m, "VND", 1, 2);

        AddRichSub("FORM-WMS-TRANSFER", "SUB-2026-0041", "Phan Văn Tài", "tai.pv@vinacore.vn",
            new { fromHub = "Cảng Hải Phòng", toHub = "Kho Long Biên (HN)", skuCount = 120, etaDate = DateTime.Today.AddDays(2).ToString("yyyy-MM-dd") },
            "Approved", "thao.np@vinacore.vn", "Đã điều xe tải 5 tấn nhận hàng tại Cảng Hải Phòng", 44, 38);
        AddRichSub("FORM-WMS-TRANSFER", "SUB-2026-0042", "Phạm Thu Dung", "dung.pt@vinacore.vn",
            new { fromHub = "Kho Thủ Đức (HCM)", toHub = "Kho Đà Nẵng", skuCount = 45, etaDate = DateTime.Today.AddDays(4).ToString("yyyy-MM-dd") },
            "Draft", null, null, 3);

        await db.SaveChangesAsync();
    }

    private static async Task EnsureFormVersionsAndWorkflowTasksAsync(AppDbContext db)
    {
        var org = TenantContext.DefaultOrgId;
        var forms = await db.DynamicForms.Where(f => f.OrgId == org).ToListAsync();
        var existingVersions = await db.FormVersions.Where(v => v.OrgId == org).ToListAsync();
        bool addedVer = false;
        foreach (var f in forms)
        {
            if (!existingVersions.Any(v => v.FormId == f.Id && v.VersionNo == f.Version))
            {
                var ver = new FormVersion
                {
                    OrgId = org,
                    FormId = f.Id,
                    VersionNo = f.Version,
                    SchemaJson = f.SchemaJson,
                    ConditionalRulesJson = f.ConditionalRulesJson,
                    ValidationRulesJson = f.ValidationRulesJson,
                    ChangeSummary = $"Phiên bản khởi tạo v{f.Version}",
                    IsPublished = f.Status == "Published",
                    CreatedBy = f.CreatedBy,
                    PublishedBy = f.Status == "Published" ? f.CreatedBy : null,
                    PublishedAt = f.PublishedAt,
                    CreatedAt = f.CreatedAt
                };
                db.FormVersions.Add(ver);
                addedVer = true;
            }
        }
        if (addedVer) await db.SaveChangesAsync();

        var allVers = await db.FormVersions.Where(v => v.OrgId == org).ToListAsync();
        bool updatedFormVer = false;
        foreach (var f in forms)
        {
            if (f.ActiveVersionId == null)
            {
                var v = allVers.OrderByDescending(x => x.VersionNo).FirstOrDefault(x => x.FormId == f.Id);
                if (v != null)
                {
                    f.ActiveVersionId = v.Id;
                    updatedFormVer = true;
                }
            }
        }
        if (updatedFormVer) await db.SaveChangesAsync();

        var subs = await db.FormSubmissions.Where(s => s.OrgId == org).ToListAsync();
        var existingTasks = await db.ApprovalTasks.Where(t => t.OrgId == org).Select(t => t.SubmissionId).Distinct().ToListAsync();
        var taskSubIds = existingTasks.ToHashSet();
        var wfSteps = await db.WorkflowSteps.Where(s => s.OrgId == org).OrderBy(s => s.StepNo).ToListAsync();
        var formById = forms.ToDictionary(f => f.Id);

        bool addedTasks = false;
        foreach (var s in subs)
        {
            if (s.FormVersionId == null && formById.TryGetValue(s.FormId, out var frm))
            {
                s.FormVersionId = frm.ActiveVersionId;
                if (s.WorkflowId == null) s.WorkflowId = frm.DefaultWorkflowId;
                if (s.OrgUnitId == null) s.OrgUnitId = frm.OrgUnitId;
            }
            if (string.IsNullOrWhiteSpace(s.PayloadSha256)) s.PayloadSha256 = Sha256Hex(s.DataJson);
            if (s.DueAt == null) s.DueAt = s.SubmittedAt.AddHours(24);

            if (!taskSubIds.Contains(s.Id))
            {
                var steps = s.WorkflowId.HasValue
                    ? wfSteps.Where(x => x.WorkflowId == s.WorkflowId.Value).OrderBy(x => x.StepNo).ToList()
                    : [];
                if (steps.Count == 0)
                {
                    db.ApprovalTasks.Add(new SubmissionApprovalTask
                    {
                        OrgId = org,
                        SubmissionId = s.Id,
                        StepNo = 1,
                        StepName = "Thẩm định & Phê duyệt",
                        AssignedTo = s.Reviewer ?? "",
                        Status = s.Status is "Approved" ? "Approved" : s.Status is "Rejected" ? "Rejected" : s.Status is "ReturnedForRevision" ? "Returned" : s.Status is "Escalated" ? "Escalated" : "Pending",
                        DueAt = s.DueAt ?? s.SubmittedAt.AddHours(24),
                        ActedBy = s.Reviewer,
                        ActedAt = s.ReviewedAt,
                        DecisionNote = s.ReviewNote
                    });
                }
                else
                {
                    foreach (var st in steps)
                    {
                        string stStatus = "Waiting";
                        string? actedBy = null;
                        DateTime? actedAt = null;
                        string? note = null;
                        if (s.Status == "Approved")
                        {
                            stStatus = "Approved";
                            actedBy = s.Reviewer ?? st.ApproverTarget;
                            actedAt = s.ReviewedAt ?? s.SubmittedAt.AddHours(st.StepNo * 4);
                            note = st.StepNo == steps.Count ? s.ReviewNote : "Đã xác nhận bước trước";
                        }
                        else if (s.Status == "Rejected" && st.StepNo <= Math.Max(1, s.CurrentStepNo))
                        {
                            stStatus = st.StepNo < Math.Max(1, s.CurrentStepNo) ? "Approved" : "Rejected";
                            actedBy = s.Reviewer ?? st.ApproverTarget;
                            actedAt = s.ReviewedAt;
                            note = stStatus == "Rejected" ? s.ReviewNote : "Đạt điều kiện bước 1";
                        }
                        else if (s.Status == "Level2Review")
                        {
                            stStatus = st.StepNo == 1 ? "Approved" : st.StepNo == 2 ? "Pending" : "Waiting";
                            if (st.StepNo == 1) { actedBy = st.ApproverTarget; actedAt = s.FirstActionAt ?? s.SubmittedAt.AddHours(3); note = "Đã duyệt cấp 1"; }
                        }
                        else if (s.Status == "ReturnedForRevision")
                        {
                            stStatus = st.StepNo == Math.Max(1, s.CurrentStepNo) ? "Returned" : "Approved";
                            if (stStatus == "Returned") { actedBy = s.Reviewer; actedAt = s.ReviewedAt; note = s.ReviewNote; }
                        }
                        else if (s.Status == "Escalated")
                        {
                            stStatus = st.StepNo == 1 ? "Escalated" : "Waiting";
                        }
                        else if (s.Status is "Pending" or "Submitted" or "Level1Review")
                        {
                            stStatus = st.StepNo == 1 ? "Pending" : "Waiting";
                        }

                        db.ApprovalTasks.Add(new SubmissionApprovalTask
                        {
                            OrgId = org,
                            SubmissionId = s.Id,
                            StepNo = st.StepNo,
                            StepName = st.StepName,
                            AssignedTo = st.ApproverTarget,
                            Status = stStatus,
                            DueAt = s.SubmittedAt.AddHours(st.SlaHours),
                            EscalatedAt = stStatus == "Escalated" ? DateTime.Now.AddHours(-2) : null,
                            ActedBy = actedBy,
                            ActedAt = actedAt,
                            DecisionNote = note
                        });
                    }
                }
                addedTasks = true;
            }
        }
        if (addedTasks) await db.SaveChangesAsync();

        var loggedSubs = (await db.AuditLogs.Where(l => l.OrgId == org).Select(l => l.SubmissionId).Distinct().ToListAsync()).ToHashSet();
        bool addedLogs = false;
        foreach (var s in subs)
        {
            if (loggedSubs.Contains(s.Id)) continue;
            var h1 = Sha256Hex($"{s.SubmissionCode}|Submitted|{s.PayloadSha256}");
            db.AuditLogs.Add(new SubmissionAuditLog
            {
                OrgId = org, SubmissionId = s.Id, Action = "Submit", FromStatus = "Draft", ToStatus = "Submitted",
                ActorEmail = s.SubmitterEmail ?? s.SubmitterName, ActorRole = "Submitter",
                DetailJson = JsonSerializer.Serialize(new { note = "Khởi tạo và khóa hash hồ sơ" }),
                PayloadSha256 = s.PayloadSha256 ?? "", PrevHash = "GENESIS", EntryHash = h1, CreatedAt = s.SubmittedAt
            });
            if (s.ReviewedAt.HasValue)
            {
                var h2 = Sha256Hex($"{h1}|{s.Status}|{s.Reviewer}");
                db.AuditLogs.Add(new SubmissionAuditLog
                {
                    OrgId = org, SubmissionId = s.Id, Action = s.Status, FromStatus = "Pending", ToStatus = s.Status,
                    ActorEmail = s.Reviewer ?? "system", ActorRole = "Approver",
                    DetailJson = JsonSerializer.Serialize(new { note = s.ReviewNote ?? "" }),
                    PayloadSha256 = s.PayloadSha256 ?? "", PrevHash = h1, EntryHash = h2, CreatedAt = s.ReviewedAt.Value
                });
            }
            addedLogs = true;
        }
        if (addedLogs) await db.SaveChangesAsync();

        if (!await db.SubmissionRevisions.AnyAsync(r => r.OrgId == org))
        {
            var subsForRev = await db.FormSubmissions.Where(s => s.OrgId == org).ToListAsync();
            foreach (var s in subsForRev)
            {
                db.SubmissionRevisions.Add(new SubmissionRevision
                {
                    OrgId = org,
                    SubmissionId = s.Id,
                    VersionNo = 1,
                    DataJson = s.DataJson,
                    ChangedBy = s.SubmitterEmail ?? s.SubmitterName,
                    ChangeNote = "Nộp hồ sơ ban đầu",
                    PayloadSha256 = s.PayloadSha256 ?? Sha256Hex(s.DataJson),
                    CreatedAt = s.SubmittedAt
                });
                if (s.ResubmitCount > 0)
                {
                    db.SubmissionRevisions.Add(new SubmissionRevision
                    {
                        OrgId = org,
                        SubmissionId = s.Id,
                        VersionNo = 2,
                        DataJson = s.DataJson,
                        ChangedBy = s.SubmitterEmail ?? s.SubmitterName,
                        ChangeNote = "Bổ sung chứng từ theo yêu cầu thẩm định",
                        PayloadSha256 = s.PayloadSha256 ?? Sha256Hex(s.DataJson),
                        CreatedAt = s.SubmittedAt.AddHours(3)
                    });
                }
            }
            if (subsForRev.Count > 0) await db.SaveChangesAsync();
        }
    }

    public static string Sha256Hex(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input ?? ""));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static async Task MigrateSchemaAsync(AppDbContext db)
    {
        // Idempotent column additions for existing databases
        var columnsToEnsure = new (string Table, string Col, string PgType, string SqliteType)[]
        {
            ("Orgs", "OrgCode", "text NOT NULL DEFAULT 'VINACORE'", "TEXT NOT NULL DEFAULT 'VINACORE'"),
            ("Orgs", "TaxCode", "text NULL", "TEXT NULL"),
            ("Orgs", "PlanTier", "text NOT NULL DEFAULT 'Enterprise'", "TEXT NOT NULL DEFAULT 'Enterprise'"),
            ("Orgs", "MonthlySubQuota", "integer NOT NULL DEFAULT 10000", "INTEGER NOT NULL DEFAULT 10000"),
            ("Orgs", "IsActive", "boolean NOT NULL DEFAULT true", "INTEGER NOT NULL DEFAULT 1"),

            ("Templates", "FormType", "text NOT NULL DEFAULT 'Invoice'", "TEXT NOT NULL DEFAULT 'Invoice'"),
            ("Templates", "LinkedDynamicFormId", "bigint NULL", "INTEGER NULL"),
            ("Templates", "LowStockThresholdPct", "integer NOT NULL DEFAULT 15", "INTEGER NOT NULL DEFAULT 15"),

            ("Issued", "CancelledBy", "text NULL", "TEXT NULL"),
            ("Issued", "ReplacedBySerial", "text NULL", "TEXT NULL"),

            ("DynamicForms", "CategoryId", "bigint NULL", "INTEGER NULL"),
            ("DynamicForms", "OrgUnitId", "bigint NULL", "INTEGER NULL"),
            ("DynamicForms", "DefaultWorkflowId", "bigint NULL", "INTEGER NULL"),
            ("DynamicForms", "ActiveVersionId", "bigint NULL", "INTEGER NULL"),
            ("DynamicForms", "ConditionalRulesJson", "text NOT NULL DEFAULT '[]'", "TEXT NOT NULL DEFAULT '[]'"),
            ("DynamicForms", "ValidationRulesJson", "text NOT NULL DEFAULT '[]'", "TEXT NOT NULL DEFAULT '[]'"),
            ("DynamicForms", "RequireAuthSubmit", "boolean NOT NULL DEFAULT false", "INTEGER NOT NULL DEFAULT 0"),
            ("DynamicForms", "RequirePiiConsent", "boolean NOT NULL DEFAULT true", "INTEGER NOT NULL DEFAULT 1"),
            ("DynamicForms", "AllowPublicTracking", "boolean NOT NULL DEFAULT true", "INTEGER NOT NULL DEFAULT 1"),
            ("DynamicForms", "RetentionDays", "integer NOT NULL DEFAULT 1825", "INTEGER NOT NULL DEFAULT 1825"),

            ("FormSubmissions", "FormVersionId", "bigint NULL", "INTEGER NULL"),
            ("FormSubmissions", "OrgUnitId", "bigint NULL", "INTEGER NULL"),
            ("FormSubmissions", "WorkflowId", "bigint NULL", "INTEGER NULL"),
            ("FormSubmissions", "CurrentStepNo", "integer NOT NULL DEFAULT 1", "INTEGER NOT NULL DEFAULT 1"),
            ("FormSubmissions", "TotalSteps", "integer NOT NULL DEFAULT 1", "INTEGER NOT NULL DEFAULT 1"),
            ("FormSubmissions", "Priority", "text NOT NULL DEFAULT 'Normal'", "TEXT NOT NULL DEFAULT 'Normal'"),
            ("FormSubmissions", "DueAt", "timestamp NULL", "TEXT NULL"),
            ("FormSubmissions", "FirstActionAt", "timestamp NULL", "TEXT NULL"),
            ("FormSubmissions", "FinalDecisionAt", "timestamp NULL", "TEXT NULL"),
            ("FormSubmissions", "NormalizedAmountVnd", "numeric(18,2) NULL", "REAL NULL"),
            ("FormSubmissions", "CurrencyCode", "text NOT NULL DEFAULT 'VND'", "TEXT NOT NULL DEFAULT 'VND'"),
            ("FormSubmissions", "ResubmitCount", "integer NOT NULL DEFAULT 0", "INTEGER NOT NULL DEFAULT 0"),
            ("FormSubmissions", "TrackingTokenHash", "text NULL", "TEXT NULL"),
            ("FormSubmissions", "PayloadSha256", "text NULL", "TEXT NULL"),
            ("FormSubmissions", "ConsentedAt", "timestamp NULL", "TEXT NULL"),
            ("FormSubmissions", "ConsentVersion", "text NULL", "TEXT NULL"),
            ("FormSubmissions", "ReturnedFieldsJson", "text NULL", "TEXT NULL"),
            ("FormSubmissions", "VoidedBy", "text NULL", "TEXT NULL"),
            ("FormSubmissions", "VoidReason", "text NULL", "TEXT NULL"),
            ("FormSubmissions", "VoidedAt", "timestamp NULL", "TEXT NULL"),
            ("FormSubmissions", "ExternalRefNo", "text NULL", "TEXT NULL"),

            ("OrgUnits", "Address", "text NULL", "TEXT NULL"),
            ("OrgUnits", "LegalEntityName", "text NULL", "TEXT NULL"),
            ("OrgUnits", "TaxCode", "text NULL", "TEXT NULL"),
            ("OrgUnits", "LegalRepresentative", "text NULL", "TEXT NULL"),
            ("OrgUnits", "NetworkCode", "text NULL", "TEXT NULL")
        };

        static async Task ExecDdlAsync(System.Data.Common.DbConnection dbConn, string sql)
        {
            if (dbConn.State != System.Data.ConnectionState.Open) await dbConn.OpenAsync();
            using var cmd = dbConn.CreateCommand();
            cmd.CommandText = sql;
            await cmd.ExecuteNonQueryAsync();
        }

        var conn = db.Database.GetDbConnection();
        if (db.Database.IsNpgsql())
        {
            foreach (var (table, col, pgType, _) in columnsToEnsure)
            {
                await ExecDdlAsync(conn, $"""ALTER TABLE "{table}" ADD COLUMN IF NOT EXISTS "{col}" {pgType}""");
            }
            var pgNewTables = new[]
            {
                """CREATE TABLE IF NOT EXISTS "FormVersions" ("Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, "OrgId" uuid NOT NULL, "FormId" bigint NOT NULL, "VersionNo" integer NOT NULL DEFAULT 1, "SchemaJson" text NOT NULL DEFAULT '[]', "ConditionalRulesJson" text NOT NULL DEFAULT '[]', "ValidationRulesJson" text NOT NULL DEFAULT '[]', "ChangeSummary" text NULL, "IsPublished" boolean NOT NULL DEFAULT false, "CreatedBy" text NOT NULL DEFAULT 'system', "PublishedBy" text NULL, "PublishedAt" timestamp NULL, "CreatedAt" timestamp NOT NULL DEFAULT now())""",
                """CREATE TABLE IF NOT EXISTS "FormCategories" ("Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, "OrgId" uuid NOT NULL, "Code" text NOT NULL, "Name" text NOT NULL, "ColorHex" text NOT NULL DEFAULT '#4f46e5', "DefaultSlaHours" integer NOT NULL DEFAULT 24, "RetentionDays" integer NOT NULL DEFAULT 1825, "SortOrder" integer NOT NULL DEFAULT 0, "IsActive" boolean NOT NULL DEFAULT true, "CreatedAt" timestamp NOT NULL DEFAULT now())""",
                """CREATE TABLE IF NOT EXISTS "OrgUnits" ("Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, "OrgId" uuid NOT NULL, "UnitCode" text NOT NULL, "UnitName" text NOT NULL, "UnitType" text NOT NULL DEFAULT 'Department', "CostCenterCode" text NULL, "ParentUnitId" bigint NULL, "ManagerEmail" text NULL, "MonthlyBudgetLimitVnd" numeric(18,2) NOT NULL DEFAULT 0, "IsActive" boolean NOT NULL DEFAULT true, "CreatedAt" timestamp NOT NULL DEFAULT now())""",
                """CREATE TABLE IF NOT EXISTS "LookupDatasets" ("Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, "OrgId" uuid NOT NULL, "Code" text NOT NULL, "Name" text NOT NULL, "SourceType" text NOT NULL DEFAULT 'Static', "IsActive" boolean NOT NULL DEFAULT true, "UpdatedAt" timestamp NOT NULL DEFAULT now())""",
                """CREATE TABLE IF NOT EXISTS "LookupItems" ("Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, "OrgId" uuid NOT NULL, "DatasetId" bigint NOT NULL, "ItemCode" text NOT NULL, "Label" text NOT NULL, "ExtraValue" text NULL, "SortOrder" integer NOT NULL DEFAULT 0, "IsActive" boolean NOT NULL DEFAULT true)""",
                """CREATE TABLE IF NOT EXISTS "WorkflowDefinitions" ("Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, "OrgId" uuid NOT NULL, "Code" text NOT NULL, "Name" text NOT NULL, "RoutingMode" text NOT NULL DEFAULT 'Sequential', "AllowSelfApproval" boolean NOT NULL DEFAULT false, "ResumeFromReturnedStep" boolean NOT NULL DEFAULT true, "IsActive" boolean NOT NULL DEFAULT true, "CreatedAt" timestamp NOT NULL DEFAULT now())""",
                """CREATE TABLE IF NOT EXISTS "WorkflowSteps" ("Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, "OrgId" uuid NOT NULL, "WorkflowId" bigint NOT NULL, "StepNo" integer NOT NULL, "StepName" text NOT NULL, "ApproverType" text NOT NULL DEFAULT 'Role', "ApproverTarget" text NOT NULL DEFAULT '', "ApprovalMode" text NOT NULL DEFAULT 'AnyOne', "SlaPolicyId" bigint NULL, "SlaHours" integer NOT NULL DEFAULT 24, "ConditionExpr" text NULL, "AllowReturnForFix" boolean NOT NULL DEFAULT true, "AllowDelegate" boolean NOT NULL DEFAULT true)""",
                """CREATE TABLE IF NOT EXISTS "SlaPolicies" ("Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, "OrgId" uuid NOT NULL, "PolicyCode" text NOT NULL, "Name" text NOT NULL, "Priority" text NOT NULL DEFAULT 'Normal', "TargetResponseHours" integer NOT NULL DEFAULT 4, "TargetApprovalHours" integer NOT NULL DEFAULT 24, "BusinessHoursOnly" boolean NOT NULL DEFAULT true, "WarnAtPercent" integer NOT NULL DEFAULT 75, "EscalateAtPercent" integer NOT NULL DEFAULT 100, "EscalateToRole" text NOT NULL DEFAULT 'SystemTenantAdmin', "AutoActionOnBreach" text NOT NULL DEFAULT 'Escalate', "IsActive" boolean NOT NULL DEFAULT true, "CreatedAt" timestamp NOT NULL DEFAULT now())""",
                """CREATE TABLE IF NOT EXISTS "AuthorityMatrices" ("Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, "OrgId" uuid NOT NULL, "RuleCode" text NOT NULL, "ScopeType" text NOT NULL DEFAULT 'Expense', "OrgUnitId" bigint NULL, "CurrencyCode" text NOT NULL DEFAULT 'VND', "MinAmount" numeric(18,2) NOT NULL DEFAULT 0, "MaxAmount" numeric(18,2) NOT NULL DEFAULT 0, "MaxDiscountPercent" numeric(5,2) NULL, "RequiredRole" text NOT NULL DEFAULT 'DepartmentApprover', "WorkflowId" bigint NULL, "RequireDualSign" boolean NOT NULL DEFAULT false, "IsActive" boolean NOT NULL DEFAULT true)""",
                """CREATE TABLE IF NOT EXISTS "ApprovalDelegations" ("Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, "OrgId" uuid NOT NULL, "DelegationCode" text NOT NULL, "DelegatorEmail" text NOT NULL, "DelegateeEmail" text NOT NULL, "Scope" text NOT NULL DEFAULT 'All', "FormId" bigint NULL, "MaxLimitVnd" numeric(18,2) NOT NULL DEFAULT 50000000, "ValidFrom" timestamp NOT NULL DEFAULT now(), "ValidTo" timestamp NOT NULL DEFAULT now(), "Reason" text NULL, "Status" text NOT NULL DEFAULT 'Active', "CreatedAt" timestamp NOT NULL DEFAULT now())""",
                """CREATE TABLE IF NOT EXISTS "ApprovalTasks" ("Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, "OrgId" uuid NOT NULL, "SubmissionId" bigint NOT NULL, "StepNo" integer NOT NULL, "StepName" text NOT NULL, "AssignedTo" text NOT NULL, "DelegatedFrom" text NULL, "Status" text NOT NULL DEFAULT 'Pending', "DueAt" timestamp NULL, "ReminderSentAt" timestamp NULL, "EscalatedAt" timestamp NULL, "ActedBy" text NULL, "ActedAt" timestamp NULL, "DecisionNote" text NULL, "ReasonCode" text NULL, "CreatedAt" timestamp NOT NULL DEFAULT now())""",
                """CREATE TABLE IF NOT EXISTS "AuditLogs" ("Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, "OrgId" uuid NOT NULL, "SubmissionId" bigint NOT NULL, "Action" text NOT NULL, "FromStatus" text NOT NULL, "ToStatus" text NOT NULL, "ActorEmail" text NOT NULL, "ActorRole" text NOT NULL DEFAULT 'Reviewer', "DetailJson" text NULL, "PayloadSha256" text NOT NULL DEFAULT '', "PrevHash" text NOT NULL DEFAULT '', "EntryHash" text NOT NULL DEFAULT '', "CreatedAt" timestamp NOT NULL DEFAULT now())""",
                """CREATE TABLE IF NOT EXISTS "SubmissionRevisions" ("Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, "OrgId" uuid NOT NULL, "SubmissionId" bigint NOT NULL, "VersionNo" integer NOT NULL DEFAULT 1, "DataJson" text NOT NULL DEFAULT '{}', "ChangedBy" text NOT NULL DEFAULT '', "ChangeNote" text NULL, "PayloadSha256" text NOT NULL DEFAULT '', "CreatedAt" timestamp NOT NULL DEFAULT now())""",
                """CREATE TABLE IF NOT EXISTS "MemberRoles" ("Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, "OrgId" uuid NOT NULL, "UserEmail" text NOT NULL, "DisplayName" text NOT NULL, "OrgUnitId" bigint NULL, "RoleName" text NOT NULL DEFAULT 'DepartmentApprover', "MaxApprovalLimitVnd" numeric(18,2) NOT NULL DEFAULT 30000000, "IsActive" boolean NOT NULL DEFAULT true, "LastLoginAt" timestamp NOT NULL DEFAULT now())""",
                """CREATE TABLE IF NOT EXISTS "WebhookEndpoints" ("Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, "OrgId" uuid NOT NULL, "EndpointCode" text NOT NULL, "TargetApp" text NOT NULL, "TargetUrl" text NOT NULL, "SubscribedEvents" text NOT NULL DEFAULT 'submission.approved', "TimeoutMs" integer NOT NULL DEFAULT 5000, "SuccessRatePct" numeric(5,2) NOT NULL DEFAULT 100, "LastTriggeredAt" timestamp NULL, "IsActive" boolean NOT NULL DEFAULT true)"""
            };
            foreach (var sql in pgNewTables)
                await ExecDdlAsync(conn, sql);
        }
        else if (db.Database.IsSqlite())
        {
            var sqliteNewTables = new[]
            {
                """CREATE TABLE IF NOT EXISTS "FormVersions" ("Id" INTEGER PRIMARY KEY AUTOINCREMENT, "OrgId" TEXT NOT NULL, "FormId" INTEGER NOT NULL, "VersionNo" INTEGER NOT NULL DEFAULT 1, "SchemaJson" TEXT NOT NULL DEFAULT '[]', "ConditionalRulesJson" TEXT NOT NULL DEFAULT '[]', "ValidationRulesJson" TEXT NOT NULL DEFAULT '[]', "ChangeSummary" TEXT NULL, "IsPublished" INTEGER NOT NULL DEFAULT 0, "CreatedBy" TEXT NOT NULL DEFAULT 'system', "PublishedBy" TEXT NULL, "PublishedAt" TEXT NULL, "CreatedAt" TEXT NOT NULL)""",
                """CREATE TABLE IF NOT EXISTS "FormCategories" ("Id" INTEGER PRIMARY KEY AUTOINCREMENT, "OrgId" TEXT NOT NULL, "Code" TEXT NOT NULL, "Name" TEXT NOT NULL, "ColorHex" TEXT NOT NULL DEFAULT '#4f46e5', "DefaultSlaHours" INTEGER NOT NULL DEFAULT 24, "RetentionDays" INTEGER NOT NULL DEFAULT 1825, "SortOrder" INTEGER NOT NULL DEFAULT 0, "IsActive" INTEGER NOT NULL DEFAULT 1, "CreatedAt" TEXT NOT NULL)""",
                """CREATE TABLE IF NOT EXISTS "OrgUnits" ("Id" INTEGER PRIMARY KEY AUTOINCREMENT, "OrgId" TEXT NOT NULL, "UnitCode" TEXT NOT NULL, "UnitName" TEXT NOT NULL, "UnitType" TEXT NOT NULL DEFAULT 'Department', "CostCenterCode" TEXT NULL, "ParentUnitId" INTEGER NULL, "ManagerEmail" TEXT NULL, "MonthlyBudgetLimitVnd" REAL NOT NULL DEFAULT 0, "IsActive" INTEGER NOT NULL DEFAULT 1, "CreatedAt" TEXT NOT NULL)""",
                """CREATE TABLE IF NOT EXISTS "LookupDatasets" ("Id" INTEGER PRIMARY KEY AUTOINCREMENT, "OrgId" TEXT NOT NULL, "Code" TEXT NOT NULL, "Name" TEXT NOT NULL, "SourceType" TEXT NOT NULL DEFAULT 'Static', "IsActive" INTEGER NOT NULL DEFAULT 1, "UpdatedAt" TEXT NOT NULL)""",
                """CREATE TABLE IF NOT EXISTS "LookupItems" ("Id" INTEGER PRIMARY KEY AUTOINCREMENT, "OrgId" TEXT NOT NULL, "DatasetId" INTEGER NOT NULL, "ItemCode" TEXT NOT NULL, "Label" TEXT NOT NULL, "ExtraValue" TEXT NULL, "SortOrder" INTEGER NOT NULL DEFAULT 0, "IsActive" INTEGER NOT NULL DEFAULT 1)""",
                """CREATE TABLE IF NOT EXISTS "WorkflowDefinitions" ("Id" INTEGER PRIMARY KEY AUTOINCREMENT, "OrgId" TEXT NOT NULL, "Code" TEXT NOT NULL, "Name" TEXT NOT NULL, "RoutingMode" TEXT NOT NULL DEFAULT 'Sequential', "AllowSelfApproval" INTEGER NOT NULL DEFAULT 0, "ResumeFromReturnedStep" INTEGER NOT NULL DEFAULT 1, "IsActive" INTEGER NOT NULL DEFAULT 1, "CreatedAt" TEXT NOT NULL)""",
                """CREATE TABLE IF NOT EXISTS "WorkflowSteps" ("Id" INTEGER PRIMARY KEY AUTOINCREMENT, "OrgId" TEXT NOT NULL, "WorkflowId" INTEGER NOT NULL, "StepNo" INTEGER NOT NULL, "StepName" TEXT NOT NULL, "ApproverType" TEXT NOT NULL DEFAULT 'Role', "ApproverTarget" TEXT NOT NULL DEFAULT '', "ApprovalMode" TEXT NOT NULL DEFAULT 'AnyOne', "SlaPolicyId" INTEGER NULL, "SlaHours" INTEGER NOT NULL DEFAULT 24, "ConditionExpr" TEXT NULL, "AllowReturnForFix" INTEGER NOT NULL DEFAULT 1, "AllowDelegate" INTEGER NOT NULL DEFAULT 1)""",
                """CREATE TABLE IF NOT EXISTS "SlaPolicies" ("Id" INTEGER PRIMARY KEY AUTOINCREMENT, "OrgId" TEXT NOT NULL, "PolicyCode" TEXT NOT NULL, "Name" TEXT NOT NULL, "Priority" TEXT NOT NULL DEFAULT 'Normal', "TargetResponseHours" INTEGER NOT NULL DEFAULT 4, "TargetApprovalHours" INTEGER NOT NULL DEFAULT 24, "BusinessHoursOnly" INTEGER NOT NULL DEFAULT 1, "WarnAtPercent" INTEGER NOT NULL DEFAULT 75, "EscalateAtPercent" INTEGER NOT NULL DEFAULT 100, "EscalateToRole" TEXT NOT NULL DEFAULT 'SystemTenantAdmin', "AutoActionOnBreach" TEXT NOT NULL DEFAULT 'Escalate', "IsActive" INTEGER NOT NULL DEFAULT 1, "CreatedAt" TEXT NOT NULL)""",
                """CREATE TABLE IF NOT EXISTS "AuthorityMatrices" ("Id" INTEGER PRIMARY KEY AUTOINCREMENT, "OrgId" TEXT NOT NULL, "RuleCode" TEXT NOT NULL, "ScopeType" TEXT NOT NULL DEFAULT 'Expense', "OrgUnitId" INTEGER NULL, "CurrencyCode" TEXT NOT NULL DEFAULT 'VND', "MinAmount" REAL NOT NULL DEFAULT 0, "MaxAmount" REAL NOT NULL DEFAULT 0, "MaxDiscountPercent" REAL NULL, "RequiredRole" TEXT NOT NULL DEFAULT 'DepartmentApprover', "WorkflowId" INTEGER NULL, "RequireDualSign" INTEGER NOT NULL DEFAULT 0, "IsActive" INTEGER NOT NULL DEFAULT 1)""",
                """CREATE TABLE IF NOT EXISTS "ApprovalDelegations" ("Id" INTEGER PRIMARY KEY AUTOINCREMENT, "OrgId" TEXT NOT NULL, "DelegationCode" TEXT NOT NULL, "DelegatorEmail" TEXT NOT NULL, "DelegateeEmail" TEXT NOT NULL, "Scope" TEXT NOT NULL DEFAULT 'All', "FormId" INTEGER NULL, "MaxLimitVnd" REAL NOT NULL DEFAULT 50000000, "ValidFrom" TEXT NOT NULL, "ValidTo" TEXT NOT NULL, "Reason" TEXT NULL, "Status" TEXT NOT NULL DEFAULT 'Active', "CreatedAt" TEXT NOT NULL)""",
                """CREATE TABLE IF NOT EXISTS "ApprovalTasks" ("Id" INTEGER PRIMARY KEY AUTOINCREMENT, "OrgId" TEXT NOT NULL, "SubmissionId" INTEGER NOT NULL, "StepNo" INTEGER NOT NULL, "StepName" TEXT NOT NULL, "AssignedTo" TEXT NOT NULL, "DelegatedFrom" TEXT NULL, "Status" TEXT NOT NULL DEFAULT 'Pending', "DueAt" TEXT NULL, "ReminderSentAt" TEXT NULL, "EscalatedAt" TEXT NULL, "ActedBy" TEXT NULL, "ActedAt" TEXT NULL, "DecisionNote" TEXT NULL, "ReasonCode" TEXT NULL, "CreatedAt" TEXT NOT NULL)""",
                """CREATE TABLE IF NOT EXISTS "AuditLogs" ("Id" INTEGER PRIMARY KEY AUTOINCREMENT, "OrgId" TEXT NOT NULL, "SubmissionId" INTEGER NOT NULL, "Action" TEXT NOT NULL, "FromStatus" TEXT NOT NULL, "ToStatus" TEXT NOT NULL, "ActorEmail" TEXT NOT NULL, "ActorRole" TEXT NOT NULL DEFAULT 'Reviewer', "DetailJson" TEXT NULL, "PayloadSha256" TEXT NOT NULL DEFAULT '', "PrevHash" TEXT NOT NULL DEFAULT '', "EntryHash" TEXT NOT NULL DEFAULT '', "CreatedAt" TEXT NOT NULL)""",
                """CREATE TABLE IF NOT EXISTS "SubmissionRevisions" ("Id" INTEGER PRIMARY KEY AUTOINCREMENT, "OrgId" TEXT NOT NULL, "SubmissionId" INTEGER NOT NULL, "VersionNo" INTEGER NOT NULL DEFAULT 1, "DataJson" TEXT NOT NULL DEFAULT '{}', "ChangedBy" TEXT NOT NULL DEFAULT '', "ChangeNote" TEXT NULL, "PayloadSha256" TEXT NOT NULL DEFAULT '', "CreatedAt" TEXT NOT NULL)""",
                """CREATE TABLE IF NOT EXISTS "MemberRoles" ("Id" INTEGER PRIMARY KEY AUTOINCREMENT, "OrgId" TEXT NOT NULL, "UserEmail" TEXT NOT NULL, "DisplayName" TEXT NOT NULL, "OrgUnitId" INTEGER NULL, "RoleName" TEXT NOT NULL DEFAULT 'DepartmentApprover', "MaxApprovalLimitVnd" REAL NOT NULL DEFAULT 30000000, "IsActive" INTEGER NOT NULL DEFAULT 1, "LastLoginAt" TEXT NOT NULL)""",
                """CREATE TABLE IF NOT EXISTS "WebhookEndpoints" ("Id" INTEGER PRIMARY KEY AUTOINCREMENT, "OrgId" TEXT NOT NULL, "EndpointCode" TEXT NOT NULL, "TargetApp" TEXT NOT NULL, "TargetUrl" TEXT NOT NULL, "SubscribedEvents" TEXT NOT NULL DEFAULT 'submission.approved', "TimeoutMs" INTEGER NOT NULL DEFAULT 5000, "SuccessRatePct" REAL NOT NULL DEFAULT 100, "LastTriggeredAt" TEXT NULL, "IsActive" INTEGER NOT NULL DEFAULT 1)"""
            };
            foreach (var sql in sqliteNewTables)
                await ExecDdlAsync(conn, sql);

            var existingColsByTable = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var table in columnsToEnsure.Select(x => x.Table).Distinct())
            {
                var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using var cmd = conn.CreateCommand();
                cmd.CommandText = $"PRAGMA table_info(\"{table}\")";
                using var rdr = await cmd.ExecuteReaderAsync();
                while (await rdr.ReadAsync())
                    set.Add(rdr.GetString(1));
                existingColsByTable[table] = set;
            }
            foreach (var (table, col, _, sqliteType) in columnsToEnsure)
            {
                if (existingColsByTable.TryGetValue(table, out var cols) && cols.Count > 0 && !cols.Contains(col))
                {
                    await ExecDdlAsync(conn, $"""ALTER TABLE "{table}" ADD COLUMN "{col}" {sqliteType}""");
                }
            }
        }
    }
}
