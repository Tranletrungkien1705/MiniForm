using Microsoft.EntityFrameworkCore;
using MiniForm.Data;
using MiniForm.Models;

namespace MiniForm.Services;

public record RegisterTemplateDto(string TemplateNo, string Symbol, long FromNo, long ToNo);
public record AllocateDto(string? RefNo);
public record CancelDto(string? Reason);

public interface IFormService
{
    Task<object> RegisterAsync(RegisterTemplateDto dto);
    Task<object> ListAsync();
    Task<object?> AllocateAsync(long templateId, string? refNo);
    Task<object?> CancelAsync(long templateId, long no, string? reason);
    Task<object?> ReportAsync(long templateId);
}

public sealed class FormService(AppDbContext db, ITenantContext tenant) : IFormService
{
    private Guid Org => tenant.OrgId;
    private static string Fmt(string symbol, long no) => $"{symbol}-{no:0000000}";

    public async Task<object> RegisterAsync(RegisterTemplateDto dto)
    {
        if (dto.ToNo < dto.FromNo) throw new InvalidOperationException("ToNo phải >= FromNo.");
        var sym = dto.Symbol.Trim().ToUpperInvariant();
        var tno = dto.TemplateNo.Trim();
        if (await db.Templates.AnyAsync(t => t.OrgId == Org && t.Symbol == sym && t.TemplateNo == tno))
            throw new InvalidOperationException("Mẫu số + ký hiệu này đã phát hành.");
        var t = new FormTemplate { OrgId = Org, TemplateNo = tno, Symbol = sym, FromNo = dto.FromNo, ToNo = dto.ToNo, NextNo = dto.FromNo, Status = "Active" };
        db.Templates.Add(t);
        await db.SaveChangesAsync();
        return new { t.Id, t.TemplateNo, t.Symbol, t.FromNo, t.ToNo, total = t.ToNo - t.FromNo + 1, status = t.Status };
    }

    public async Task<object> ListAsync()
    {
        var items = await db.Templates.Where(t => t.OrgId == Org).OrderByDescending(t => t.Id).Select(t => new
        {
            t.Id, t.TemplateNo, t.Symbol, t.FromNo, t.ToNo, t.NextNo, t.Status,
            total = t.ToNo - t.FromNo + 1,
            used = db.Issued.Count(i => i.OrgId == Org && i.TemplateId == t.Id && i.Status == "Used"),
            cancelled = db.Issued.Count(i => i.OrgId == Org && i.TemplateId == t.Id && i.Status == "Cancelled"),
            remaining = t.ToNo - t.NextNo + 1
        }).ToListAsync();
        return new { count = items.Count, items };
    }

    // Cấp số phôi kế tiếp (tuần tự, không trùng). Đóng template khi hết dải.
    public async Task<object?> AllocateAsync(long templateId, string? refNo)
    {
        var t = await db.Templates.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == templateId);
        if (t is null) return null;
        if (t.Status != "Active" || t.NextNo > t.ToNo) throw new InvalidOperationException("Đã hết dải phôi hoặc template đóng.");
        var no = t.NextNo;
        var serial = Fmt(t.Symbol, no);
        db.Issued.Add(new IssuedForm { OrgId = Org, TemplateId = t.Id, No = no, Serial = serial, Status = "Used", RefNo = refNo });
        t.NextNo = no + 1;
        if (t.NextNo > t.ToNo) t.Status = "Closed";
        await db.SaveChangesAsync();
        return new { serial, no, refNo, remaining = t.ToNo - t.NextNo + 1, templateStatus = t.Status };
    }

    // Hủy 1 số phôi (đánh dấu Cancelled) — số đã cấp không tái sử dụng.
    public async Task<object?> CancelAsync(long templateId, long no, string? reason)
    {
        var f = await db.Issued.FirstOrDefaultAsync(x => x.OrgId == Org && x.TemplateId == templateId && x.No == no);
        if (f is null) return null;
        if (f.Status == "Cancelled") return new { f.Serial, f.No, status = f.Status, note = "Đã hủy trước đó." };
        f.Status = "Cancelled"; f.CancelReason = reason; f.At = DateTime.Now;
        await db.SaveChangesAsync();
        return new { f.Serial, f.No, status = f.Status, reason };
    }

    public async Task<object?> ReportAsync(long templateId)
    {
        var t = await db.Templates.FirstOrDefaultAsync(x => x.OrgId == Org && x.Id == templateId);
        if (t is null) return null;
        var used = await db.Issued.CountAsync(i => i.OrgId == Org && i.TemplateId == t.Id && i.Status == "Used");
        var cancelled = await db.Issued.CountAsync(i => i.OrgId == Org && i.TemplateId == t.Id && i.Status == "Cancelled");
        var recent = await db.Issued.Where(i => i.OrgId == Org && i.TemplateId == t.Id).OrderByDescending(i => i.No).Take(20)
            .Select(i => new { i.Serial, i.No, i.Status, i.RefNo, i.At }).ToListAsync();
        return new
        {
            t.TemplateNo, t.Symbol, t.FromNo, t.ToNo, t.NextNo, t.Status,
            total = t.ToNo - t.FromNo + 1, used, cancelled, remaining = t.ToNo - t.NextNo + 1, recent
        };
    }
}
