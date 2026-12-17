using MiniForm.Services;
using Serilog;

namespace MiniForm.Services;

/// <summary>
/// Worker chạy nền định kỳ (15 phút/lần) tự động quét tác vụ quá hạn SLA để leo thang trạng thái Escalated.
/// </summary>
public sealed class SlaEscalationWorker(IServiceScopeFactory scopeFactory) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(25), stoppingToken);
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15));
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = scopeFactory.CreateScope();
                    var formSvc = scope.ServiceProvider.GetRequiredService<IFormService>();
                    await formSvc.SweepSlaEscalationsAsync("system-sla-worker", allOrgs: true);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Log.Warning(ex, "MiniForm SLA escalation periodic sweep encountered a non-fatal error.");
                }
                if (!await timer.WaitForNextTickAsync(stoppingToken)) break;
            }
        }
        catch (OperationCanceledException ex)
        {
            // Normal shutdown
            Log.Debug(ex, "MiniForm SLA escalation worker stopped on cancellation.");
        }
    }
}
