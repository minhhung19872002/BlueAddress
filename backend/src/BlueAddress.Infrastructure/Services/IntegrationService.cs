using System.Security.Cryptography;
using System.Text;
using BlueAddress.Application.Common;
using BlueAddress.Application.Numbering;
using BlueAddress.Application.Settings;
using BlueAddress.Domain;
using BlueAddress.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BlueAddress.Infrastructure.Services;

/// <summary>§18 scopes granted to an API client.</summary>
public static class IntegrationScopes
{
    public const string Addresses = "addresses.read", Streets = "streets.read", AdminUnits = "admin-units.read", Changes = "changes.read";
    public static readonly (string Code, string Name)[] All =
    [
        (Addresses, "Đọc địa chỉ số nhà (danh sách, chi tiết, tra cứu chuỗi địa chỉ)"),
        (Streets, "Đọc danh mục tuyến đường"),
        (AdminUnits, "Đọc danh mục đơn vị hành chính"),
        (Changes, "Đọc biến động địa chỉ (đồng bộ)"),
    ];
}

/// <summary>
/// §18 Định dạng chia sẻ địa chỉ cho CSDL quốc gia về dân cư (Công văn 9537/BXD-QLN).
/// TODO: cập nhật theo đặc tả chính thức khi có (tên trường, mã danh mục). Không chứa thông tin cá nhân.
/// </summary>
public record NationalAddressDto(
    string AddressId, string? HouseNumber, string? StreetCode, string? StreetName,
    string? HamletCode, string? HamletName, string CommuneCode, string CommuneName, string ProvinceCode, string ProvinceName,
    string FullAddress, double? Latitude, double? Longitude, string CoordinateSystem,
    string NumberStatus, string ReviewStage, DateOnly? EffectiveDate, DateTime UpdatedAt);

public record IntegrationStreetDto(string Code, string Name, string Type, string? ParentCode, string CommuneCode, double? LengthM, string? StartPoint, string? EndPoint, string Status);
public record IntegrationUnitDto(string Code, string Name, string Level, string? ParentCode);
public record AddressChangeDto(string AddressId, string ChangeType, string? OldNumber, string? NewNumber, string? OldAddress, string? NewAddress,
    string? DecisionNo, DateOnly? EffectiveDate, DateTime ChangedAt);
public record ChangesPage(List<AddressChangeDto> Items, DateTime? NextSince);
public record AddressLookupBody(string Address);
public record PageOf<T>(List<T> Items, int Total, int Page, int PageSize);

public record ApiClientDto(Guid Id, string ClientId, string Name, List<string> Scopes, bool IsActive, DateTime CreatedAt, DateTime? LastUsedAt, int Calls24h);
public record ApiClientInput(string Name, List<string> Scopes, bool IsActive = true);
public record ApiClientSecret(Guid Id, string ClientId, string ClientSecret, string ApiKey);
public record ApiCallDto(DateTime At, string? ClientId, string Method, string Path, int Status, int DurationMs, string? Ip);

public class IntegrationService(AppDbContext db, ISettingsService settings)
{
    // ---------------- Client credentials ----------------

