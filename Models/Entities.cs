namespace MiniForm.Models;

public sealed class Org
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string OrgCode { get; set; } = "VINACORE";
    public string Name { get; set; } = "";
    public string? TaxCode { get; set; }
    public string ApiKey { get; set; } = "";
    public string PlanTier { get; set; } = "Enterprise";
    public int MonthlySubQuota { get; set; } = 10000;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

/// <summary>Thông báo phát hành ấn chỉ/phôi: 1 mẫu số + ký hiệu + dải số from-to, cấp phát tuần tự.</summary>
public sealed class FormTemplate
{
    public long Id { get; set; }
    public Guid OrgId { get; set; }
    public string TemplateNo { get; set; } = "";   // mẫu số, vd 01GTKT0/001
    public string Symbol { get; set; } = "";       // ký hiệu, vd C22TAA
    public string FormType { get; set; } = "Invoice"; // Invoice | DeliveryNote | Receipt | Contract
    public long? LinkedDynamicFormId { get; set; }
    public long FromNo { get; set; }
    public long ToNo { get; set; }
    public long NextNo { get; set; }               // số tiếp theo sẽ cấp (bắt đầu = FromNo)
    public int LowStockThresholdPct { get; set; } = 15;
    public string Status { get; set; } = "Active";  // Active → Closed (hết dải/ngừng)
    public DateTime RegisteredAt { get; set; } = DateTime.Now;
}

/// <summary>Số phôi đã cấp/hủy (audit từng số).</summary>
public sealed class IssuedForm
{
    public long Id { get; set; }
    public Guid OrgId { get; set; }
    public long TemplateId { get; set; }
    public long No { get; set; }                    // số phôi
    public string Serial { get; set; } = "";        // hiển thị: Symbol + số (7 chữ số)
    public string Status { get; set; } = "Used";    // Used | Cancelled
    public string? RefNo { get; set; }              // chứng từ dùng số này (hóa đơn...)
    public string? CancelReason { get; set; }
    public string? CancelledBy { get; set; }
    public string? ReplacedBySerial { get; set; }
    public DateTime At { get; set; } = DateTime.Now;
}

/// <summary>Định nghĩa biểu mẫu động (Schema Builder → Publish → Public Submission).</summary>
public sealed class DynamicForm
{
    public long Id { get; set; }
    public Guid OrgId { get; set; }
    public string Code { get; set; } = "";          // vd FORM-ONBOARD
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public string Category { get; set; } = "Nghiệp vụ";
    public long? CategoryId { get; set; }
    public long? OrgUnitId { get; set; }
    public long? DefaultWorkflowId { get; set; }
    public long? ActiveVersionId { get; set; }
    public string SchemaJson { get; set; } = "[]";
    public string ConditionalRulesJson { get; set; } = "[]";
    public string ValidationRulesJson { get; set; } = "[]";
    public bool RequireAuthSubmit { get; set; }
    public bool RequirePiiConsent { get; set; } = true;
    public bool AllowPublicTracking { get; set; } = true;
    public int RetentionDays { get; set; } = 1825;
    public string Status { get; set; } = "Draft";   // Draft | Published | Suspended | Archived
    public string PublicSlug { get; set; } = "";    // slug công khai không trùng
    public int Version { get; set; } = 1;
    public string CreatedBy { get; set; } = "system";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
    public DateTime? PublishedAt { get; set; }
}

