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
