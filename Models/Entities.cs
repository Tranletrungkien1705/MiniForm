namespace MiniForm.Models;

public sealed class Org
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string ApiKey { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

/// <summary>Thông báo phát hành ấn chỉ/phôi: 1 mẫu số + ký hiệu + dải số from-to, cấp phát tuần tự.</summary>
public sealed class FormTemplate
{
    public long Id { get; set; }
    public Guid OrgId { get; set; }
    public string TemplateNo { get; set; } = "";   // mẫu số, vd 01GTKT0/001
    public string Symbol { get; set; } = "";       // ký hiệu, vd C22TAA
    public long FromNo { get; set; }
    public long ToNo { get; set; }
    public long NextNo { get; set; }               // số tiếp theo sẽ cấp (bắt đầu = FromNo)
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
    public string SchemaJson { get; set; } = "[]";  // Mảng JSON các trường [{name,label,type,required,options,placeholder}]
    public string Status { get; set; } = "Draft";   // Draft | Published | Archived
    public string PublicSlug { get; set; } = "";    // slug công khai không trùng
    public int Version { get; set; } = 1;
    public string CreatedBy { get; set; } = "system";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
    public DateTime? PublishedAt { get; set; }
}

/// <summary>Hồ sơ nộp từ biểu mẫu công khai hoặc nội bộ (Pending → Approved / Rejected).</summary>
public sealed class FormSubmission
{
    public long Id { get; set; }
    public Guid OrgId { get; set; }
    public long FormId { get; set; }
    public string SubmissionCode { get; set; } = "";
    public string SubmitterName { get; set; } = "";
    public string? SubmitterEmail { get; set; }
    public string DataJson { get; set; } = "{}";
    public string Status { get; set; } = "Pending"; // Pending | Approved | Rejected
    public string? Reviewer { get; set; }
    public string? ReviewNote { get; set; }
    public DateTime SubmittedAt { get; set; } = DateTime.Now;
    public DateTime? ReviewedAt { get; set; }
}
