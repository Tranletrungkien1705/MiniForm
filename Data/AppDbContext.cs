using Microsoft.EntityFrameworkCore;
using MiniForm.Models;

namespace MiniForm.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> opt) : DbContext(opt)
{
    public DbSet<Org> Orgs => Set<Org>();
    public DbSet<FormTemplate> Templates => Set<FormTemplate>();
    public DbSet<IssuedForm> Issued => Set<IssuedForm>();
    public DbSet<DynamicForm> DynamicForms => Set<DynamicForm>();
    public DbSet<FormSubmission> FormSubmissions => Set<FormSubmission>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Org>().HasIndex(x => x.ApiKey).IsUnique();
        b.Entity<FormTemplate>().HasIndex(x => new { x.OrgId, x.Symbol, x.TemplateNo }).IsUnique();
        b.Entity<IssuedForm>().HasIndex(x => new { x.OrgId, x.TemplateId, x.No }).IsUnique();
        b.Entity<DynamicForm>().HasIndex(x => new { x.OrgId, x.Code }).IsUnique();
        b.Entity<DynamicForm>().HasIndex(x => x.PublicSlug).IsUnique();
        b.Entity<FormSubmission>().HasIndex(x => new { x.OrgId, x.SubmissionCode }).IsUnique();
        b.Entity<FormSubmission>().HasIndex(x => new { x.OrgId, x.FormId, x.SubmittedAt });
    }
}
