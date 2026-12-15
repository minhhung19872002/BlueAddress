using System.Reflection;
using BlueAddress.Api.Infrastructure;
using BlueAddress.Domain;
using BlueAddress.Infrastructure.Security;
using BlueAddress.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace BlueAddress.Api.Controllers;

/// <summary>§17.5 Sao lưu, phục hồi (xác nhận 2 bước).</summary>
[ApiController, Route("api/v1/backups")]
public class BackupsController(BackupService svc) : ControllerBase
{
    /// <summary>Danh sách bản sao lưu, dung lượng đĩa, lịch.</summary>
    [HttpGet, HasPermission(Perms.BackupManage)]
    public Task<BackupOverview> List(CancellationToken ct) => svc.ListAsync(ct);

    /// <summary>Sao lưu ngay (CSDL + tệp MinIO).</summary>
    [HttpPost, HasPermission(Perms.BackupManage)]
    public Task<BackupDto> Run(CancellationToken ct) => svc.RunAsync("Manual", ct);

    /// <summary>Tải một phần bản sao lưu: db | files | manifest.</summary>
    [HttpGet("{id:guid}/download"), HasPermission(Perms.BackupManage)]
    public async Task<IActionResult> Download(Guid id, [FromQuery] string part, CancellationToken ct)
    {
        var (stream, name, type) = await svc.DownloadAsync(id, part, ct);
        return File(stream, type, name);
    }

    [HttpDelete("{id:guid}"), HasPermission(Perms.BackupManage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) { await svc.DeleteAsync(id, ct); return NoContent(); }

    /// <summary>Phục hồi — bước 1: nhận mã xác nhận (hiệu lực 5 phút).</summary>
    [HttpPost("{id:guid}/restore/prepare"), HasPermission(Perms.BackupManage)]
    public Task<RestorePrepared> Prepare(Guid id, CancellationToken ct) => svc.PrepareRestoreAsync(id, ct);

    /// <summary>Phục hồi — bước 2: gửi mã + gõ đúng tên bản sao lưu.</summary>
    [HttpPost("{id:guid}/restore"), HasPermission(Perms.BackupManage)]
    public async Task<object> Restore(Guid id, RestoreBody body, CancellationToken ct) => new { message = await svc.RestoreAsync(id, body, ct) };

    /// <summary>Chạy thử nghiệm phục hồi vào CSDL tạm ngay.</summary>
    [HttpPost("restore-test"), HasPermission(Perms.BackupManage)]
    public async Task<IActionResult> RestoreTest(CancellationToken ct) { await svc.RestoreTestAsync(ct); return NoContent(); }
}

/// <summary>QT-10 Giám sát hệ thống.</summary>
[ApiController, Route("api/v1/system")]
public class MonitorController(HealthCheckService health, MonitorService monitor, IWebHostEnvironment env) : ControllerBase
{
    private static readonly DateTime StartedAt = DateTime.UtcNow;

    /// <summary>Tình trạng các thành phần (API, PostgreSQL, PostGIS, MinIO, OSRM, Hangfire, sao lưu, đĩa) + thống kê CSDL.</summary>
    [HttpGet("status"), HasPermission(Perms.MonitorView)]
    public async Task<object> Status(CancellationToken ct)
    {
        var report = await health.CheckHealthAsync(ct);
        var db = await monitor.DbStatsAsync(ct);
        var version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "dev";
        return new
        {
            overall = report.Status.ToString(),
            checkedAt = DateTime.UtcNow,
            api = new { version = version.Split('+')[0], environment = env.EnvironmentName, startedAt = StartedAt, uptimeSeconds = (long)(DateTime.UtcNow - StartedAt).TotalSeconds,
                memoryMb = Math.Round(Environment.WorkingSet / 1048576.0), dotnet = Environment.Version.ToString() },
            checks = report.Entries.Select(e => new
            {
                key = e.Key, name = HealthSetup.Names.GetValueOrDefault(e.Key, e.Key), status = e.Value.Status.ToString(),
                description = e.Value.Description, durationMs = Math.Round(e.Value.Duration.TotalMilliseconds),
                data = e.Value.Data.Where(d => d.Key != "full").ToDictionary(d => d.Key, d => d.Value),
            }),
            database = db,
        };
    }

    /// <summary>Lỗi JS và thời gian tải bản đồ/trang phía người dùng theo ngày.</summary>
    [HttpGet("telemetry"), HasPermission(Perms.MonitorView)]
    public Task<TelemetryStats> Telemetry([FromQuery] int days = 14, CancellationToken ct = default) => monitor.StatsAsync(days, ct);
}

/// <summary>§18: quản lý khóa API cho hệ thống kết nối (LGSP).</summary>
[ApiController, Route("api/v1/api-clients")]
public class ApiClientsController(IntegrationService svc) : ControllerBase
{
    [HttpGet, HasPermission(Perms.ApiClientsManage)]
    public Task<List<ApiClientDto>> List(CancellationToken ct) => svc.ListClientsAsync(ct);

    [HttpGet("scopes"), HasPermission(Perms.ApiClientsManage)]
    public object Scopes() => IntegrationScopes.All.Select(s => new { code = s.Code, name = s.Name });

    /// <summary>Tạo khóa; bí mật chỉ hiển thị một lần.</summary>
    [HttpPost, HasPermission(Perms.ApiClientsManage)]
    public Task<ApiClientSecret> Create(ApiClientInput input, CancellationToken ct) => svc.CreateClientAsync(input, ct);