/// <summary>Bản chụp phiên bản bất biến của Biểu mẫu động.</summary>
public sealed class FormVersion
{
    public long Id { get; set; }
    public Guid OrgId { get; set; }
    public long FormId { get; set; }
    public int VersionNo { get; set; } = 1;
    public string SchemaJson { get; set; } = "[]";
    public string ConditionalRulesJson { get; set; } = "[]";
    public string ValidationRulesJson { get; set; } = "[]";
    public string? ChangeSummary { get; set; }
    public bool IsPublished { get; set; }
    public string CreatedBy { get; set; } = "system";
    public string? PublishedBy { get; set; }
    public DateTime? PublishedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

/// <summary>Hồ sơ nộp từ biểu mẫu công khai hoặc nội bộ (Máy trạng thái đa cấp).</summary>
public sealed class FormSubmission
{
    public long Id { get; set; }
    public Guid OrgId { get; set; }
    public long FormId { get; set; }
    public long? FormVersionId { get; set; }
    public long? OrgUnitId { get; set; }
    public long? WorkflowId { get; set; }
    public string SubmissionCode { get; set; } = "";
    public string SubmitterName { get; set; } = "";
    public string? SubmitterEmail { get; set; }
    public string DataJson { get; set; } = "{}";
    public string Status { get; set; } = "Pending"; // Draft | Submitted | Pending | Level1Review | Level2Review | ReturnedForRevision | Escalated | Approved | Rejected | Withdrawn | Voided
    public int CurrentStepNo { get; set; }
    public int TotalSteps { get; set; }
    public string Priority { get; set; } = "Normal"; // Low | Normal | High | Critical
    public DateTime? DueAt { get; set; }
    public DateTime? FirstActionAt { get; set; }
    public DateTime? FinalDecisionAt { get; set; }
    public decimal? NormalizedAmountVnd { get; set; }
    public string CurrencyCode { get; set; } = "VND";
    public int ResubmitCount { get; set; }
    public string? TrackingTokenHash { get; set; }
    public string? PayloadSha256 { get; set; }
    public DateTime? ConsentedAt { get; set; }
    public string? ConsentVersion { get; set; }
    public string? Reviewer { get; set; }
    public string? ReviewNote { get; set; }
    public string? ReturnedFieldsJson { get; set; }
    public string? VoidedBy { get; set; }
    public string? VoidReason { get; set; }
    public DateTime? VoidedAt { get; set; }
    public string? ExternalRefNo { get; set; }
    public DateTime SubmittedAt { get; set; } = DateTime.Now;
    public DateTime? ReviewedAt { get; set; }
}

/// <summary>Danh mục Nhóm Biểu mẫu (Master Data).</summary>
public sealed class FormCategory
{
    public long Id { get; set; }
    public Guid OrgId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string ColorHex { get; set; } = "#4f46e5";
    public int DefaultSlaHours { get; set; } = 24;
    public int RetentionDays { get; set; } = 1825;
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

/// <summary>Đơn vị, Phòng ban & Nhóm duyệt (Master Data).</summary>
public sealed class OrgUnit
{
    public long Id { get; set; }
    public Guid OrgId { get; set; }
    public string UnitCode { get; set; } = "";
    public string UnitName { get; set; } = "";
    public string UnitType { get; set; } = "Department"; // Company | Branch | Department | Warehouse | Showroom | ApproverGroup
    public string? CostCenterCode { get; set; }
    public long? ParentUnitId { get; set; }
    public string? ManagerEmail { get; set; }
    public decimal MonthlyBudgetLimitVnd { get; set; }
    public string? Address { get; set; }
    public string? LegalEntityName { get; set; }      // Pháp nhân
    public string? TaxCode { get; set; }              // Mã số thuế
    public string? LegalRepresentative { get; set; }  // Người đại diện pháp luật
    public string? NetworkCode { get; set; }          // Mạng lưới / chi nhánh
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

/// <summary>Từ điển Dữ liệu Lookup (Master Data).</summary>
public sealed class LookupDataset
{
    public long Id { get; set; }
    public Guid OrgId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string SourceType { get; set; } = "Static"; // Static | ApiSync
    public bool IsActive { get; set; } = true;
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
}

public sealed class LookupItem
{
    public long Id { get; set; }
    public Guid OrgId { get; set; }
    public long DatasetId { get; set; }
    public string ItemCode { get; set; } = "";
    public string Label { get; set; } = "";
    public string? ExtraValue { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>Định nghĩa Quy trình Phê duyệt Đa cấp (Master Data).</summary>
public sealed class WorkflowDefinition
{
    public long Id { get; set; }
    public Guid OrgId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string RoutingMode { get; set; } = "Sequential"; // Sequential | Parallel | RuleBased
    public bool AllowSelfApproval { get; set; }
    public bool ResumeFromReturnedStep { get; set; } = true;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

public sealed class WorkflowStep
{
    public long Id { get; set; }
    public Guid OrgId { get; set; }
    public long WorkflowId { get; set; }
    public int StepNo { get; set; }
    public string StepName { get; set; } = "";
    public string ApproverType { get; set; } = "Role"; // Role | User | DeptManager | CostCenterOwner
    public string ApproverTarget { get; set; } = "";
    public string ApprovalMode { get; set; } = "AnyOne"; // All | AnyOne
    public long? SlaPolicyId { get; set; }
    public int SlaHours { get; set; } = 24;
    public string? ConditionExpr { get; set; }
    public bool AllowReturnForFix { get; set; } = true;
    public bool AllowDelegate { get; set; } = true;
}

/// <summary>Chính sách SLA & Leo thang (Master Data).</summary>
public sealed class SlaPolicy
{
    public long Id { get; set; }
    public Guid OrgId { get; set; }
    public string PolicyCode { get; set; } = "";
    public string Name { get; set; } = "";
    public string Priority { get; set; } = "Normal"; // Low | Normal | High | Critical
    public int TargetResponseHours { get; set; } = 4;
    public int TargetApprovalHours { get; set; } = 24;
    public bool BusinessHoursOnly { get; set; } = true;
    public int WarnAtPercent { get; set; } = 75;
    public int EscalateAtPercent { get; set; } = 100;
    public string EscalateToRole { get; set; } = "SystemTenantAdmin";
    public string AutoActionOnBreach { get; set; } = "Escalate"; // Escalate | NotifyOnly
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

/// <summary>Ma trận Thẩm quyền Tài chính.</summary>
public sealed class ApprovalAuthorityMatrix
{
    public long Id { get; set; }
    public Guid OrgId { get; set; }
    public string RuleCode { get; set; } = "";
    public string ScopeType { get; set; } = "Expense"; // Expense | Discount | Import1688 | B2B
    public long? OrgUnitId { get; set; }
    public string CurrencyCode { get; set; } = "VND";
    public decimal MinAmount { get; set; }
    public decimal MaxAmount { get; set; }
    public decimal? MaxDiscountPercent { get; set; }
    public string RequiredRole { get; set; } = "DepartmentApprover";
    public long? WorkflowId { get; set; }
    public bool RequireDualSign { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>Ủy quyền Phê duyệt (Master Data).</summary>
public sealed class ApprovalDelegation
{
    public long Id { get; set; }
    public Guid OrgId { get; set; }
    public string DelegationCode { get; set; } = "";
    public string DelegatorEmail { get; set; } = "";
    public string DelegateeEmail { get; set; } = "";
    public string Scope { get; set; } = "All"; // All | Category | SpecificForm
    public long? FormId { get; set; }
    public decimal MaxLimitVnd { get; set; } = 50_000_000m;
    public DateTime ValidFrom { get; set; } = DateTime.Now;
    public DateTime ValidTo { get; set; } = DateTime.Now.AddDays(7);
    public string? Reason { get; set; }
    public string Status { get; set; } = "Active"; // Scheduled | Active | Expired | Revoked
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

/// <summary>Tác vụ Phê duyệt từng bước của Hồ sơ.</summary>
public sealed class SubmissionApprovalTask
{
    public long Id { get; set; }
    public Guid OrgId { get; set; }
    public long SubmissionId { get; set; }
    public int StepNo { get; set; }
    public string StepName { get; set; } = "";
    public string AssignedTo { get; set; } = "";
    public string? DelegatedFrom { get; set; }
    public string Status { get; set; } = "Pending"; // Waiting | Pending | Approved | Rejected | Returned | Escalated | Skipped
    public DateTime? DueAt { get; set; }
    public DateTime? ReminderSentAt { get; set; }
    public DateTime? EscalatedAt { get; set; }
    public string? ActedBy { get; set; }
    public DateTime? ActedAt { get; set; }
    public string? DecisionNote { get; set; }
    public string? ReasonCode { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

/// <summary>Nhật ký Kiểm toán Bất biến có nối chuỗi SHA-256.</summary>
public sealed class SubmissionAuditLog
{
    public long Id { get; set; }
    public Guid OrgId { get; set; }
    public long SubmissionId { get; set; }
    public string Action { get; set; } = "";
    public string FromStatus { get; set; } = "";
    public string ToStatus { get; set; } = "";
    public string ActorEmail { get; set; } = "";
    public string ActorRole { get; set; } = "Reviewer";
    public string? DetailJson { get; set; }
    public string PayloadSha256 { get; set; } = "";
    public string PrevHash { get; set; } = "";
    public string EntryHash { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

/// <summary>Thành viên & Vai trò trong Tổ chức (RBAC).</summary>
public sealed class TenantMemberRole
{
    public long Id { get; set; }
    public Guid OrgId { get; set; }
    public string UserEmail { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public long? OrgUnitId { get; set; }
    public string RoleName { get; set; } = "DepartmentApprover";
    public decimal MaxApprovalLimitVnd { get; set; } = 30_000_000m;
    public bool IsActive { get; set; } = true;
    public DateTime LastLoginAt { get; set; } = DateTime.Now;
}

/// <summary>Webhook kết nối liên hệ thống.</summary>
public sealed class WebhookEndpoint
{
    public long Id { get; set; }
    public Guid OrgId { get; set; }
    public string EndpointCode { get; set; } = "";
    public string TargetApp { get; set; } = "";
    public string TargetUrl { get; set; } = "";
    public string SubscribedEvents { get; set; } = "submission.approved,submission.voided";
    public int TimeoutMs { get; set; } = 5000;
    public decimal SuccessRatePct { get; set; } = 100m;
    public DateTime? LastTriggeredAt { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>Phiên bản dữ liệu nộp hồ sơ (Submission Payload Revision History).</summary>
public sealed class SubmissionRevision
{
    public long Id { get; set; }
    public Guid OrgId { get; set; }
    public long SubmissionId { get; set; }
    public int VersionNo { get; set; } = 1;
    public string DataJson { get; set; } = "{}";
    public string ChangedBy { get; set; } = "";
    public string? ChangeNote { get; set; }
    public string PayloadSha256 { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}