    public static string HashSecret(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret))).ToLowerInvariant();

    /// <summary>Validates "clientId" + secret; constant-time compare of the SHA-256 hash.</summary>
    public async Task<ApiClient?> ValidateAsync(string clientId, string secret, CancellationToken ct)
    {
        db.EnterSystemScope();
        var c = await db.ApiClients.FirstOrDefaultAsync(a => a.ClientId == clientId, ct);
        if (c is null || !c.IsActive) return null;
        var ok = CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(HashSecret(secret)), Encoding.ASCII.GetBytes(c.SecretHash));
        return ok ? c : null;
    }

    public async Task<bool> IsActiveAsync(Guid id, CancellationToken ct)
    {
        db.EnterSystemScope();
        return await db.ApiClients.AnyAsync(a => a.Id == id && a.IsActive, ct);
    }

    public async Task<List<ApiClientDto>> ListClientsAsync(CancellationToken ct)
    {
        var since = DateTime.UtcNow.AddDays(-1);
        var calls = await db.ApiCallLogs.Where(l => l.At >= since && l.ApiClientId != null).GroupBy(l => l.ApiClientId).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        var rows = await db.ApiClients.AsNoTracking().OrderBy(a => a.Name).ToListAsync(ct);
        return rows.Select(a => new ApiClientDto(a.Id, a.ClientId, a.Name, a.Scopes, a.IsActive, a.CreatedAt, a.LastUsedAt, calls.FirstOrDefault(x => x.Key == a.Id)?.N ?? 0)).ToList();
    }

    public async Task<ApiClientSecret> CreateClientAsync(ApiClientInput input, CancellationToken ct)
    {
        Validate(input);
        var c = new ApiClient { Name = input.Name.Trim(), Scopes = input.Scopes.Distinct().ToList(), IsActive = input.IsActive, ClientId = "lgsp-" + DossierService.NewCode(8).ToLowerInvariant() };
        var secret = NewSecret();
        c.SecretHash = HashSecret(secret);
        db.ApiClients.Add(c);
        await db.SaveChangesAsync(ct);
        return new ApiClientSecret(c.Id, c.ClientId, secret, $"{c.ClientId}.{secret}");
    }

    public async Task UpdateClientAsync(Guid id, ApiClientInput input, CancellationToken ct)
    {
        Validate(input);
        var c = await db.ApiClients.FindAsync([id], ct) ?? throw new NotFoundException();
        c.Name = input.Name.Trim(); c.Scopes = input.Scopes.Distinct().ToList(); c.IsActive = input.IsActive;
        await db.SaveChangesAsync(ct);
    }

    public async Task<ApiClientSecret> RotateSecretAsync(Guid id, CancellationToken ct)
    {
        var c = await db.ApiClients.FindAsync([id], ct) ?? throw new NotFoundException();
        var secret = NewSecret();
        c.SecretHash = HashSecret(secret);
        await db.SaveChangesAsync(ct);
        return new ApiClientSecret(c.Id, c.ClientId, secret, $"{c.ClientId}.{secret}");
    }

    public async Task DeleteClientAsync(Guid id, CancellationToken ct)
    {
        var c = await db.ApiClients.FindAsync([id], ct) ?? throw new NotFoundException();
        db.ApiClients.Remove(c);
        await db.SaveChangesAsync(ct);
    }

    public async Task<PageOf<ApiCallDto>> CallsAsync(Guid? clientId, int page, int pageSize, CancellationToken ct)
    {
        var q = db.ApiCallLogs.AsNoTracking();
        if (clientId is { } id) q = q.Where(l => l.ApiClientId == id);
        pageSize = Math.Clamp(pageSize, 1, 200);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(l => l.At).Skip((Math.Max(1, page) - 1) * pageSize).Take(pageSize)
            .Select(l => new ApiCallDto(l.At, l.ClientId, l.Method, l.Path, l.Status, l.DurationMs, l.Ip)).ToListAsync(ct);
        return new PageOf<ApiCallDto>(items, total, page, pageSize);
    }

    private static void Validate(ApiClientInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Length > 200) throw new BusinessException("API_CLIENT_NAME", "Nhập tên hệ thống kết nối (tối đa 200 ký tự)");
        var bad = input.Scopes.Where(s => IntegrationScopes.All.All(a => a.Code != s)).ToList();
        if (input.Scopes.Count == 0 || bad.Count > 0) throw new BusinessException("API_CLIENT_SCOPE", "Phạm vi truy cập không hợp lệ: " + string.Join(", ", bad));
    }

    private static string NewSecret() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    // ---------------- Data services (system scope, no PII) ----------------

    private sealed record Row(string HouseCode, string? CurrentNumber, string? StreetCode, string? StreetName, string? HamletCode, string? HamletName,
        Guid CommuneId, string? NewAddress, double? Lng, double? Lat, NumberStatus NumberStatus, ReviewStage ReviewStage, DateTime CreatedAt, DateTime? UpdatedAt, DateOnly? Effective);

    private IQueryable<Row> Rows(IQueryable<House> q) => q.Select(h => new Row(
        h.HouseCode, h.CurrentNumber, h.Street != null ? h.Street.Code : null, h.Street != null ? h.Street.Name : null,
        h.Hamlet != null ? h.Hamlet.Code : null, h.Hamlet != null ? h.Hamlet.Name : null, h.CommuneId, h.NewAddress,
        h.Location != null ? h.Location.X : null, h.Location != null ? h.Location.Y : null, h.NumberStatus, h.ReviewStage, h.CreatedAt, h.UpdatedAt,
        db.HouseAddressHistory.Where(x => x.HouseId == h.Id).OrderByDescending(x => x.ChangedAt).Select(x => x.EffectiveDate).FirstOrDefault()));

    private async Task<Func<Row, NationalAddressDto>> MapperAsync(CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var units = await db.AdminUnits.AsNoTracking().Select(a => new { a.Id, a.Code, a.Name, a.Level, a.ParentId }).ToListAsync(ct);
        return r =>
        {
            var commune = units.FirstOrDefault(u => u.Id == r.CommuneId);
            var province = commune?.ParentId is { } pid ? units.FirstOrDefault(u => u.Id == pid) : null;
            var provinceName = province?.Name ?? s.ProvinceName;
            var full = r.NewAddress ?? string.Join(", ", new[] { r.CurrentNumber is null ? null : "Số " + r.CurrentNumber, r.StreetName, r.HamletName, commune?.Name, provinceName }
                .Where(x => !string.IsNullOrWhiteSpace(x)));
            return new NationalAddressDto(r.HouseCode, r.CurrentNumber, r.StreetCode, r.StreetName, r.HamletCode, r.HamletName,
                commune?.Code ?? "", commune?.Name ?? "", province?.Code ?? "", provinceName, full,
                r.Lat is null ? null : Math.Round(r.Lat.Value, 7), r.Lng is null ? null : Math.Round(r.Lng.Value, 7), "EPSG:4326",
                r.NumberStatus.ToString(), r.ReviewStage.ToString(), r.Effective, r.UpdatedAt ?? r.CreatedAt);
        };
    }

    private async Task<Guid?> UnitIdAsync(string? code, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        return await db.AdminUnits.Where(a => a.Code == code).Select(a => (Guid?)a.Id).FirstOrDefaultAsync(ct)
            ?? throw new BusinessException("UNIT_NOT_FOUND", $"Không có đơn vị hành chính mã {code}", 404);
    }

    public async Task<PageOf<NationalAddressDto>> AddressesAsync(string? communeCode, string? hamletCode, DateTime? updatedSince, int page, int pageSize, CancellationToken ct)
    {
        db.EnterSystemScope();
        pageSize = Math.Clamp(pageSize, 1, 500);
        page = Math.Max(1, page);
        var q = db.Houses.AsNoTracking();
        if (await UnitIdAsync(communeCode, ct) is { } cid) q = q.Where(h => h.CommuneId == cid);
        if (await UnitIdAsync(hamletCode, ct) is { } hid) q = q.Where(h => h.HamletId == hid);
        if (updatedSince is { } since)
        {
            var u = DateTime.SpecifyKind(since, since.Kind == DateTimeKind.Unspecified ? DateTimeKind.Utc : since.Kind).ToUniversalTime();
            q = q.Where(h => (h.UpdatedAt ?? h.CreatedAt) >= u);
        }
        var total = await q.CountAsync(ct);
        var rows = await Rows(q.OrderBy(h => h.HouseCode).Skip((page - 1) * pageSize).Take(pageSize)).ToListAsync(ct);
        var map = await MapperAsync(ct);
        return new PageOf<NationalAddressDto>(rows.Select(map).ToList(), total, page, pageSize);
    }

    public async Task<NationalAddressDto> AddressAsync(string houseCode, CancellationToken ct)
    {
        db.EnterSystemScope();
        var r = await Rows(db.Houses.AsNoTracking().Where(h => h.HouseCode == houseCode)).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Không tìm thấy địa chỉ");
        return (await MapperAsync(ct))(r);
    }

    /// <summary>Free-text lookup: "15A Hùng Vương, KP 3" → best candidates (exact number first).</summary>
    public async Task<List<NationalAddressDto>> LookupAsync(string address, CancellationToken ct)
    {
        db.EnterSystemScope();
        address = (address ?? "").Trim();
        if (address.Length < 2) throw new BusinessException("LOOKUP_TOO_SHORT", "Nhập chuỗi địa chỉ cần tra cứu");
        if (address.Length > 300) address = address[..300];
        var head = address.Split(',')[0].Trim();
        if (head.StartsWith("số ", StringComparison.OrdinalIgnoreCase)) head = head[3..].Trim();
        var parts = head.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        var hasNum = parts.Length > 0 && HouseNumber.TryParse(parts[0], out var hn);
        var streetText = hasNum ? (parts.Length > 1 ? parts[1] : "") : head;
        var q = db.Houses.AsNoTracking();
        if (hasNum) { var n = HouseNumber.TryParse(parts[0], out var x) ? x.ToString() : null; q = q.Where(h => h.CurrentNumber == n); }
        if (!string.IsNullOrWhiteSpace(streetText))
        {
            var key = "%" + VnText.StreetKey(streetText) + "%";
            q = q.Where(h => h.Street != null && EF.Functions.ILike(EF.Functions.Unaccent(h.Street.Name.ToLower()), key));
        }
        var rows = await Rows(q.OrderBy(h => h.HouseCode).Take(20)).ToListAsync(ct);
        var map = await MapperAsync(ct);
        return rows.Select(map).ToList();
    }

    public async Task<List<IntegrationStreetDto>> StreetsAsync(string? communeCode, CancellationToken ct)
    {
        db.EnterSystemScope();
        var q = db.Streets.AsNoTracking();
        if (await UnitIdAsync(communeCode, ct) is { } cid) q = q.Where(s => s.AdminUnitId == cid);
        return await q.OrderBy(s => s.Code).Select(s => new IntegrationStreetDto(s.Code, s.Name, s.Type.ToString(), s.ParentStreet != null ? s.ParentStreet.Code : null,
            s.AdminUnit != null ? s.AdminUnit.Code : "", s.LengthM, s.StartPointName, s.EndPointName, s.Status)).ToListAsync(ct);
    }

    public async Task<List<IntegrationUnitDto>> UnitsAsync(CancellationToken ct)
    {
        db.EnterSystemScope();
        return await db.AdminUnits.AsNoTracking().OrderBy(a => a.Level).ThenBy(a => a.SortOrder).ThenBy(a => a.Code)
            .Select(a => new IntegrationUnitDto(a.Code, a.Name, a.Level.ToString(), a.Parent != null ? a.Parent.Code : null)).ToListAsync(ct);
    }

    /// <summary>Address changes (number assignment / change / reissue) ordered by time; page with nextSince.</summary>
    public async Task<ChangesPage> ChangesAsync(DateTime since, int limit, CancellationToken ct)
    {
        db.EnterSystemScope();
        limit = Math.Clamp(limit, 1, 1000);
        var u = DateTime.SpecifyKind(since, since.Kind == DateTimeKind.Unspecified ? DateTimeKind.Utc : since.Kind).ToUniversalTime();
        var rows = await (from c in db.HouseAddressHistory.AsNoTracking()
                          join h in db.Houses.AsNoTracking() on c.HouseId equals h.Id
                          where c.ChangedAt > u
                          orderby c.ChangedAt
                          select new AddressChangeDto(h.HouseCode, c.ChangeType.ToString(), c.OldNumber, c.NewNumber, c.OldAddress, c.NewAddress, c.DecisionNo, c.EffectiveDate, c.ChangedAt))
            .Take(limit).ToListAsync(ct);
        return new ChangesPage(rows, rows.Count == limit ? rows[^1].ChangedAt : null);
    }

    public async Task LogCallAsync(ApiCallLog log, CancellationToken ct)
    {
        db.EnterSystemScope();
        db.ApiCallLogs.Add(log);
        if (log.ApiClientId is { } id)
            await db.ApiClients.Where(a => a.Id == id).ExecuteUpdateAsync(s => s.SetProperty(a => a.LastUsedAt, log.At), ct);
        await db.SaveChangesAsync(ct);
    }
}
