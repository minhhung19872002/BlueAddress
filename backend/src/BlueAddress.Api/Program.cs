using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using BlueAddress.Api.Infrastructure;
using BlueAddress.Application;
using BlueAddress.Infrastructure;
using BlueAddress.Infrastructure.Persistence;
using BlueAddress.Infrastructure.Security;
using BlueAddress.Infrastructure.Seed;
using BlueAddress.Infrastructure.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;

var builder = WebApplication.CreateBuilder(args);
var cfg = builder.Configuration;
builder.WebHost.ConfigureKestrel(k => k.AddServerHeader = false);
SecurityGuard.ValidateSecrets(builder.Environment, cfg);
QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
QuestPDF.Settings.ThrowOnMissingTextGlyphs = false;

builder.Services.AddInfrastructure(cfg);
builder.Services.AddApplication();
builder.Services.AddJobs(cfg);

builder.Services.AddControllers().AddJsonOptions(o =>
{
    o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    o.JsonSerializerOptions.Converters.Add(new NetTopologySuite.IO.Converters.GeoJsonConverterFactory());
    o.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
});
builder.Services.AddExceptionHandler<ProblemExceptionHandler>();
builder.Services.AddProblemDetails();
builder.Services.AddSignalR().AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// QT-01: JWT access tokens (15 minutes)
var jwt = cfg.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, IntegrationAuthHandler>(IntegrationAuthHandler.SchemeName, null)
    .AddJwtBearer(o =>
{
    o.MapInboundClaims = false;
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = jwt.Issuer, ValidAudience = jwt.Audience, IssuerSigningKey = AuthService.SigningKey(jwt),
        ValidateIssuer = true, ValidateAudience = true, ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = ClaimNames.Username,
    };
    o.Events = new JwtBearerEvents
    {
        OnMessageReceived = ctx =>
        {
            var token = ctx.Request.Query["access_token"];
            if (!string.IsNullOrEmpty(token) && ctx.HttpContext.Request.Path.StartsWithSegments("/hubs")) ctx.Token = token;
            return Task.CompletedTask;
        },
    };
});
builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
builder.Services.AddSingleton<IAuthorizationHandler, PermissionHandler>();
builder.Services.AddAuthorization();

// Rate limiting (QT-01 per IP, public portal)
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "x",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = cfg.GetValue("RateLimit:LoginPerMinute", 20), Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("public", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "x",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = cfg.GetValue("RateLimit:PublicPerMinute", 60), Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("public-submit", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "x",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = cfg.GetValue("RateLimit:SubmitPerHour", 10), Window = TimeSpan.FromHours(1) }));
    // §18: per API key (or IP before authentication)
    o.AddPolicy("integration", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Request.Headers["X-Api-Key"].ToString().Split('.')[0] is { Length: > 0 } k ? "k:" + k : "ip:" + (ctx.Connection.RemoteIpAddress?.ToString() ?? "x"),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = cfg.GetValue("RateLimit:IntegrationPerMinute", 600), Window = TimeSpan.FromMinutes(1) }));
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(o =>
{
    o.SwaggerDoc("v1", new OpenApiInfo { Title = "BlueAddress API", Version = "v1", Description = "API hệ thống quản lý số nhà và địa chỉ số BlueAddress — dùng chung cho Web, Mobile và tích hợp LGSP." });
    o.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT", Description = "Access token JWT" });
    o.AddSecurityRequirement(doc => new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("Bearer", doc)] = [] });
    var xml = Path.Combine(AppContext.BaseDirectory, "BlueAddress.Api.xml");
    if (File.Exists(xml)) o.IncludeXmlComments(xml);
    o.CustomSchemaIds(t => t.FullName!.Replace("+", "."));
});
builder.Services.AddHttpClient();
builder.Services.AddAppHealthChecks();
// Cross-origin clients (Flutter web/PWA on another origin). Empty list = same-origin only (production behind nginx).
var corsOrigins = cfg.GetSection("Cors:Origins").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(corsOrigins).AllowAnyHeader().AllowAnyMethod().WithExposedHeaders("Content-Disposition")));
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownIPNetworks.Clear(); o.KnownProxies.Clear();
});

var app = builder.Build();

app.UseForwardedHeaders();
app.UseMiddleware<IntegrationCallLogMiddleware>();
app.UseExceptionHandler();
app.Use(async (ctx, next) =>
{
    // Security headers (§17.3). HSTS is set by nginx on TLS; CSP for API responses.
    var h = ctx.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["X-Frame-Options"] = "DENY";
    h["Referrer-Policy"] = "strict-origin-when-cross-origin";
    if (!ctx.Request.Path.StartsWithSegments("/swagger")) h["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";
    await next();
});

if (cfg.GetValue("Swagger:Enabled", true))
{
    app.UseSwagger(o => o.RouteTemplate = "api/{documentName}/swagger.json");
    app.UseSwaggerUI(o => { o.SwaggerEndpoint("/api/v1/swagger.json", "BlueAddress API v1"); o.RoutePrefix = "api/docs"; o.DocumentTitle = "BlueAddress API"; });
}

if (corsOrigins.Length > 0) app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapHub<NotificationHub>("/hubs/notifications");
app.MapGet("/health", () => Results.Ok(new { status = "ok", at = DateTime.UtcNow })).AllowAnonymous();
// Readiness for docker/nginx: database, PostGIS, MinIO (status only, no details).
app.MapHealthChecks("/health/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions { Predicate = c => c.Tags.Contains("ready") }).AllowAnonymous();
app.UseJobs(cfg);

if (cfg.GetValue("Database:MigrateOnStartup", true))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();
    await BaseSeeder.SeedAsync(db);
    if (cfg.GetValue("Seed:Demo", false)) await scope.ServiceProvider.GetRequiredService<DemoSeeder>().SeedIfEmptyAsync();
    // §15 demo mode: snapshot the seeded state once so "Đặt lại dữ liệu demo" can restore it.
    if (app.Environment.IsEnvironment("Demo"))
    {
        try { await scope.ServiceProvider.GetRequiredService<BackupService>().EnsureDemoBaselineAsync(CancellationToken.None); }
        catch (Exception ex) { app.Logger.LogError(ex, "Demo baseline snapshot failed"); }
    }
}

app.Run();

public partial class Program;
