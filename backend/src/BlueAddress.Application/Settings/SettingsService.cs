using System.Text.Json;
using System.Text.Json.Nodes;
using BlueAddress.Application.Common;
using BlueAddress.Domain;
using Microsoft.EntityFrameworkCore;

namespace BlueAddress.Application.Settings;

/// <summary>QT-08 / QT-09: typed view over system_settings with defaults. Values are editable without code change.</summary>
public class AppSettings
{
    public string UnitName { get; set; } = "UBND Phường Tân An";
    public string ProvinceName { get; set; } = "Tỉnh Tây Ninh";
    public string? LogoUrl { get; set; }
    public string AppTitle { get; set; } = "BlueAddress – Hệ thống quản lý số nhà và địa chỉ số";
    public string PortalUrl { get; set; } = "http://localhost:8480/tra-cuu";
    // Map (QT-09)
    public string WebMapKey { get; set; } = "";
    public string MobileMapKey { get; set; } = "";
    public string StreetBasemap { get; set; } = "osm";
    public string SatelliteBasemap { get; set; } = "esri";
    public string FallbackBasemap { get; set; } = "esri-street";
    public bool PoiEnabled { get; set; } = true;
    public string RoutingProvider { get; set; } = "osrm";
    public double[] OfficeLocation { get; set; } = [106.4139, 10.5359];
    public string OfficeName { get; set; } = "Trụ sở UBND phường";
    // Numbering rules
    public Side DefaultOddSide { get; set; } = Side.Left;
    public SubSuffixStyle SubSuffixStyle { get; set; } = SubSuffixStyle.Letter;
    public int NumberLockHours { get; set; } = 48;
    public int NearbyRadiusM { get; set; } = 500;
    public int GpsAccuracyThresholdM { get; set; } = 15;
    public int FarFromStreetM { get; set; } = 100;
    public List<PhotoType> RequiredPhotoTypes { get; set; } = [PhotoType.Facade];
    // Security
    public int MaxFailedLogins { get; set; } = 5;
    public int LockoutMinutes { get; set; } = 15;
    // Dossier
    public int DossierDueDays { get; set; } = 10;
    public Dictionary<string, int> DossierStepHours { get; set; } = new()
    {
        ["Receive"] = 8, ["Assign"] = 8, ["Appraise"] = 24, ["Survey"] = 48, ["ApproveNumber"] = 24, ["IssuePlate"] = 48, ["Return"] = 8,
    };
    // Certificate template (HC)
    public string CertTitle { get; set; } = "GIẤY CHỨNG NHẬN SỐ NHÀ";
    /// <summary>Issuing body, one line per row of the header (e.g. "ỦY BAN NHÂN DÂN\nPHƯỜNG TÂN AN").</summary>
    public string CertIssuer { get; set; } = "ỦY BAN NHÂN DÂN\nPHƯỜNG TÂN AN";
    public string CertSignerTitle { get; set; } = "TM. ỦY BAN NHÂN DÂN\nCHỦ TỊCH";
    public string CertSignerName { get; set; } = "";
    /// <summary>Legal basis lines printed on the certificate (TT 08/2024/TT-BXD annex layout); one per line.</summary>
    public string CertLegalBasis { get; set; } = "Căn cứ Thông tư số 08/2024/TT-BXD ngày 09 tháng 8 năm 2024 của Bộ trưởng Bộ Xây dựng hướng dẫn đánh số và gắn biển số nhà, công trình xây dựng (được sửa đổi, bổ sung bởi Thông tư số 09/2025/TT-BXD);\nXét đề nghị của người có tên dưới đây và kết quả thẩm định của cơ quan chuyên môn,";
    /// <summary>Certificate number suffix, e.g. "12/GCN-SN".</summary>
    public string CertNumberSuffix { get; set; } = "GCN-SN";
    /// <summary>Signature provider used by the "Ký số" button: demo | remote.</summary>
    public string SignatureProvider { get; set; } = "demo";
    public double[] QrLabelSizeMm { get; set; } = [50, 30];
}

public interface ISettingsService
{
    Task<AppSettings> GetAsync(CancellationToken ct = default);
    Task<AppSettings> UpdateAsync(JsonObject patch, CancellationToken ct = default);
    void Invalidate();
}

public class SettingsService(IAppDbContext db, ICurrentUser user) : ISettingsService
{
    private static AppSettings? _cache;
    private static DateTime _cacheAt;
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    public async Task<AppSettings> GetAsync(CancellationToken ct = default)
    {
        if (_cache is not null && DateTime.UtcNow - _cacheAt < TimeSpan.FromSeconds(30)) return _cache;
        var rows = await db.SystemSettings.AsNoTracking().ToListAsync(ct);
        var node = JsonSerializer.SerializeToNode(new AppSettings(), Json)!.AsObject();
        foreach (var r in rows)
        {
            var key = node.Select(kv => kv.Key).FirstOrDefault(k => string.Equals(k, r.Key, StringComparison.OrdinalIgnoreCase));
            if (key is not null) node[key] = JsonNode.Parse(r.ValueJson);
        }
        _cache = node.Deserialize<AppSettings>(Json) ?? new AppSettings();
        _cacheAt = DateTime.UtcNow;
        return _cache;
    }

    public async Task<AppSettings> UpdateAsync(JsonObject patch, CancellationToken ct = default)
    {
        var known = JsonSerializer.SerializeToNode(new AppSettings(), Json)!.AsObject().Select(kv => kv.Key).ToList();
        foreach (var (k, v) in patch)
        {
            var key = known.FirstOrDefault(x => string.Equals(x, k, StringComparison.OrdinalIgnoreCase))
                      ?? throw new BusinessException("SETTING_UNKNOWN", $"Tham số '{k}' không tồn tại");
            var row = await db.SystemSettings.FirstOrDefaultAsync(s => s.Key == key, ct);
            if (row is null) { row = new SystemSetting { Key = key }; db.SystemSettings.Add(row); }
            row.ValueJson = v?.ToJsonString() ?? "null";
            row.UpdatedAt = DateTime.UtcNow; row.UpdatedBy = user.UserId;
        }
        await db.SaveChangesAsync(ct);
        Invalidate();
        var s = await GetAsync(ct);
        // Validate by round trip
        return s;
    }

    public void Invalidate() => _cache = null;
}
