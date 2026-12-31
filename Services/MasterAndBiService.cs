using Microsoft.EntityFrameworkCore;
using MiniForm.Data;
using MiniForm.Models;

namespace MiniForm.Services;

public record FormCategoryDto(string Code, string Name, string? ColorHex, int DefaultSlaHours = 24, int RetentionDays = 1825, int SortOrder = 0, bool IsActive = true);
public record OrgUnitDto(string UnitCode, string UnitName, string UnitType, string? CostCenterCode, string? ManagerEmail, decimal MonthlyBudgetLimitVnd, bool IsActive = true, string? Address = null, string? LegalEntityName = null, string? TaxCode = null, string? LegalRepresentative = null, string? NetworkCode = null);
public record WorkflowStepDto(int StepNo, string StepName, string ApproverType, string ApproverTarget, string ApprovalMode = "AnyOne", int SlaHours = 24, bool AllowReturnForFix = true);
public record WorkflowDefDto(string Code, string Name, string RoutingMode, bool AllowSelfApproval, bool ResumeFromReturnedStep, bool IsActive, List<WorkflowStepDto>? Steps = null);
public record SlaPolicyDto(string PolicyCode, string Name, string Priority, int TargetResponseHours, int TargetApprovalHours, int WarnAtPercent = 75, int EscalateAtPercent = 100, string EscalateToRole = "SystemTenantAdmin", string AutoActionOnBreach = "Escalate", bool IsActive = true);
public record OrgDto(string OrgCode, string Name, string? TaxCode, string PlanTier = "Enterprise", int MonthlySubQuota = 10000, bool IsActive = true);
public record LookupDatasetDto(string Code, string Name, string SourceType = "Static", bool IsActive = true);
public record LookupItemDto(string ItemCode, string Label, string? ExtraValue, int SortOrder = 0, bool IsActive = true);
public record DelegationDto(string DelegationCode, string DelegatorEmail, string DelegateeEmail, string Scope, decimal MaxLimitVnd, DateTime ValidFrom, DateTime ValidTo, string? Reason, string Status = "Active");
public record AuthorityMatrixDto(string RuleCode, string ScopeType, long? OrgUnitId, string CurrencyCode, decimal MinAmount, decimal MaxAmount, decimal? MaxDiscountPercent, string RequiredRole, long? WorkflowId, bool RequireDualSign, bool IsActive = true);
public record WebhookEndpointDto(string EndpointCode, string TargetApp, string TargetUrl, string SubscribedEvents, int TimeoutMs = 5000, bool IsActive = true);
public record MemberRoleDto(string UserEmail, string DisplayName, long? OrgUnitId, string RoleName, decimal MaxApprovalLimitVnd, bool IsActive = true);

public interface IMasterAndBiService
{
    Task<object> ListCategoriesAsync(string? q, int page, int pageSize);
    Task<object> UpsertCategoryAsync(long? id, FormCategoryDto dto);
    Task<bool> DeleteCategoryAsync(long id);

    Task<object> ListOrgUnitsAsync(string? q, int page, int pageSize);
    Task<object> UpsertOrgUnitAsync(long? id, OrgUnitDto dto);
    Task<bool> DeleteOrgUnitAsync(long id);

    Task<object> ListWorkflowsAsync(string? q, int page, int pageSize);
    Task<object> UpsertWorkflowAsync(long? id, WorkflowDefDto dto);
    Task<bool> DeleteWorkflowAsync(long id);

    Task<object> ListSlaPoliciesAsync(string? q, int page, int pageSize);
    Task<object> UpsertSlaPolicyAsync(long? id, SlaPolicyDto dto);
    Task<bool> DeleteSlaPolicyAsync(long id);

    Task<object> ListOrgsAsync(string? q, int page, int pageSize, Guid? only = null);
    Task<object> UpsertOrgAsync(Guid? id, OrgDto dto);

    Task<object> ListLookupsAsync(string? q, int page, int pageSize);
    Task<object> AddLookupItemAsync(string code, LookupItemDto dto);

    Task<object> ListDelegationsAsync(string? q, int page, int pageSize);
    Task<object> UpsertDelegationAsync(long? id, DelegationDto dto, string? onlyOwner = null);

    Task<object> ListAuthorityMatricesAsync(string? q, int page, int pageSize);
    Task<object> UpsertAuthorityMatrixAsync(long? id, AuthorityMatrixDto dto);
    Task<bool> DeleteAuthorityMatrixAsync(long id);

    Task<object> ListWebhooksAsync(string? q, int page, int pageSize);
    Task<object> UpsertWebhookAsync(long? id, WebhookEndpointDto dto);
    Task<bool> DeleteWebhookAsync(long id);
    Task<object?> TestTriggerWebhookAsync(long id);

    Task<object> ListMemberRolesAsync(string? q, int page, int pageSize);
    Task<object> UpsertMemberRoleAsync(long? id, MemberRoleDto dto, string? notSelf = null);
    Task<bool> DeleteMemberRoleAsync(long id, string? notSelf = null);

    Task<object> GetBiReportAsync(DateTime? from = null, DateTime? to = null, long? orgUnitId = null);
}

public sealed class MasterAndBiService(AppDbContext db, ITenantContext tenant) : IMasterAndBiService
{
    private Guid Org => tenant.OrgId;

    private static string MaskKey(string key) =>
        string.IsNullOrEmpty(key) ? "—" : key.Length <= 6 ? "****" : $"{key[..4]}****{key[^2..]}";

