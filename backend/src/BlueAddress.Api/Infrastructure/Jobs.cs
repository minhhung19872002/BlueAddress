using Hangfire;
using Hangfire.PostgreSql;

namespace BlueAddress.Api.Infrastructure;

/// <summary>Hangfire (PostgreSQL storage): reminders, overdue scan, rule check, daily backup.</summary>
public static class Jobs
{
    public static IServiceCollection AddJobs(this IServiceCollection services, IConfiguration cfg)
    {
        if (!cfg.GetValue("Jobs:Enabled", true)) return services;
        var cs = cfg.GetConnectionString("Default");
        services.AddHangfire(h => h.SetDataCompatibilityLevel(CompatibilityLevel.Version_180).UseSimpleAssemblyNameTypeSerializer().UseRecommendedSerializerSettings()
            .UsePostgreSqlStorage(o => o.UseNpgsqlConnection(cs), new PostgreSqlStorageOptions { SchemaName = "hangfire", PrepareSchemaIfNecessary = true }));
        services.AddHangfireServer(o => o.WorkerCount = 2);
        return services;
    }

    public static WebApplication UseJobs(this WebApplication app, IConfiguration cfg)
    {
        if (!cfg.GetValue("Jobs:Enabled", true)) return app;
        var rec = app.Services.GetRequiredService<IRecurringJobManager>();
        JobRegistry.Register(rec, cfg);
        return app;
    }
}
