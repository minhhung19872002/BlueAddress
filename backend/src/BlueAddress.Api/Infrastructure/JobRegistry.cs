using Hangfire;

namespace BlueAddress.Api.Infrastructure;

public static class JobRegistry
{
    public static void Register(IRecurringJobManager rec, IConfiguration cfg)
    {
        // Filled in by later phases (rule check, reminders, backups).
    }
}
