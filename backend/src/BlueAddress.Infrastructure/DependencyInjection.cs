using BlueAddress.Application.Common;
using BlueAddress.Application.Settings;
using BlueAddress.Infrastructure.Persistence;
using BlueAddress.Infrastructure.Security;
using BlueAddress.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BlueAddress.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration cfg)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, CurrentUser>();
        services.AddScoped<AuditInterceptor>();
        var cs = cfg.GetConnectionString("Default") ?? "Host=localhost;Port=56432;Database=blueaddress;Username=blueaddress;Password=blueaddress";
        services.AddDbContext<AppDbContext>((sp, o) =>
        {
            o.UseNpgsql(cs, n => { n.UseNetTopologySuite(); n.MigrationsHistoryTable("__ef_migrations"); });
            o.AddInterceptors(sp.GetRequiredService<AuditInterceptor>());
        });
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

        services.AddSingleton<IPiiProtector>(new PiiProtector(cfg["Security:PiiKey"] ?? ""));
        var jwt = cfg.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
        services.AddSingleton(jwt);
        services.AddScoped<AuthService>();
        services.AddScoped<ISettingsService, SettingsService>();

        var storage = cfg.GetSection("Storage").Get<StorageOptions>() ?? new StorageOptions();
        services.AddSingleton(storage);
        if (cfg["Storage:Provider"] == "local")
            services.AddSingleton<IFileStorage>(new LocalFileStorage(cfg["Storage:LocalRoot"] ?? Path.Combine(Path.GetTempPath(), "blueaddress-files")));
        else
            services.AddSingleton<IFileStorage>(sp => new MinioStorage(storage, sp.GetRequiredService<ILogger<MinioStorage>>()));

        services.AddScoped<INotifier, Notifier>();
        services.AddScoped<Seed.DemoSeeder>();
        services.AddScoped<PhotoService>();
        services.AddScoped<Import.ImportService>();
        services.AddScoped<RuleCheckService>();
        services.AddScoped<PlateService>();
        services.AddScoped<FieldService>();
        services.AddScoped<ReportService>();
        services.AddScoped<MapService>();
        services.AddScoped<DeadlineReminderJob>();
        services.AddScoped<DossierService>();
        services.AddScoped<FeedbackService>();
        services.AddScoped<PublicPortalService>();
        services.AddScoped<BackupService>();
        services.AddScoped<IntegrationService>();
        services.AddScoped<MonitorService>();
        // HC ký số: (c) demo self-signed, (b) remote framework; (a) upload is handled by DossierService.
        services.AddScoped<IDigitalSignatureProvider, BlueAddress.Infrastructure.Signing.DemoSignatureProvider>();
        services.AddScoped<IDigitalSignatureProvider, BlueAddress.Infrastructure.Signing.RemoteSignatureProvider>();
        services.AddHttpClient("remote-sign", c => c.Timeout = TimeSpan.FromSeconds(60));
        services.AddSingleton<RuleCheckTrigger>();
        services.AddHostedService<RuleCheckWorker>();
        services.AddSingleton<INotificationChannel, LogNotificationChannel>();
        services.AddHttpClient<IRoutingProvider, OsrmRoutingProvider>(c =>
        {
            c.BaseAddress = new Uri(cfg["Routing:OsrmUrl"] ?? "http://localhost:5000/");
            c.Timeout = TimeSpan.FromSeconds(8);
        });
        return services;
    }
}
