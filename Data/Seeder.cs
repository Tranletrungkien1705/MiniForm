using Microsoft.EntityFrameworkCore;
using MiniForm.Models;

namespace MiniForm.Data;

public static class Seeder
{
    public static async Task SeedAsync(AppDbContext db)
    {
        await db.Database.EnsureCreatedAsync();
        if (!await db.Orgs.AnyAsync(o => o.Id == TenantContext.DefaultOrgId))
            db.Orgs.Add(new Org { Id = TenantContext.DefaultOrgId, Name = "Demo Issuer", ApiKey = "demo-form" });
        if (!await db.Templates.AnyAsync())
            db.Templates.Add(new FormTemplate { OrgId = TenantContext.DefaultOrgId, TemplateNo = "01GTKT0/001", Symbol = "C22TAA", FromNo = 1, ToNo = 1000, NextNo = 1, Status = "Active" });
        await db.SaveChangesAsync();
    }
}
