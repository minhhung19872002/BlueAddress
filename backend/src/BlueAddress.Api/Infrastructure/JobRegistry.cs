using BlueAddress.Infrastructure.Services;
using Hangfire;

namespace BlueAddress.Api.Infrastructure;

public static class JobRegistry
{
    private static readonly TimeZoneInfo Vn = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");

    public static void Register(IRecurringJobManager rec, IConfiguration cfg)
    {
        // §9 rule check every night at 01:00 (Vietnam time); also runnable on demand from /warnings.
        rec.AddOrUpdate<RuleCheckService>("rule-check", s => s.RunAsync(CancellationToken.None), cfg["Jobs:RuleCheckCron"] ?? "0 1 * * *", new RecurringJobOptions { TimeZone = Vn });
    }
}
