using Microsoft.EntityFrameworkCore;
using MiniForm.Data;
using MiniForm.Models;

namespace MiniForm.Services;

public record FormCategoryDto(string Code, string Name, string? ColorHex, int DefaultSlaHours = 24, int RetentionDays = 1825, int SortOrder = 0, bool IsActive = true);
public record OrgUnitDto(string UnitCode, string UnitName, string UnitType, string? CostCenterCode, string? ManagerEmail, decimal MonthlyBudgetLimitVnd, bool IsActive = true);
public record WorkflowStepDto(int StepNo, string StepName, string ApproverType, string ApproverTarget, string ApprovalMode = "AnyOne", int SlaHours = 24, bool AllowReturnForFix = true);
public record WorkflowDefDto(string Code, string Name, string RoutingMode, bool AllowSelfApproval, bool ResumeFromReturnedStep, bool IsActive, List<WorkflowStepDto>? Steps = null);
public record SlaPolicyDto(string PolicyCode, string Name, string Priority, int TargetResponseHours, int TargetApprovalHours, int WarnAtPercent = 75, int EscalateAtPercent = 100, string EscalateToRole = "SystemTenantAdmin", string AutoActionOnBreach = "Escalate", bool IsActive = true);
public record OrgDto(string OrgCode, string Name, string? TaxCode, string PlanTier = "Enterprise", int MonthlySubQuota = 10000, bool IsActive = true);
public record LookupDatasetDto(string Code, string Name, string SourceType = "Static", bool IsActive = true);
public record LookupItemDto(string ItemCode, string Label, string? ExtraValue, int SortOrder = 0, bool IsActive = true);
public record DelegationDto(string DelegationCode, string DelegatorEmail, string DelegateeEmail, string Scope, decimal MaxLimitVnd, DateTime ValidFrom, DateTime ValidTo, string? Reason, string Status = "Active");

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

    Task<object> ListOrgsAsync(string? q, int page, int pageSize);
    Task<object> UpsertOrgAsync(Guid? id, OrgDto dto);

    Task<object> ListLookupsAsync(string? q, int page, int pageSize);
    Task<object> AddLookupItemAsync(string code, LookupItemDto dto);

    Task<object> ListDelegationsAsync(string? q, int page, int pageSize);
    Task<object> UpsertDelegationAsync(long? id, DelegationDto dto);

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
        var query = db.FormCategories.Where(c => c.OrgId == Org);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pat = $"%{q.Trim()}%";
            query = db.Database.IsNpgsql()
                ? query.Where(c => EF.Functions.ILike(c.Code, pat) || EF.Functions.ILike(c.Name, pat))
                : query.Where(c => EF.Functions.Like(c.Code, pat) || EF.Functions.Like(c.Name, pat));
        }
        var totalCount = await query.CountAsync();
        var cats = await query.OrderBy(c => c.SortOrder).ThenBy(c => c.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        var counts = await db.DynamicForms.Where(f => f.OrgId == Org)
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
        var query = db.OrgUnits.Where(u => u.OrgId == Org);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pat = $"%{q.Trim()}%";
            query = db.Database.IsNpgsql()
                ? query.Where(u => EF.Functions.ILike(u.UnitCode, pat) || EF.Functions.ILike(u.UnitName, pat) || (u.ManagerEmail != null && EF.Functions.ILike(u.ManagerEmail, pat)))
                : query.Where(u => EF.Functions.Like(u.UnitCode, pat) || EF.Functions.Like(u.UnitName, pat) || (u.ManagerEmail != null && EF.Functions.Like(u.ManagerEmail, pat)));
        }
        var totalCount = await query.CountAsync();
        var units = await query.OrderBy(u => u.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        var memberCounts = await db.MemberRoles.Where(m => m.OrgId == Org && m.OrgUnitId != null)
            .GroupBy(m => m.OrgUnitId!.Value)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count);
        var items = units.Select(u => new
        {
            u.Id, u.UnitCode, u.UnitName, u.UnitType, u.CostCenterCode, u.ManagerEmail, u.MonthlyBudgetLimitVnd, u.IsActive, u.CreatedAt,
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
        var query = db.WorkflowDefinitions.Where(w => w.OrgId == Org);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pat = $"%{q.Trim()}%";
            query = db.Database.IsNpgsql()
                ? query.Where(w => EF.Functions.ILike(w.Code, pat) || EF.Functions.ILike(w.Name, pat))
                : query.Where(w => EF.Functions.Like(w.Code, pat) || EF.Functions.Like(w.Name, pat));
        }
        var totalCount = await query.CountAsync();
        var wfs = await query.OrderBy(w => w.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        var steps = await db.WorkflowSteps.Where(s => s.OrgId == Org).OrderBy(s => s.StepNo).ToListAsync();
        var formCounts = await db.DynamicForms.Where(f => f.OrgId == Org && f.DefaultWorkflowId != null)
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
        var savedSteps = await db.WorkflowSteps.Where(s => s.WorkflowId == wf.Id).OrderBy(s => s.StepNo).ToListAsync();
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
        var query = db.SlaPolicies.Where(s => s.OrgId == Org);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pat = $"%{q.Trim()}%";
            query = db.Database.IsNpgsql()
                ? query.Where(s => EF.Functions.ILike(s.PolicyCode, pat) || EF.Functions.ILike(s.Name, pat) || EF.Functions.ILike(s.Priority, pat))
                : query.Where(s => EF.Functions.Like(s.PolicyCode, pat) || EF.Functions.Like(s.Name, pat) || EF.Functions.Like(s.Priority, pat));
        }
        var totalCount = await query.CountAsync();
        var items = await query.OrderBy(s => s.TargetApprovalHours).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        return new { totalCount, page, pageSize, items };
    }

    public async Task<object> UpsertSlaPolicyAsync(long? id, SlaPolicyDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.PolicyCode) || string.IsNullOrWhiteSpace(dto.Name))
            throw new InvalidOperationException("Cần nhập Mã và Tên chính sách SLA.");
        var code = dto.PolicyCode.Trim().ToUpperInvariant();
        SlaPolicy? entity = id.HasValue ? await db.SlaPolicies.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id.Value) : null;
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

    public async Task<object> ListOrgsAsync(string? q, int page, int pageSize)
    {
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 200);
        var query = db.Orgs.AsQueryable();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pat = $"%{q.Trim()}%";
            query = db.Database.IsNpgsql()
                ? query.Where(o => EF.Functions.ILike(o.Name, pat) || EF.Functions.ILike(o.OrgCode, pat))
                : query.Where(o => EF.Functions.Like(o.Name, pat) || EF.Functions.Like(o.OrgCode, pat));
        }
        var totalCount = await query.CountAsync();
        var orgs = await query.OrderBy(o => o.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        var formCounts = await db.DynamicForms.GroupBy(f => f.OrgId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
        var subCounts = await db.FormSubmissions.GroupBy(s => s.OrgId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);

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
        var query = db.LookupDatasets.Where(d => d.OrgId == Org);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pat = $"%{q.Trim()}%";
            query = db.Database.IsNpgsql()
                ? query.Where(d => EF.Functions.ILike(d.Code, pat) || EF.Functions.ILike(d.Name, pat))
                : query.Where(d => EF.Functions.Like(d.Code, pat) || EF.Functions.Like(d.Name, pat));
        }
        var totalCount = await query.CountAsync();
        var datasets = await query.OrderBy(d => d.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        var itemsAll = await db.LookupItems.Where(i => i.OrgId == Org).OrderBy(i => i.SortOrder).ToListAsync();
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
        var query = db.ApprovalDelegations.Where(d => d.OrgId == Org);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pat = $"%{q.Trim()}%";
            query = db.Database.IsNpgsql()
                ? query.Where(d => EF.Functions.ILike(d.DelegationCode, pat) || EF.Functions.ILike(d.DelegatorEmail, pat) || EF.Functions.ILike(d.DelegateeEmail, pat))
                : query.Where(d => EF.Functions.Like(d.DelegationCode, pat) || EF.Functions.Like(d.DelegatorEmail, pat) || EF.Functions.Like(d.DelegateeEmail, pat));
        }
        var totalCount = await query.CountAsync();
        var items = await query.OrderByDescending(d => d.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        return new { totalCount, page, pageSize, items };
    }

    public async Task<object> UpsertDelegationAsync(long? id, DelegationDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.DelegatorEmail) || string.IsNullOrWhiteSpace(dto.DelegateeEmail))
            throw new InvalidOperationException("Cần nhập Email người ủy quyền và người nhận ủy quyền.");
        ApprovalDelegation? entity = id.HasValue ? await db.ApprovalDelegations.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == id.Value) : null;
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

    public async Task<object> GetBiReportAsync(DateTime? from = null, DateTime? to = null, long? orgUnitId = null)
    {
        var forms = await db.DynamicForms.Where(f => f.OrgId == Org).ToListAsync();
        var subsQuery = db.FormSubmissions.Where(s => s.OrgId == Org);
        if (from.HasValue) subsQuery = subsQuery.Where(s => s.SubmittedAt >= from.Value);
        if (to.HasValue) subsQuery = subsQuery.Where(s => s.SubmittedAt <= to.Value);
        if (orgUnitId.HasValue) subsQuery = subsQuery.Where(s => s.OrgUnitId == orgUnitId.Value);

        var subs = await subsQuery.ToListAsync();
        var subIds = subs.Select(s => s.Id).ToHashSet();
        var tasks = (await db.ApprovalTasks.Where(t => t.OrgId == Org).ToListAsync()).Where(t => subIds.Contains(t.SubmissionId)).ToList();
        var members = await db.MemberRoles.Where(m => m.OrgId == Org).ToDictionaryAsync(m => m.UserEmail, m => m.DisplayName, StringComparer.OrdinalIgnoreCase);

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
                pending = fs.Count(s => s.Status is "Pending" or "Submitted" or "Level1Review" or "Level2Review" or "Escalated" or "ReturnedForRevision"),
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
        int breachedActive = subs.Count(s => s.Status == "Escalated" || ((s.Status is "Pending" or "Submitted" or "Level1Review" or "Level2Review") && s.DueAt.HasValue && DateTime.Now > s.DueAt.Value));
        double slaBreachRate = subs.Count > 0 ? Math.Round(breachedActive * 100.0 / subs.Count, 1) : 0;

        // Aging buckets for active/overdue backlog
        var activeSubs = subs.Where(s => s.Status is "Pending" or "Submitted" or "Level1Review" or "Level2Review" or "Escalated" or "ReturnedForRevision").ToList();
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
            approverBottlenecks = approverGroups
        };
    }
}