    [HttpPut("{id:guid}"), HasPermission(Perms.ApiClientsManage)]
    public async Task<IActionResult> Update(Guid id, ApiClientInput input, CancellationToken ct) { await svc.UpdateClientAsync(id, input, ct); return NoContent(); }

    [HttpPost("{id:guid}/rotate-secret"), HasPermission(Perms.ApiClientsManage)]
    public Task<ApiClientSecret> Rotate(Guid id, CancellationToken ct) => svc.RotateSecretAsync(id, ct);

    [HttpDelete("{id:guid}"), HasPermission(Perms.ApiClientsManage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) { await svc.DeleteClientAsync(id, ct); return NoContent(); }

    /// <summary>Nhật ký gọi API tích hợp.</summary>
    [HttpGet("calls"), HasPermission(Perms.ApiClientsManage)]
    public Task<PageOf<ApiCallDto>> Calls([FromQuery] Guid? clientId, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        svc.CallsAsync(clientId, page, pageSize, ct);
}

/// <summary>§15 Chế độ trình diễn: đặt lại dữ liệu demo (chỉ khi ASPNETCORE_ENVIRONMENT=Demo).</summary>
[ApiController, Route("api/v1/demo")]
public class DemoController(BackupService backup, IWebHostEnvironment env) : ControllerBase
{
    [HttpPost("reset"), HasPermission(Perms.SettingsManage, Perms.BackupManage)]
    public async Task<object> Reset(CancellationToken ct)
    {
        if (!env.IsEnvironment("Demo")) throw new BusinessException("DEMO_ONLY", "Chỉ dùng được ở chế độ trình diễn (ASPNETCORE_ENVIRONMENT=Demo)", 404);
        return new { message = await backup.ResetDemoAsync(ct) };
    }
}

/// <summary>§18 API tích hợp LGSP / CSDL quốc gia về dân cư. Xác thực: X-Api-Key hoặc OAuth2 client credentials.</summary>
[ApiController, Route("api/integration/v1"), Authorize(AuthenticationSchemes = IntegrationAuthHandler.SchemeName), EnableRateLimiting("integration")]
public class IntegrationController(IntegrationService svc, JwtOptions jwt) : ControllerBase
{
    /// <summary>OAuth2 client credentials: grant_type=client_credentials, client_id, client_secret, scope (tùy chọn).</summary>
    [HttpPost("oauth/token"), AllowAnonymous, Consumes("application/x-www-form-urlencoded")]
    public async Task<IActionResult> Token([FromForm(Name = "grant_type")] string? grantType, [FromForm(Name = "client_id")] string? clientId,
        [FromForm(Name = "client_secret")] string? clientSecret, [FromForm(Name = "scope")] string? scope, CancellationToken ct)
    {
        if (grantType != "client_credentials") return BadRequest(new { error = "unsupported_grant_type" });
        var client = string.IsNullOrEmpty(clientId) || string.IsNullOrEmpty(clientSecret) ? null : await svc.ValidateAsync(clientId, clientSecret, ct);
        if (client is null) return Unauthorized(new { error = "invalid_client" });
        var requested = (scope ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (requested.Any(s => !client.Scopes.Contains(s))) return BadRequest(new { error = "invalid_scope" });
        HttpContext.Items["api_client_id"] = client.Id; HttpContext.Items["api_client"] = client.ClientId;
        var granted = requested.Length > 0 ? requested : client.Scopes.ToArray();
        var (token, exp) = IntegrationAuthHandler.IssueToken(jwt, client, granted);
        return Ok(new { access_token = token, token_type = "Bearer", expires_in = exp, scope = string.Join(' ', granted) });
    }

    /// <summary>Danh sách địa chỉ số nhà (phân trang, lọc theo đơn vị, updatedSince).</summary>
    [HttpGet("addresses"), RequireScope(IntegrationScopes.Addresses)]
    public Task<PageOf<NationalAddressDto>> Addresses([FromQuery] string? communeCode, [FromQuery] string? hamletCode, [FromQuery] DateTime? updatedSince,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 100, CancellationToken ct = default) =>
        svc.AddressesAsync(communeCode, hamletCode, updatedSince, page, pageSize, ct);

    /// <summary>Chi tiết một địa chỉ theo mã định danh số nhà.</summary>
    [HttpGet("addresses/{houseCode}"), RequireScope(IntegrationScopes.Addresses)]
    public Task<NationalAddressDto> Address(string houseCode, CancellationToken ct) => svc.AddressAsync(houseCode, ct);

    /// <summary>Tra cứu theo chuỗi địa chỉ (ví dụ "15A Hùng Vương").</summary>
    [HttpPost("address-lookup"), RequireScope(IntegrationScopes.Addresses)]
    public Task<List<NationalAddressDto>> Lookup(AddressLookupBody body, CancellationToken ct) => svc.LookupAsync(body.Address, ct);

    [HttpGet("streets"), RequireScope(IntegrationScopes.Streets)]
    public Task<List<IntegrationStreetDto>> Streets([FromQuery] string? communeCode, CancellationToken ct) => svc.StreetsAsync(communeCode, ct);

    [HttpGet("admin-units"), RequireScope(IntegrationScopes.AdminUnits)]
    public Task<List<IntegrationUnitDto>> Units(CancellationToken ct) => svc.UnitsAsync(ct);

    /// <summary>Biến động địa chỉ từ thời điểm since (UTC); đọc tiếp bằng nextSince.</summary>
    [HttpGet("changes"), RequireScope(IntegrationScopes.Changes)]
    public Task<ChangesPage> Changes([FromQuery] DateTime since, [FromQuery] int limit = 500, CancellationToken ct = default) => svc.ChangesAsync(since, limit, ct);
}