    public async Task<object> ListCategoriesAsync(string? q, int page, int pageSize)
    {
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 200);
        var query = db.FormCategories.AsNoTracking().Where(c => c.OrgId == Org);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pat = $"%{q.Trim()}%";
            query = db.Database.IsNpgsql()
                ? query.Where(c => EF.Functions.ILike(c.Code, pat) || EF.Functions.ILike(c.Name, pat))
                : query.Where(c => EF.Functions.Like(c.Code, pat) || EF.Functions.Like(c.Name, pat));
        }
        var totalCount = await query.CountAsync();
        var cats = await query.AsNoTracking().OrderBy(c => c.SortOrder).ThenBy(c => c.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        var counts = await db.DynamicForms.AsNoTracking().Where(f => f.OrgId == Org)
            .GroupBy(f => f.Category)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, StringComparer.OrdinalIgnoreCase);

        var items = cats.Select(c => new
        {
            c.Id, c.Code, c.Name, c.ColorHex, c.DefaultSlaHours, c.RetentionDays, c.SortOrder, c.IsActive, c.CreatedAt,
            formsCount = counts.GetValueOrDefault(c.Name, 0)
        }).ToList();
        return new { totalCount, page, pageSize, items };
    }

    public async Task<object> UpsertCategoryAsync(long? id, FormCategoryDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Code) || string.IsNullOrWhiteSpace(dto.Name))
            throw new InvalidOperationException("Cần nhập Mã và Tên nhóm biểu mẫu.");
        var code = dto.Code.Trim().ToUpperInvariant();
        FormCategory? entity = id.HasValue ? await db.FormCategories.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id.Value) : null;
        if (id.HasValue && entity == null) throw new InvalidOperationException("Không tìm thấy bản ghi cần sửa, có thể đã bị xóa.");
        if (entity == null)
        {
            if (await db.FormCategories.AnyAsync(x => x.OrgId == Org && x.Code == code))
                throw new InvalidOperationException($"Mã nhóm {code} đã tồn tại.");
            entity = new FormCategory { OrgId = Org };
            db.FormCategories.Add(entity);
        }
        entity.Code = code;
        entity.Name = dto.Name.Trim();
        entity.ColorHex = string.IsNullOrWhiteSpace(dto.ColorHex) ? "#4f46e5" : dto.ColorHex.Trim();
        entity.DefaultSlaHours = Math.Max(1, dto.DefaultSlaHours);
        entity.RetentionDays = Math.Max(30, dto.RetentionDays);
        entity.SortOrder = dto.SortOrder;
        entity.IsActive = dto.IsActive;
        await db.SaveChangesAsync();
        return entity;
    }

    public async Task<bool> DeleteCategoryAsync(long id)
    {
        var e = await db.FormCategories.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id);
        if (e == null) return false;
        db.FormCategories.Remove(e);
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<object> ListOrgUnitsAsync(string? q, int page, int pageSize)
    {
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 200);
        var query = db.OrgUnits.AsNoTracking().Where(u => u.OrgId == Org);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pat = $"%{q.Trim()}%";
            query = db.Database.IsNpgsql()
                ? query.Where(u => EF.Functions.ILike(u.UnitCode, pat) || EF.Functions.ILike(u.UnitName, pat) || (u.ManagerEmail != null && EF.Functions.ILike(u.ManagerEmail, pat)))
                : query.Where(u => EF.Functions.Like(u.UnitCode, pat) || EF.Functions.Like(u.UnitName, pat) || (u.ManagerEmail != null && EF.Functions.Like(u.ManagerEmail, pat)));
        }
        var totalCount = await query.CountAsync();
        var units = await query.AsNoTracking().OrderBy(u => u.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        var memberCounts = await db.MemberRoles.AsNoTracking().Where(m => m.OrgId == Org && m.OrgUnitId != null)
            .GroupBy(m => m.OrgUnitId!.Value)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count);
        var items = units.Select(u => new
        {
            u.Id, u.UnitCode, u.UnitName, u.UnitType, u.CostCenterCode, u.ManagerEmail, u.MonthlyBudgetLimitVnd, u.IsActive, u.CreatedAt,
            u.Address, u.LegalEntityName, u.TaxCode, u.LegalRepresentative, u.NetworkCode,
            memberCount = memberCounts.GetValueOrDefault(u.Id, 0)
        }).ToList();
        return new { totalCount, page, pageSize, items };
    }

    public async Task<object> UpsertOrgUnitAsync(long? id, OrgUnitDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.UnitCode) || string.IsNullOrWhiteSpace(dto.UnitName))
            throw new InvalidOperationException("Cần nhập Mã đơn vị và Tên phòng ban/nhóm duyệt.");
        var code = dto.UnitCode.Trim().ToUpperInvariant();
        OrgUnit? entity = id.HasValue ? await db.OrgUnits.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id.Value) : null;
        if (id.HasValue && entity == null) throw new InvalidOperationException("Không tìm thấy bản ghi cần sửa, có thể đã bị xóa.");
        if (entity == null)
        {
            if (await db.OrgUnits.AnyAsync(x => x.OrgId == Org && x.UnitCode == code))
                throw new InvalidOperationException($"Mã đơn vị {code} đã tồn tại.");
            entity = new OrgUnit { OrgId = Org };
            db.OrgUnits.Add(entity);
        }
        entity.UnitCode = code;
        entity.UnitName = dto.UnitName.Trim();
        entity.UnitType = string.IsNullOrWhiteSpace(dto.UnitType) ? "Department" : dto.UnitType.Trim();
        entity.CostCenterCode = dto.CostCenterCode?.Trim();
        entity.ManagerEmail = dto.ManagerEmail?.Trim();
        entity.MonthlyBudgetLimitVnd = Math.Max(0, dto.MonthlyBudgetLimitVnd);
        entity.Address = dto.Address?.Trim();
        entity.LegalEntityName = dto.LegalEntityName?.Trim();
        entity.TaxCode = dto.TaxCode?.Trim();
        entity.LegalRepresentative = dto.LegalRepresentative?.Trim();
        entity.NetworkCode = dto.NetworkCode?.Trim();
        entity.IsActive = dto.IsActive;
        await db.SaveChangesAsync();
        return entity;
    }

    public async Task<bool> DeleteOrgUnitAsync(long id)
    {
        var e = await db.OrgUnits.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id);
        if (e == null) return false;
        db.OrgUnits.Remove(e);
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<object> ListWorkflowsAsync(string? q, int page, int pageSize)
    {
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 200);
        var query = db.WorkflowDefinitions.AsNoTracking().Where(w => w.OrgId == Org);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pat = $"%{q.Trim()}%";
            query = db.Database.IsNpgsql()
                ? query.Where(w => EF.Functions.ILike(w.Code, pat) || EF.Functions.ILike(w.Name, pat))
                : query.Where(w => EF.Functions.Like(w.Code, pat) || EF.Functions.Like(w.Name, pat));
        }
        var totalCount = await query.CountAsync();
        var wfs = await query.AsNoTracking().OrderBy(w => w.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        var steps = await db.WorkflowSteps.AsNoTracking().Where(s => s.OrgId == Org).OrderBy(s => s.StepNo).ToListAsync();
        var formCounts = await db.DynamicForms.AsNoTracking().Where(f => f.OrgId == Org && f.DefaultWorkflowId != null)
            .GroupBy(f => f.DefaultWorkflowId!.Value).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count);

        var items = wfs.Select(w =>
        {
            var wSteps = steps.Where(s => s.WorkflowId == w.Id).ToList();
            return new
            {
                w.Id, w.Code, w.Name, w.RoutingMode, w.AllowSelfApproval, w.ResumeFromReturnedStep, w.IsActive, w.CreatedAt,
                stepsCount = wSteps.Count,
                appliedFormsCount = formCounts.GetValueOrDefault(w.Id, 0),
                steps = wSteps
            };
        }).ToList();
        return new { totalCount, page, pageSize, items };
    }

    public async Task<object> UpsertWorkflowAsync(long? id, WorkflowDefDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Code) || string.IsNullOrWhiteSpace(dto.Name))
            throw new InvalidOperationException("Cần nhập Mã quy trình và Tên quy trình.");
        var code = dto.Code.Trim().ToUpperInvariant();
        WorkflowDefinition? wf = id.HasValue ? await db.WorkflowDefinitions.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id.Value) : null;
        if (id.HasValue && wf == null) throw new InvalidOperationException("Không tìm thấy bản ghi cần sửa, có thể đã bị xóa.");
        if (wf == null)
        {
            if (await db.WorkflowDefinitions.AnyAsync(x => x.OrgId == Org && x.Code == code))
                throw new InvalidOperationException($"Mã quy trình {code} đã tồn tại.");
            wf = new WorkflowDefinition { OrgId = Org };
            db.WorkflowDefinitions.Add(wf);
        }
        wf.Code = code;
        wf.Name = dto.Name.Trim();
        wf.RoutingMode = string.IsNullOrWhiteSpace(dto.RoutingMode) ? "Sequential" : dto.RoutingMode.Trim();
        wf.AllowSelfApproval = dto.AllowSelfApproval;
        wf.ResumeFromReturnedStep = dto.ResumeFromReturnedStep;
        wf.IsActive = dto.IsActive;
        await db.SaveChangesAsync();

        if (dto.Steps != null && dto.Steps.Count > 0)
        {
            var oldSteps = await db.WorkflowSteps.Where(s => s.WorkflowId == wf.Id).ToListAsync();
            db.WorkflowSteps.RemoveRange(oldSteps);
            int idx = 1;
            foreach (var st in dto.Steps)
            {
                db.WorkflowSteps.Add(new WorkflowStep
                {
                    OrgId = Org,
                    WorkflowId = wf.Id,
                    StepNo = st.StepNo > 0 ? st.StepNo : idx,
                    StepName = st.StepName.Trim(),
                    ApproverType = string.IsNullOrWhiteSpace(st.ApproverType) ? "Role" : st.ApproverType.Trim(),
                    ApproverTarget = st.ApproverTarget.Trim(),
                    ApprovalMode = string.IsNullOrWhiteSpace(st.ApprovalMode) ? "AnyOne" : st.ApprovalMode.Trim(),
                    SlaHours = Math.Max(1, st.SlaHours),
                    AllowReturnForFix = st.AllowReturnForFix
                });
                idx++;
            }
            await db.SaveChangesAsync();
        }
        var savedSteps = await db.WorkflowSteps.AsNoTracking().Where(s => s.WorkflowId == wf.Id).OrderBy(s => s.StepNo).ToListAsync();
        return new { wf.Id, wf.Code, wf.Name, wf.RoutingMode, wf.AllowSelfApproval, wf.ResumeFromReturnedStep, wf.IsActive, steps = savedSteps };
    }

    public async Task<bool> DeleteWorkflowAsync(long id)
    {
        var wf = await db.WorkflowDefinitions.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id);
        if (wf == null) return false;
        var steps = await db.WorkflowSteps.Where(s => s.WorkflowId == wf.Id).ToListAsync();
        db.WorkflowSteps.RemoveRange(steps);
        db.WorkflowDefinitions.Remove(wf);
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<object> ListSlaPoliciesAsync(string? q, int page, int pageSize)
    {
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 200);
        var query = db.SlaPolicies.AsNoTracking().Where(s => s.OrgId == Org);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pat = $"%{q.Trim()}%";
            query = db.Database.IsNpgsql()
                ? query.Where(s => EF.Functions.ILike(s.PolicyCode, pat) || EF.Functions.ILike(s.Name, pat) || EF.Functions.ILike(s.Priority, pat))
                : query.Where(s => EF.Functions.Like(s.PolicyCode, pat) || EF.Functions.Like(s.Name, pat) || EF.Functions.Like(s.Priority, pat));
        }
        var totalCount = await query.CountAsync();
        var items = await query.AsNoTracking().OrderBy(s => s.TargetApprovalHours).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        return new { totalCount, page, pageSize, items };
    }

    public async Task<object> UpsertSlaPolicyAsync(long? id, SlaPolicyDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.PolicyCode) || string.IsNullOrWhiteSpace(dto.Name))
            throw new InvalidOperationException("Cần nhập Mã và Tên chính sách SLA.");
        var code = dto.PolicyCode.Trim().ToUpperInvariant();
        SlaPolicy? entity = id.HasValue ? await db.SlaPolicies.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id.Value) : null;
        if (id.HasValue && entity == null) throw new InvalidOperationException("Không tìm thấy bản ghi cần sửa, có thể đã bị xóa.");
        if (entity == null)
        {
            if (await db.SlaPolicies.AnyAsync(x => x.OrgId == Org && x.PolicyCode == code))
                throw new InvalidOperationException($"Mã SLA {code} đã tồn tại.");
            entity = new SlaPolicy { OrgId = Org };
            db.SlaPolicies.Add(entity);
        }
        entity.PolicyCode = code;
        entity.Name = dto.Name.Trim();
        entity.Priority = string.IsNullOrWhiteSpace(dto.Priority) ? "Normal" : dto.Priority.Trim();
        entity.TargetResponseHours = Math.Max(1, dto.TargetResponseHours);
        entity.TargetApprovalHours = Math.Max(1, dto.TargetApprovalHours);
        entity.WarnAtPercent = Math.Clamp(dto.WarnAtPercent, 10, 99);
        entity.EscalateAtPercent = Math.Clamp(dto.EscalateAtPercent, 50, 200);
        entity.EscalateToRole = string.IsNullOrWhiteSpace(dto.EscalateToRole) ? "SystemTenantAdmin" : dto.EscalateToRole.Trim();
        entity.AutoActionOnBreach = string.IsNullOrWhiteSpace(dto.AutoActionOnBreach) ? "Escalate" : dto.AutoActionOnBreach.Trim();
        entity.IsActive = dto.IsActive;
        await db.SaveChangesAsync();
        return entity;
    }

    public async Task<bool> DeleteSlaPolicyAsync(long id)
    {
        var e = await db.SlaPolicies.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id);
        if (e == null) return false;
        db.SlaPolicies.Remove(e);
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<object> ListOrgsAsync(string? q, int page, int pageSize, Guid? only = null)
    {
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 200);
        var query = db.Orgs.AsNoTracking().Where(o => only == null || o.Id == only);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pat = $"%{q.Trim()}%";
            query = db.Database.IsNpgsql()
                ? query.Where(o => EF.Functions.ILike(o.Name, pat) || EF.Functions.ILike(o.OrgCode, pat))
                : query.Where(o => EF.Functions.Like(o.Name, pat) || EF.Functions.Like(o.OrgCode, pat));
        }
        var totalCount = await query.CountAsync();
        var orgs = await query.AsNoTracking().OrderBy(o => o.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        var formCounts = await db.DynamicForms.AsNoTracking().GroupBy(f => f.OrgId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
        var subCounts = await db.FormSubmissions.AsNoTracking().GroupBy(s => s.OrgId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);

        var items = orgs.Select(o => new
        {
            o.Id, o.OrgCode, o.Name, o.TaxCode, o.PlanTier, o.MonthlySubQuota, o.IsActive, o.CreatedAt,
            apiKeyMasked = MaskKey(o.ApiKey),
            current = o.Id == Org,
            activeFormsCount = formCounts.GetValueOrDefault(o.Id, 0),
            submissionsCount = subCounts.GetValueOrDefault(o.Id, 0)
        }).ToList();
        return new { currentOrgId = Org, totalCount, page, pageSize, items };
    }

    public async Task<object> UpsertOrgAsync(Guid? id, OrgDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name)) throw new InvalidOperationException("Cần nhập Tên tổ chức.");
        Org? entity = id.HasValue ? await db.Orgs.FirstOrDefaultAsync(x => x.Id == id.Value) : null;
        if (entity == null)
        {
            entity = new Org
            {
                OrgCode = string.IsNullOrWhiteSpace(dto.OrgCode) ? "ORG-" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant() : dto.OrgCode.Trim().ToUpperInvariant(),
                ApiKey = "frm_" + Guid.NewGuid().ToString("N")[..20]
            };
            db.Orgs.Add(entity);
        }
        else if (!string.IsNullOrWhiteSpace(dto.OrgCode))
        {
            entity.OrgCode = dto.OrgCode.Trim().ToUpperInvariant();
        }
        entity.Name = dto.Name.Trim();
        entity.TaxCode = dto.TaxCode?.Trim();
        entity.PlanTier = string.IsNullOrWhiteSpace(dto.PlanTier) ? "Enterprise" : dto.PlanTier.Trim();
        entity.MonthlySubQuota = Math.Max(100, dto.MonthlySubQuota);
        entity.IsActive = dto.IsActive;
        await db.SaveChangesAsync();
        return new { entity.Id, entity.OrgCode, entity.Name, entity.TaxCode, entity.PlanTier, entity.MonthlySubQuota, entity.IsActive, apiKeyMasked = MaskKey(entity.ApiKey) };
    }

    public async Task<object> ListLookupsAsync(string? q, int page, int pageSize)
    {
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 200);
        var query = db.LookupDatasets.AsNoTracking().Where(d => d.OrgId == Org);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pat = $"%{q.Trim()}%";
            query = db.Database.IsNpgsql()
                ? query.Where(d => EF.Functions.ILike(d.Code, pat) || EF.Functions.ILike(d.Name, pat))
                : query.Where(d => EF.Functions.Like(d.Code, pat) || EF.Functions.Like(d.Name, pat));
        }
        var totalCount = await query.CountAsync();
        var datasets = await query.AsNoTracking().OrderBy(d => d.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        var itemsAll = await db.LookupItems.AsNoTracking().Where(i => i.OrgId == Org).OrderBy(i => i.SortOrder).ToListAsync();
        var items = datasets.Select(d => new
        {
            d.Id, d.Code, d.Name, d.SourceType, d.IsActive, d.UpdatedAt,
            items = itemsAll.Where(i => i.DatasetId == d.Id).ToList()
        }).ToList();
        return new { totalCount, page, pageSize, items };
    }

    public async Task<object> AddLookupItemAsync(string code, LookupItemDto dto)
    {
        var ds = await db.LookupDatasets.FirstOrDefaultAsync(d => d.OrgId == Org && d.Code == code.Trim().ToUpperInvariant());
        if (ds == null) throw new InvalidOperationException($"Không tìm thấy từ điển {code}.");
        if (string.IsNullOrWhiteSpace(dto.ItemCode) || string.IsNullOrWhiteSpace(dto.Label)) throw new InvalidOperationException("Cần nhập mã và tên mục.");
        var itemCode = dto.ItemCode.Trim().ToUpperInvariant();
        if (await db.LookupItems.AnyAsync(i => i.OrgId == Org && i.DatasetId == ds.Id && i.ItemCode == itemCode)) throw new InvalidOperationException($"Mã {itemCode} đã có trong từ điển này.");
        var item = new LookupItem
        {
            OrgId = Org, DatasetId = ds.Id, ItemCode = dto.ItemCode.Trim().ToUpperInvariant(),
            Label = dto.Label.Trim(), ExtraValue = dto.ExtraValue?.Trim(), SortOrder = dto.SortOrder, IsActive = dto.IsActive
        };
        db.LookupItems.Add(item);
        ds.UpdatedAt = DateTime.Now;
        await db.SaveChangesAsync();
        return item;
    }

    public async Task<object> ListDelegationsAsync(string? q, int page, int pageSize)
    {
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 200);
        var query = db.ApprovalDelegations.AsNoTracking().Where(d => d.OrgId == Org);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pat = $"%{q.Trim()}%";
            query = db.Database.IsNpgsql()
                ? query.Where(d => EF.Functions.ILike(d.DelegationCode, pat) || EF.Functions.ILike(d.DelegatorEmail, pat) || EF.Functions.ILike(d.DelegateeEmail, pat))
                : query.Where(d => EF.Functions.Like(d.DelegationCode, pat) || EF.Functions.Like(d.DelegatorEmail, pat) || EF.Functions.Like(d.DelegateeEmail, pat));
        }
        var totalCount = await query.CountAsync();
        var items = await query.AsNoTracking().OrderByDescending(d => d.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        return new { totalCount, page, pageSize, items };
    }

    public async Task<object> UpsertDelegationAsync(long? id, DelegationDto dto, string? onlyOwner = null)
    {
        if (string.IsNullOrWhiteSpace(dto.DelegatorEmail) || string.IsNullOrWhiteSpace(dto.DelegateeEmail))
            throw new InvalidOperationException("Cần nhập Email người ủy quyền và người nhận ủy quyền.");
        ApprovalDelegation? entity = id.HasValue ? await db.ApprovalDelegations.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id.Value) : null;
        if (id.HasValue && entity == null) throw new InvalidOperationException("Không tìm thấy bản ghi cần sửa, có thể đã bị xóa.");
        // Nhân viên thường chỉ được ủy quyền việc của chính mình, không tự nhận quyền của người khác.
        if (onlyOwner != null && (!dto.DelegatorEmail.Trim().Equals(onlyOwner, StringComparison.OrdinalIgnoreCase) || (entity != null && !entity.DelegatorEmail.Equals(onlyOwner, StringComparison.OrdinalIgnoreCase))))
            throw new InvalidOperationException("Bạn chỉ được ủy quyền việc duyệt của chính mình. Nhờ quản lý lập ủy quyền cho người khác.");
        if (entity == null)
        {
            entity = new ApprovalDelegation
            {
                OrgId = Org,
                DelegationCode = string.IsNullOrWhiteSpace(dto.DelegationCode) ? "DEL-" + DateTime.Now.ToString("yyyyMMdd-HHmm") : dto.DelegationCode.Trim().ToUpperInvariant()
            };
            db.ApprovalDelegations.Add(entity);
        }
        entity.DelegatorEmail = dto.DelegatorEmail.Trim();
        entity.DelegateeEmail = dto.DelegateeEmail.Trim();
        entity.Scope = string.IsNullOrWhiteSpace(dto.Scope) ? "All" : dto.Scope.Trim();
        entity.MaxLimitVnd = dto.MaxLimitVnd;
        entity.ValidFrom = dto.ValidFrom;
        entity.ValidTo = dto.ValidTo;
        entity.Reason = dto.Reason?.Trim();
        entity.Status = string.IsNullOrWhiteSpace(dto.Status) ? "Active" : dto.Status.Trim();
        await db.SaveChangesAsync();
        return entity;
    }

    public async Task<object> ListAuthorityMatricesAsync(string? q, int page, int pageSize)
    {
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 200);
        var query = db.AuthorityMatrices.AsNoTracking().Where(m => m.OrgId == Org);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pat = $"%{q.Trim()}%";
            query = db.Database.IsNpgsql()
                ? query.Where(m => EF.Functions.ILike(m.RuleCode, pat) || EF.Functions.ILike(m.ScopeType, pat) || EF.Functions.ILike(m.RequiredRole, pat))
                : query.Where(m => EF.Functions.Like(m.RuleCode, pat) || EF.Functions.Like(m.ScopeType, pat) || EF.Functions.Like(m.RequiredRole, pat));
        }
        var totalCount = await query.CountAsync();
        var list = await query.AsNoTracking().OrderBy(m => (double)m.MinAmount).ThenBy(m => m.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        var units = await db.OrgUnits.AsNoTracking().Where(u => u.OrgId == Org).ToDictionaryAsync(u => u.Id, u => u.UnitName);
        var wfs = await db.WorkflowDefinitions.AsNoTracking().Where(w => w.OrgId == Org).ToDictionaryAsync(w => w.Id, w => w.Name);
        var items = list.Select(m => new
        {
            m.Id, m.RuleCode, m.ScopeType, m.OrgUnitId,
            orgUnitName = m.OrgUnitId.HasValue && units.TryGetValue(m.OrgUnitId.Value, out var un) ? un : "Toàn công ty",
            m.CurrencyCode, m.MinAmount, m.MaxAmount, m.MaxDiscountPercent, m.RequiredRole,
            m.WorkflowId,
            workflowName = m.WorkflowId.HasValue && wfs.TryGetValue(m.WorkflowId.Value, out var wn) ? wn : "Mặc định biểu mẫu",
            m.RequireDualSign, m.IsActive
        }).ToList();
        return new { totalCount, page, pageSize, items };
    }

    public async Task<object> UpsertAuthorityMatrixAsync(long? id, AuthorityMatrixDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.RuleCode)) throw new InvalidOperationException("Cần nhập Mã quy tắc thẩm quyền.");
        var code = dto.RuleCode.Trim().ToUpperInvariant();
        ApprovalAuthorityMatrix? entity = id.HasValue ? await db.AuthorityMatrices.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id.Value) : null;
        if (id.HasValue && entity == null) throw new InvalidOperationException("Không tìm thấy bản ghi cần sửa, có thể đã bị xóa.");
        if (entity == null)
        {
            if (await db.AuthorityMatrices.AnyAsync(x => x.OrgId == Org && x.RuleCode == code))
                throw new InvalidOperationException($"Mã quy tắc {code} đã tồn tại.");
            entity = new ApprovalAuthorityMatrix { OrgId = Org };
            db.AuthorityMatrices.Add(entity);
        }
        entity.RuleCode = code;
        entity.ScopeType = string.IsNullOrWhiteSpace(dto.ScopeType) ? "Expense" : dto.ScopeType.Trim();
        entity.OrgUnitId = dto.OrgUnitId;
        entity.CurrencyCode = string.IsNullOrWhiteSpace(dto.CurrencyCode) ? "VND" : dto.CurrencyCode.Trim().ToUpperInvariant();
        entity.MinAmount = Math.Max(0m, dto.MinAmount);
        entity.MaxAmount = Math.Max(0m, dto.MaxAmount);
        entity.MaxDiscountPercent = dto.MaxDiscountPercent;
        entity.RequiredRole = string.IsNullOrWhiteSpace(dto.RequiredRole) ? "DepartmentApprover" : dto.RequiredRole.Trim();
        entity.WorkflowId = dto.WorkflowId;
        entity.RequireDualSign = dto.RequireDualSign;
        entity.IsActive = dto.IsActive;
        await db.SaveChangesAsync();
        return entity;
    }

    public async Task<bool> DeleteAuthorityMatrixAsync(long id)
    {
        var e = await db.AuthorityMatrices.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id);
        if (e == null) return false;
        db.AuthorityMatrices.Remove(e);
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<object> ListWebhooksAsync(string? q, int page, int pageSize)
    {
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 200);
        var query = db.WebhookEndpoints.AsNoTracking().Where(w => w.OrgId == Org);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pat = $"%{q.Trim()}%";
            query = db.Database.IsNpgsql()
                ? query.Where(w => EF.Functions.ILike(w.EndpointCode, pat) || EF.Functions.ILike(w.TargetApp, pat) || EF.Functions.ILike(w.TargetUrl, pat))
                : query.Where(w => EF.Functions.Like(w.EndpointCode, pat) || EF.Functions.Like(w.TargetApp, pat) || EF.Functions.Like(w.TargetUrl, pat));
        }
        var totalCount = await query.CountAsync();
        var items = await query.AsNoTracking().OrderBy(w => w.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        return new { totalCount, page, pageSize, items };
    }

    public async Task<object> UpsertWebhookAsync(long? id, WebhookEndpointDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.EndpointCode) || string.IsNullOrWhiteSpace(dto.TargetUrl))
            throw new InvalidOperationException("Cần nhập Mã Webhook và Target URL.");
        if (await WebhookUrlRules.RejectReasonAsync(dto.TargetUrl) is { } reject) throw new InvalidOperationException(reject);
        var code = dto.EndpointCode.Trim().ToUpperInvariant();
        WebhookEndpoint? entity = id.HasValue ? await db.WebhookEndpoints.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id.Value) : null;
        if (id.HasValue && entity == null) throw new InvalidOperationException("Không tìm thấy bản ghi cần sửa, có thể đã bị xóa.");
        if (entity == null)
        {
            if (await db.WebhookEndpoints.AnyAsync(x => x.OrgId == Org && x.EndpointCode == code))
                throw new InvalidOperationException($"Mã Webhook {code} đã tồn tại.");
            entity = new WebhookEndpoint { OrgId = Org };
            db.WebhookEndpoints.Add(entity);
        }
        entity.EndpointCode = code;
        entity.TargetApp = string.IsNullOrWhiteSpace(dto.TargetApp) ? "MiniIntegration" : dto.TargetApp.Trim();
        entity.TargetUrl = dto.TargetUrl.Trim();
        entity.SubscribedEvents = string.IsNullOrWhiteSpace(dto.SubscribedEvents) ? "submission.approved,submission.voided" : dto.SubscribedEvents.Trim();
        entity.TimeoutMs = Math.Clamp(dto.TimeoutMs, 500, 30000);
        entity.IsActive = dto.IsActive;
        await db.SaveChangesAsync();
        return entity;
    }

    public async Task<bool> DeleteWebhookAsync(long id)
    {
        var e = await db.WebhookEndpoints.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id);
        if (e == null) return false;
        db.WebhookEndpoints.Remove(e);
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<object?> TestTriggerWebhookAsync(long id)
    {
        var w = await db.WebhookEndpoints.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id);
        if (w == null) return null;
        // Chưa có bộ gửi thật nên không được cộng tỷ lệ thành công hay ghi giờ gọi.
        return new { ok = true, simulated = true, w.Id, w.EndpointCode, w.TargetUrl, w.LastTriggeredAt, w.SuccessRatePct, message = $"Chưa gửi gì tới {w.TargetApp}: MiniForm mới lưu cấu hình, chưa có bộ gửi webhook." };
    }

    public async Task<object> ListMemberRolesAsync(string? q, int page, int pageSize)
    {
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 200);
        var query = db.MemberRoles.AsNoTracking().Where(m => m.OrgId == Org);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pat = $"%{q.Trim()}%";
            query = db.Database.IsNpgsql()
                ? query.Where(m => EF.Functions.ILike(m.UserEmail, pat) || EF.Functions.ILike(m.DisplayName, pat) || EF.Functions.ILike(m.RoleName, pat))
                : query.Where(m => EF.Functions.Like(m.UserEmail, pat) || EF.Functions.Like(m.DisplayName, pat) || EF.Functions.Like(m.RoleName, pat));
        }
        var totalCount = await query.CountAsync();
        var list = await query.AsNoTracking().OrderByDescending(m => (double)m.MaxApprovalLimitVnd).ThenBy(m => m.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        var units = await db.OrgUnits.AsNoTracking().Where(u => u.OrgId == Org).ToDictionaryAsync(u => u.Id, u => u.UnitName);
        var items = list.Select(m => new
        {
            m.Id, m.UserEmail, m.DisplayName, m.OrgUnitId,
            orgUnitName = m.OrgUnitId.HasValue && units.TryGetValue(m.OrgUnitId.Value, out var un) ? un : "Toàn công ty",
            m.RoleName, m.MaxApprovalLimitVnd, m.IsActive, m.LastLoginAt
        }).ToList();
        return new { totalCount, page, pageSize, items };
    }

    public async Task<object> UpsertMemberRoleAsync(long? id, MemberRoleDto dto, string? notSelf = null)
    {
        if (string.IsNullOrWhiteSpace(dto.UserEmail) || string.IsNullOrWhiteSpace(dto.DisplayName))
            throw new InvalidOperationException("Cần nhập Email và Họ tên thành viên.");
        var email = dto.UserEmail.Trim().ToLowerInvariant();
        TenantMemberRole? entity = id.HasValue ? await db.MemberRoles.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id.Value) : null;
        if (id.HasValue && entity == null) throw new InvalidOperationException("Không tìm thấy thành viên cần sửa.");
        if (notSelf != null && (email.Equals(notSelf, StringComparison.OrdinalIgnoreCase) || entity?.UserEmail.Equals(notSelf, StringComparison.OrdinalIgnoreCase) == true)) throw new InvalidOperationException("Bạn không được tự sửa vai trò và hạn mức duyệt của chính mình. Nhờ quản trị viên.");
        if (await db.MemberRoles.AnyAsync(x => x.OrgId == Org && x.UserEmail == email && x.Id != (id ?? 0)))
            throw new InvalidOperationException($"Email {email} đã có trong phân quyền.");
        if (entity == null)
        {
            entity = new TenantMemberRole { OrgId = Org };
            db.MemberRoles.Add(entity);
        }
        entity.UserEmail = email;
        entity.DisplayName = dto.DisplayName.Trim();
        entity.OrgUnitId = dto.OrgUnitId;
        entity.RoleName = string.IsNullOrWhiteSpace(dto.RoleName) ? "DepartmentApprover" : dto.RoleName.Trim();
        entity.MaxApprovalLimitVnd = Math.Max(0m, dto.MaxApprovalLimitVnd);
        entity.IsActive = dto.IsActive;
        await db.SaveChangesAsync();
        return entity;
    }

    public async Task<bool> DeleteMemberRoleAsync(long id, string? notSelf = null)
    {
        var e = await db.MemberRoles.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id);
        if (e == null) return false;
        if (notSelf != null && e.UserEmail.Equals(notSelf, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Bạn không được tự sửa vai trò và hạn mức duyệt của chính mình. Nhờ quản trị viên.");
        db.MemberRoles.Remove(e);
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<object> GetBiReportAsync(DateTime? from = null, DateTime? to = null, long? orgUnitId = null)
    {
        var forms = await db.DynamicForms.AsNoTracking().Where(f => f.OrgId == Org).ToListAsync();
        var subsQuery = db.FormSubmissions.AsNoTracking().Where(s => s.OrgId == Org);
        if (from.HasValue) subsQuery = subsQuery.Where(s => s.SubmittedAt >= from.Value);
        if (to.HasValue)
        {
            if (to.Value.TimeOfDay == TimeSpan.Zero)
            {
                var toExclusive = to.Value.Date.AddDays(1);
                subsQuery = subsQuery.Where(s => s.SubmittedAt < toExclusive);
            }
            else
            {
                subsQuery = subsQuery.Where(s => s.SubmittedAt <= to.Value);
            }
        }
        if (orgUnitId.HasValue) subsQuery = subsQuery.Where(s => s.OrgUnitId == orgUnitId.Value);

        var subs = await subsQuery.AsNoTracking().ToListAsync();
        var subIds = subs.Select(s => s.Id).ToHashSet();
        var tasks = (await db.ApprovalTasks.AsNoTracking().Where(t => t.OrgId == Org).ToListAsync()).Where(t => subIds.Contains(t.SubmissionId)).ToList();
        var members = await db.MemberRoles.AsNoTracking().Where(m => m.OrgId == Org).ToDictionaryAsync(m => m.UserEmail, m => m.DisplayName, StringComparer.OrdinalIgnoreCase);
        var workflows = await db.WorkflowDefinitions.AsNoTracking().Where(w => w.OrgId == Org).ToDictionaryAsync(w => w.Id, w => w.Name);
        var formMap = forms.ToDictionary(f => f.Id);

        var volumeByForm = forms.Select(f =>
        {
            var fs = subs.Where(s => s.FormId == f.Id).ToList();
            return new
            {
                formId = f.Id,
                formCode = f.Code,
                title = f.Title,
                category = f.Category,
                total = fs.Count,
                approved = fs.Count(s => s.Status == "Approved"),
                pending = fs.Count(s => FormService.IsActivePending(s.Status)),
                rejected = fs.Count(s => s.Status == "Rejected")
            };
        }).OrderByDescending(x => x.total).ToList();

        var completed = subs.Where(s => s.Status is "Approved" or "Rejected" && s.ReviewedAt.HasValue).ToList();
        double avgEndToEndTatHours = completed.Count > 0
            ? Math.Round(completed.Average(s => Math.Max(0.2, (s.ReviewedAt!.Value - s.SubmittedAt).TotalHours)), 1)
            : 0;
        var withFirstAction = subs.Where(s => s.FirstActionAt.HasValue).ToList();
        double avgFirstResponseHours = withFirstAction.Count > 0
            ? Math.Round(withFirstAction.Average(s => Math.Max(0.1, (s.FirstActionAt!.Value - s.SubmittedAt).TotalHours)), 1)
            : 0;

        int slaCompliantCount = completed.Count(s => !s.DueAt.HasValue || s.ReviewedAt!.Value <= s.DueAt.Value);
        double slaComplianceRate = completed.Count > 0 ? Math.Round(slaCompliantCount * 100.0 / completed.Count, 1) : 100.0;
        int breachedActive = subs.Count(s => s.Status == "Escalated" || (FormService.IsReviewableStatus(s.Status) && s.DueAt.HasValue && DateTime.Now > s.DueAt.Value));
        double slaBreachRate = subs.Count > 0 ? Math.Round(breachedActive * 100.0 / subs.Count, 1) : 0;

        // Aging buckets for active/overdue backlog
        var activeSubs = subs.Where(s => FormService.IsActivePending(s.Status)).ToList();
        var now = DateTime.Now;
        var agingBuckets = new[]
        {
            new { bucket = "< 4 giờ", count = activeSubs.Count(s => (now - s.SubmittedAt).TotalHours < 4) },
            new { bucket = "4 – 24 giờ", count = activeSubs.Count(s => { var h = (now - s.SubmittedAt).TotalHours; return h >= 4 && h < 24; }) },
            new { bucket = "24 – 72 giờ", count = activeSubs.Count(s => { var h = (now - s.SubmittedAt).TotalHours; return h >= 24 && h < 72; }) },
            new { bucket = "> 72 giờ", count = activeSubs.Count(s => (now - s.SubmittedAt).TotalHours >= 72) }
        };

        // Bottleneck Approver Analysis
        var approverGroups = tasks
            .GroupBy(t => string.IsNullOrWhiteSpace(t.ActedBy) ? t.AssignedTo : t.ActedBy!, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var list = g.ToList();
                var acted = list.Where(t => t.ActedAt.HasValue).ToList();
                double avgStepTat = acted.Count > 0 ? Math.Round(acted.Average(t => Math.Max(0.1, (t.ActedAt!.Value - t.CreatedAt).TotalHours)), 1) : 0;
                int pendingCnt = list.Count(t => t.Status is "Pending" or "Escalated");
                int escalatedCnt = list.Count(t => t.Status == "Escalated" || (t.Status == "Pending" && t.DueAt.HasValue && now > t.DueAt.Value));
                return new
                {
                    approverEmail = g.Key,
                    displayName = members.TryGetValue(g.Key, out var dn) ? dn : g.Key,
                    pendingQueue = pendingCnt,
                    approvedCount = list.Count(t => t.Status == "Approved"),
                    returnedCount = list.Count(t => t.Status == "Returned"),
                    rejectedCount = list.Count(t => t.Status == "Rejected"),
                    escalatedOrOverdue = escalatedCnt,
                    avgStepTatHours = avgStepTat,
                    slaBreachPct = list.Count > 0 ? Math.Round(escalatedCnt * 100.0 / list.Count, 1) : 0
                };
            })
            .OrderByDescending(x => x.pendingQueue + x.escalatedOrOverdue)
            .ThenByDescending(x => x.avgStepTatHours)
            .ToList();

        decimal totalRequestedVnd = subs.Sum(s => s.NormalizedAmountVnd ?? 0m);
        decimal approvedExposureVnd = subs.Where(s => s.Status == "Approved").Sum(s => s.NormalizedAmountVnd ?? 0m);
        decimal pendingExposureVnd = activeSubs.Sum(s => s.NormalizedAmountVnd ?? 0m);
        decimal rejectedSavingsVnd = subs.Where(s => s.Status == "Rejected").Sum(s => s.NormalizedAmountVnd ?? 0m);

        int firstPassApproved = subs.Count(s => s.Status == "Approved" && s.ResubmitCount == 0);
        int totalApproved = subs.Count(s => s.Status == "Approved");
        double firstPassYieldPct = totalApproved > 0 ? Math.Round(firstPassApproved * 100.0 / totalApproved, 1) : 100.0;

        // SLA Completion Rate by Category & Workflow
        var slaByCategory = subs
            .GroupBy(s => formMap.TryGetValue(s.FormId, out var fm) ? fm.Category : "Khác")
            .Select(g =>
            {
                var list = g.ToList();
                var comp = list.Where(s => s.Status is "Approved" or "Rejected" && s.ReviewedAt.HasValue).ToList();
                int okCnt = comp.Count(s => !s.DueAt.HasValue || s.ReviewedAt!.Value <= s.DueAt.Value);
                int breach = list.Count(s => s.Status == "Escalated" || (FormService.IsReviewableStatus(s.Status) && s.DueAt.HasValue && now > s.DueAt.Value));
                return new
                {
                    category = g.Key,
                    total = list.Count,
                    completedCount = comp.Count,
                    breachedCount = breach,
                    slaCompletionRate = comp.Count > 0 ? Math.Round(okCnt * 100.0 / comp.Count, 1) : 100.0,
                    avgTatHours = comp.Count > 0 ? Math.Round(comp.Average(s => Math.Max(0.2, (s.ReviewedAt!.Value - s.SubmittedAt).TotalHours)), 1) : 0.0
                };
            })
            .OrderByDescending(x => x.total)
            .ToList();

        var slaByWorkflow = subs
            .GroupBy(s => s.WorkflowId ?? 0)
            .Select(g =>
            {
                var list = g.ToList();
                var comp = list.Where(s => s.Status is "Approved" or "Rejected" && s.ReviewedAt.HasValue).ToList();
                int okCnt = comp.Count(s => !s.DueAt.HasValue || s.ReviewedAt!.Value <= s.DueAt.Value);
                return new
                {
                    workflowId = g.Key,
                    workflowName = g.Key > 0 && workflows.TryGetValue(g.Key, out var wn) ? wn : "1 cấp mặc định",
                    total = list.Count,
                    completedCount = comp.Count,
                    slaCompletionRate = comp.Count > 0 ? Math.Round(okCnt * 100.0 / comp.Count, 1) : 100.0,
                    avgTatHours = comp.Count > 0 ? Math.Round(comp.Average(s => Math.Max(0.2, (s.ReviewedAt!.Value - s.SubmittedAt).TotalHours)), 1) : 0.0
                };
            })
            .OrderByDescending(x => x.total)
            .ToList();

        // Rejection / Return-for-Revision Pareto root causes
        var retOrRej = subs.Where(s => s.Status is "Rejected" or "ReturnedForRevision" or "Voided").ToList();
        var rejectionPareto = retOrRej
            .GroupBy(s =>
            {
                var reason = string.IsNullOrWhiteSpace(s.ReviewNote) ? (s.VoidReason ?? (s.Status == "ReturnedForRevision" ? "Thiếu chứng từ / thông tin" : "Không đạt định mức")) : s.ReviewNote!.Trim();
                return TrackingCapabilityProjection.Redact(reason, s.TrackingTokenHash) ?? "[redacted]";
            })
            .Select(g => new
            {
                reason = g.Key,
                count = g.Count(),
                pct = retOrRej.Count > 0 ? Math.Round(g.Count() * 100.0 / retOrRej.Count, 1) : 0.0
            })
            .OrderByDescending(x => x.count)
            .Take(8)
            .ToList();

        // BC26 Serial / Template stock reconciliation
        var templates = await db.Templates.AsNoTracking().Where(t => t.OrgId == Org).ToListAsync();
        var issuedUsed = await db.Issued.AsNoTracking().CountAsync(i => i.OrgId == Org && i.Status == "Used");
        var issuedCancelled = await db.Issued.AsNoTracking().CountAsync(i => i.OrgId == Org && i.Status == "Cancelled");
        long totalRange = templates.Sum(t => Math.Max(0L, t.ToNo - t.FromNo + 1));
        long totalRem = templates.Sum(t => Math.Max(0L, t.ToNo - t.NextNo + 1));
        int lowStockCount = templates.Count(t => (t.ToNo - t.FromNo + 1) > 0 && ((t.ToNo - t.NextNo + 1) * 100.0 / (t.ToNo - t.FromNo + 1)) <= t.LowStockThresholdPct);
        var bc26Reconciliation = new
        {
            totalTemplates = templates.Count,
            activeTemplates = templates.Count(t => t.Status == "Active"),
            closedTemplates = templates.Count(t => t.Status == "Closed"),
            lowStockCount,
            totalRange,
            totalUsed = issuedUsed,
            totalCancelled = issuedCancelled,
            totalRemaining = totalRem,
            usagePct = totalRange > 0 ? Math.Round((totalRange - totalRem) * 100.0 / totalRange, 1) : 0.0
        };

        var hooks = await db.WebhookEndpoints.AsNoTracking().Where(w => w.OrgId == Org).ToListAsync();
        var webhookSummary = new
        {
            totalEndpoints = hooks.Count,
            activeEndpoints = hooks.Count(h => h.IsActive),
            avgSuccessRatePct = hooks.Count > 0 ? Math.Round((double)hooks.Average(h => h.SuccessRatePct), 1) : 100.0
        };

        return new
        {
            kpis = new
            {
                totalSubmissions = subs.Count,
                activeBacklog = activeSubs.Count,
                avgFirstResponseHours,
                avgEndToEndTatHours,
                slaComplianceRate,
                slaBreachRate,
                breachedActive,
                firstPassYieldPct,
                totalRequestedVnd,
                approvedExposureVnd,
                pendingExposureVnd,
                rejectedSavingsVnd
            },
            volumeByForm,
            agingBuckets,
            approverBottlenecks = approverGroups,
            slaByCategory,
            slaByWorkflow,
            rejectionPareto,
            bc26Reconciliation,
            webhookSummary
        };
    }
}
