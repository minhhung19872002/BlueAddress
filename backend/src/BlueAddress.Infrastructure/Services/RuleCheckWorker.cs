using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BlueAddress.Infrastructure.Services;

/// <summary>Set by the save interceptor whenever house records change (§9: "chạy ngay khi có thay đổi").</summary>
public sealed class RuleCheckTrigger
{
    private int _pending;
    public void Request() => Interlocked.Exchange(ref _pending, 1);
    public bool TryTake() => Interlocked.Exchange(ref _pending, 0) == 1;
}

/// <summary>
/// Runs the rule check shortly after house data changes, batching bursts of edits (default every 30 s at most).
/// The nightly Hangfire job remains the full safety net.
/// </summary>
public sealed class RuleCheckWorker(RuleCheckTrigger trigger, IServiceScopeFactory scopes, IConfiguration cfg, ILogger<RuleCheckWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!cfg.GetValue("Jobs:Enabled", true)) return;
        var delay = TimeSpan.FromSeconds(cfg.GetValue("Jobs:RuleCheckDebounceSeconds", 30));
        while (!stop.IsCancellationRequested)
        {
            try { await Task.Delay(delay, stop); } catch (OperationCanceledException) { return; }
            if (!trigger.TryTake()) continue;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<RuleCheckService>().RunAsync(stop);
            }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "Rule check after change failed"); }
        }
    }
}
