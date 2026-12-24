using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using MiniForm.Data;
using MiniForm.Services;
using Xunit;

namespace MiniForm.Tests;

/// <summary>
/// Hai tiến trình cùng quét SLA lúc deploy: mỗi hồ sơ chỉ có một dòng nhật ký leo thang. Mặc định chạy trên tệp SQLite;
/// đặt CLAIM_TEST_PG (chuỗi kết nối không có Database) để chạy trên PostgreSQL.
/// </summary>
public sealed class TwoProcessSweepTests : IAsyncLifetime
{
    private readonly string _name = $"claim_{Guid.NewGuid():N}";
    private readonly string? _pg = Environment.GetEnvironmentVariable("CLAIM_TEST_PG");
    private string SqlitePath => Path.Combine(Path.GetTempPath(), _name + ".db");

    private AppDbContext NewDb()
    {
        var b = new DbContextOptionsBuilder<AppDbContext>();
        if (_pg != null) b.UseNpgsql($"{_pg};Database={_name}"); else b.UseSqlite($"Data Source={SqlitePath}");
        return new AppDbContext(b.Options);
    }

    public async Task InitializeAsync()
    {
        await using var db = NewDb();
        if (_pg != null) await db.GetService<IRelationalDatabaseCreator>().CreateAsync();
        await Seeder.SeedAsync(db);
    }

    public async Task DisposeAsync()
    {
        if (_pg != null) { await using var db = NewDb(); await db.Database.EnsureDeletedAsync(); }
        else { SqliteConnection.ClearAllPools(); File.Delete(SqlitePath); }
    }

    [Fact]
    public async Task TwoSweepsAtOnce_EscalateEachSubmissionOnce()
    {
        List<long> subs;
        await using (var db = NewDb())
        {
            await db.AuditLogs.Where(a => a.Action == "SlaEscalate").ExecuteDeleteAsync();
            await db.ApprovalTasks.Where(t => t.Status == "Pending").ExecuteUpdateAsync(s => s.SetProperty(t => t.DueAt, DateTime.Now.AddHours(-5)));
            subs = await db.ApprovalTasks.Where(t => t.Status == "Pending").Select(t => t.SubmissionId).Distinct().ToListAsync();
            await db.FormSubmissions.Where(s => subs.Contains(s.Id)).ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Level1Review"));
        }
        Assert.NotEmpty(subs);
        async Task Sweep()
        {
            await using var db = NewDb();
            await new FormService(db, new TenantContext { OrgId = TenantContext.DefaultOrgId }).SweepSlaEscalationsAsync(allOrgs: true);
        }
        await Task.WhenAll(Task.Run(Sweep), Task.Run(Sweep), Task.Run(Sweep));

        await using var check = NewDb();
        Assert.Equal(0, await check.ApprovalTasks.CountAsync(t => t.Status == "Pending" && t.DueAt < DateTime.Now));
        var logs = await check.AuditLogs.AsNoTracking().Where(a => a.Action == "SlaEscalate").Select(a => a.SubmissionId).ToListAsync();
        Assert.Equal(subs.Order(), logs.Order());
    }
}
