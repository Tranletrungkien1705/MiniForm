using Microsoft.EntityFrameworkCore;
using MiniForm.Models;

namespace MiniForm.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> opt) : DbContext(opt)
{
    public DbSet<Org> Orgs => Set<Org>();
    public DbSet<FormTemplate> Templates => Set<FormTemplate>();
    public DbSet<IssuedForm> Issued => Set<IssuedForm>();
    public DbSet<DynamicForm> DynamicForms => Set<DynamicForm>();
    public DbSet<FormVersion> FormVersions => Set<FormVersion>();
    public DbSet<FormSubmission> FormSubmissions => Set<FormSubmission>();
    public DbSet<FormCategory> FormCategories => Set<FormCategory>();
    public DbSet<OrgUnit> OrgUnits => Set<OrgUnit>();
    public DbSet<LookupDataset> LookupDatasets => Set<LookupDataset>();
    public DbSet<LookupItem> LookupItems => Set<LookupItem>();
    public DbSet<WorkflowDefinition> WorkflowDefinitions => Set<WorkflowDefinition>();
    public DbSet<WorkflowStep> WorkflowSteps => Set<WorkflowStep>();
    public DbSet<SlaPolicy> SlaPolicies => Set<SlaPolicy>();
    public DbSet<ApprovalAuthorityMatrix> AuthorityMatrices => Set<ApprovalAuthorityMatrix>();
    public DbSet<ApprovalDelegation> ApprovalDelegations => Set<ApprovalDelegation>();
    public DbSet<SubmissionApprovalTask> ApprovalTasks => Set<SubmissionApprovalTask>();
    public DbSet<SubmissionAuditLog> AuditLogs => Set<SubmissionAuditLog>();
    public DbSet<SubmissionRevision> SubmissionRevisions => Set<SubmissionRevision>();
    public DbSet<TenantMemberRole> MemberRoles => Set<TenantMemberRole>();
    public DbSet<WebhookEndpoint> WebhookEndpoints => Set<WebhookEndpoint>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Org>().HasIndex(x => x.ApiKey).IsUnique();
        b.Entity<FormTemplate>().HasIndex(x => new { x.OrgId, x.Symbol, x.TemplateNo }).IsUnique();
        b.Entity<IssuedForm>().HasIndex(x => new { x.OrgId, x.TemplateId, x.No }).IsUnique();
        b.Entity<DynamicForm>().HasIndex(x => new { x.OrgId, x.Code }).IsUnique();
        b.Entity<DynamicForm>().HasIndex(x => x.PublicSlug).IsUnique();
        b.Entity<FormVersion>().HasIndex(x => new { x.FormId, x.VersionNo }).IsUnique();
        b.Entity<FormSubmission>().HasIndex(x => new { x.OrgId, x.SubmissionCode }).IsUnique();
        // Hai người duyệt cùng lúc hoặc bấm đúp: chỉ lần đầu được ghi.
        b.Entity<FormSubmission>().Property(x => x.Status).IsConcurrencyToken();
        b.Entity<FormSubmission>().Property(x => x.CurrentStepNo).IsConcurrencyToken();
        b.Entity<FormTemplate>().Property(x => x.NextNo).IsConcurrencyToken();
        b.Entity<FormSubmission>().HasIndex(x => new { x.OrgId, x.FormId, x.SubmittedAt });
        b.Entity<FormCategory>().HasIndex(x => new { x.OrgId, x.Code }).IsUnique();
        b.Entity<OrgUnit>().HasIndex(x => new { x.OrgId, x.UnitCode }).IsUnique();
        b.Entity<LookupDataset>().HasIndex(x => new { x.OrgId, x.Code }).IsUnique();
        b.Entity<WorkflowDefinition>().HasIndex(x => new { x.OrgId, x.Code }).IsUnique();
        b.Entity<SlaPolicy>().HasIndex(x => new { x.OrgId, x.PolicyCode }).IsUnique();
        b.Entity<ApprovalAuthorityMatrix>().HasIndex(x => new { x.OrgId, x.RuleCode }).IsUnique();
        b.Entity<ApprovalDelegation>().HasIndex(x => new { x.OrgId, x.DelegationCode }).IsUnique();
        b.Entity<SubmissionApprovalTask>().HasIndex(x => new { x.SubmissionId, x.StepNo });
        b.Entity<SubmissionAuditLog>().HasIndex(x => new { x.SubmissionId, x.CreatedAt });
        b.Entity<SubmissionRevision>().HasIndex(x => new { x.SubmissionId, x.VersionNo }).IsUnique();
        b.Entity<TenantMemberRole>().HasIndex(x => new { x.OrgId, x.UserEmail }).IsUnique();
        b.Entity<WebhookEndpoint>().HasIndex(x => new { x.OrgId, x.EndpointCode }).IsUnique();
    }
}
