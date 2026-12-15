using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using BlueAddress.Application.Common;
using BlueAddress.Application.Features.Geo;
using BlueAddress.Application.Features.Houses;
using BlueAddress.Application.Numbering;
using BlueAddress.Application.Settings;
using BlueAddress.Domain;
using BlueAddress.Infrastructure.Persistence;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;

namespace BlueAddress.Infrastructure.Import;

public record ImportField(string Key, string Label, bool Required, string[] Synonyms);

public class ImportOptions
{
    /// <summary>Hamlet used when the row has none and its coordinates fall outside every hamlet.</summary>
    public Guid? DefaultHamletId { get; set; }
    /// <summary>Skip rows whose street + number already exist (otherwise imported and flagged).</summary>
    public bool SkipDuplicates { get; set; } = true;
    /// <summary>Import rows whose street name is not in the catalogue (kept as raw name for DM-03 reconciliation).</summary>
    public bool AllowUnknownStreet { get; set; } = true;
    public string? Sheet { get; set; }
}

public record RowIssue(string Field, string Level, string Message);
public record RowResult(int Row, string Status, List<RowIssue> Issues, Dictionary<string, string?> Values);

/// <summary>DM-06 Nhập dữ liệu ban đầu (wizard: tải tệp → ghép cột → kiểm tra → nhập → tệp lỗi → hoàn tác lô); DM-03 đối soát tên đường.</summary>
public partial class ImportService(AppDbContext db, ICurrentUser me, IFileStorage storage, IPiiProtector pii, ISettingsService settings, HouseService houses, INotifier notifier)
{
    public static readonly ImportField[] Fields =
    [
        new("hamlet", "Khu phố / ấp", false, ["khu pho", "kp", "ap", "to dan pho", "khu vuc", "thon", "hamlet"]),
        new("street", "Tên đường / hẻm", true, ["ten duong", "duong", "tuyen", "tuyen duong", "duong pho", "hem", "street", "road", "ten tuyen", "name"]),
        new("currentNumber", "Số nhà", false, ["so nha", "so", "sn", "so nha hien tai", "house number", "number", "so moi"]),
        new("ownerName", "Chủ hộ", false, ["chu ho", "ho ten chu ho", "ho ten", "ten chu ho", "chu nha", "owner"]),
        new("representativeName", "Người đại diện", false, ["nguoi dai dien", "dai dien"]),
        new("ownerIdNumber", "Số CCCD", false, ["cccd", "so cccd", "cmnd", "can cuoc", "so dinh danh", "cmnd/cccd"]),
        new("ownerPhone", "Số điện thoại", false, ["dien thoai", "sdt", "so dien thoai", "dt", "phone"]),
        new("oldAddress", "Địa chỉ cũ", false, ["dia chi cu", "dia chi", "address", "dia chi hien tai"]),
        new("newAddress", "Địa chỉ mới", false, ["dia chi moi"]),
        new("householdCount", "Số hộ", false, ["so ho", "ho"]),
        new("floors", "Số tầng", false, ["so tang", "tang"]),
        new("landAreaM2", "Diện tích đất (m²)", false, ["dien tich dat", "dien tich", "dt dat", "dien tich (m2)"]),
        new("floorAreaM2", "Diện tích sàn (m²)", false, ["dien tich san", "dt san"]),
        new("buildingType", "Loại công trình", false, ["loai cong trinh", "loai nha", "ket cau"]),
        new("usageStatus", "Hiện trạng sử dụng", false, ["hien trang", "hien trang su dung", "muc dich su dung"]),
        new("numberStatus", "Trạng thái số nhà", false, ["trang thai", "trang thai so nha", "tinh trang"]),
        new("lng", "Kinh độ", false, ["kinh do", "lng", "lon", "long", "longitude", "x", TabularReader.LngCol]),
        new("lat", "Vĩ độ", false, ["vi do", "lat", "latitude", "y", TabularReader.LatCol]),
        new("notes", "Ghi chú", false, ["ghi chu", "note", "notes"]),
    ];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // ---------- 1. Upload ----------

    public async Task<object> UploadAsync(string fileName, Stream file, string? sheet, CancellationToken ct)
    {
        if (!me.Has(Perms.CatalogImport)) throw new ForbiddenException();
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms, ct);
        if (ms.Length > 50_000_000) throw new BusinessException("FILE_TOO_LARGE", "Tệp tối đa 50 MB");
        var bytes = ms.ToArray();
        var data = TabularReader.Read(fileName, bytes, sheet);
        if (data.Rows.Count == 0) throw new BusinessException("IMPORT_EMPTY", "Không tìm thấy dòng dữ liệu nào trong tệp");
        if (data.Rows.Count > 100_000) throw new BusinessException("IMPORT_TOO_MANY", "Tối đa 100.000 dòng mỗi lần nhập");
        var batch = new ImportBatch
        {
            Kind = "houses", FileName = Path.GetFileName(fileName), ImportedBy = me.UserId, ImportedByName = me.FullName ?? me.Username, CreatedAt = DateTime.UtcNow,
            TotalRows = data.Rows.Count, Status = "Uploaded", SheetName = data.Sheet, ColumnsJson = JsonSerializer.Serialize(data.Columns, Json),
        };
        batch.RowsKey = $"imports/{batch.Id}/rows.json";
        await storage.PutAsync(batch.RowsKey, new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(data.Rows, Json)), "application/json", ct);
        await storage.PutAsync($"imports/{batch.Id}/source{Path.GetExtension(fileName).ToLowerInvariant()}", new MemoryStream(bytes), "application/octet-stream", ct);
        db.ImportBatches.Add(batch);
        await db.SaveChangesAsync(ct);
        return new { batch.Id, batch.FileName, data.Columns, data.Sheets, data.Sheet, Total = data.Rows.Count, Sample = data.Rows.Take(20), Mapping = AutoMap(data.Columns), Fields };
    }

    /// <summary>Header → field by normalized synonyms, then by similarity ≥ 0.8.</summary>
    public static Dictionary<string, string> AutoMap(List<string> columns)
    {
        var map = new Dictionary<string, string>();
        var used = new HashSet<string>();
        foreach (var f in Fields)
        {
            var keys = f.Synonyms.Select(VnText.Key).Append(VnText.Key(f.Label)).ToList();
            var exact = columns.FirstOrDefault(c => !used.Contains(c) && keys.Contains(VnText.Key(c)));
            var col = exact ?? columns.Where(c => !used.Contains(c))
                .Select(c => (c, s: keys.Max(k => VnText.Similarity(k, VnText.Key(c))))).Where(x => x.s >= 0.8).OrderByDescending(x => x.s).Select(x => x.c).FirstOrDefault();
            if (col is null) continue;
            map[f.Key] = col; used.Add(col);
        }
        return map;
    }

    // ---------- 2. Validate ----------

    private sealed class Lookups
    {
        public required List<AdminUnit> Hamlets;
        public required List<Street> Streets;
        public required Dictionary<string, Street> StreetByKey;
        public required Dictionary<string, Guid> BuildingTypes;
        public required Dictionary<string, Guid> UsageStatuses;
        public required HashSet<(Guid, string)> Existing;
        public required AdminUnit Commune;
    }

    private async Task<Lookups> LoadLookupsAsync(CancellationToken ct)
    {
        var commune = me.CommuneId is { } cid ? await db.AdminUnits.AsNoTracking().FirstAsync(a => a.Id == cid, ct)
            : await db.AdminUnits.AsNoTracking().Where(a => a.Level == AdminLevel.Commune).OrderBy(a => a.SortOrder).FirstAsync(ct);
        var hamlets = await db.AdminUnits.AsNoTracking().Where(a => a.ParentId == commune.Id && a.Level == AdminLevel.Hamlet).ToListAsync(ct);
        if (me.Level == AccountLevel.Hamlet) hamlets = hamlets.Where(h => h.Id == me.HamletId).ToList();
        var streets = await db.Streets.AsNoTracking().Where(s => s.AdminUnitId == commune.Id).ToListAsync(ct);
        var byKey = new Dictionary<string, Street>();
        foreach (var s in streets)
            foreach (var k in s.Aliases.Append(s.Name).Select(VnText.StreetKey).Where(k => k.Length > 0))
                byKey.TryAdd(k, s);
        var existing = (await db.Houses.IgnoreQueryFilters().AsNoTracking().Where(h => !h.IsDeleted && h.StreetId != null && h.CurrentNumber != null)
            .Select(h => new { h.StreetId, h.CurrentNumber }).ToListAsync(ct)).Select(x => (x.StreetId!.Value, x.CurrentNumber!.ToUpperInvariant())).ToHashSet();
        return new Lookups
        {
            Commune = commune, Hamlets = hamlets, Streets = streets, StreetByKey = byKey, Existing = existing,
            BuildingTypes = (await db.BuildingTypes.AsNoTracking().ToListAsync(ct)).GroupBy(b => VnText.Key(b.Name)).ToDictionary(g => g.Key, g => g.First().Id),
            UsageStatuses = (await db.UsageStatuses.AsNoTracking().ToListAsync(ct)).GroupBy(b => VnText.Key(b.Name)).ToDictionary(g => g.Key, g => g.First().Id),
        };
    }

    private async Task<(ImportBatch batch, List<Dictionary<string, string?>> rows)> LoadBatchAsync(Guid id, CancellationToken ct)
    {
        var batch = await db.ImportBatches.FirstOrDefaultAsync(b => b.Id == id, ct) ?? throw new NotFoundException("Không tìm thấy lô nhập");
        if (batch.ImportedBy != me.UserId && !me.Has(Perms.UsersManage)) throw new ForbiddenException("Lô nhập của người khác");
        await using var s = await storage.GetAsync(batch.RowsKey!, ct);
        var rows = await JsonSerializer.DeserializeAsync<List<Dictionary<string, string?>>>(s, Json, ct) ?? [];
        return (batch, rows);
    }

    public async Task<object> ValidateAsync(Guid id, Dictionary<string, string> mapping, ImportOptions options, CancellationToken ct)
    {
        var (batch, rows) = await LoadBatchAsync(id, ct);
        if (batch.Status is "Imported" or "Undone") throw new BusinessException("IMPORT_DONE", "Lô đã được nhập");
        if (!mapping.ContainsKey("street")) throw new BusinessException("IMPORT_MAPPING", "Phải ghép cột 'Tên đường / hẻm'");
        var lk = await LoadLookupsAsync(ct);
        var results = Check(rows, mapping, options, lk);
        batch.MappingJson = JsonSerializer.Serialize(mapping, Json);
        batch.OptionsJson = JsonSerializer.Serialize(options, Json);
        batch.Status = "Validated";
        batch.ErrorRows = results.Count(r => r.Status == "error");
        batch.WarningRows = results.Count(r => r.Status == "warning");
        batch.SkippedRows = results.Count(r => r.Status == "skip");
        await db.SaveChangesAsync(ct);
        var unknownStreets = results.SelectMany(r => r.Issues).Where(i => i.Field == "street" && i.Level == "warning").Select(i => i.Message).Distinct().Count();
        return new
        {
            Total = rows.Count, Ok = results.Count(r => r.Status == "ok"), Warning = batch.WarningRows, Error = batch.ErrorRows, Skip = batch.SkippedRows, UnknownStreets = unknownStreets,
            Rows = results.Where(r => r.Status != "ok").Take(2000).Concat(results.Where(r => r.Status == "ok").Take(50)).OrderBy(r => r.Row),
        };
    }

    private List<RowResult> Check(List<Dictionary<string, string?>> rows, Dictionary<string, string> mapping, ImportOptions o, Lookups lk)
    {
        var seen = new Dictionary<(string, string), int>();
        var results = new List<RowResult>(rows.Count);
        for (var i = 0; i < rows.Count; i++)
        {
            var src = rows[i];
            string? Get(string f) => mapping.TryGetValue(f, out var col) && src.TryGetValue(col, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;
            var issues = new List<RowIssue>();
            var vals = new Dictionary<string, string?>();
            foreach (var f in Fields) vals[f.Key] = Get(f.Key);

            // Street
            var street = vals["street"];
            if (street is null) issues.Add(new("street", "error", "Thiếu tên đường"));
            else if (MatchStreet(street, lk) is { } s) { vals["streetId"] = s.Id.ToString(); vals["streetName"] = s.Name; }
            else
            {
                var sug = Suggest(street, lk).FirstOrDefault();
                issues.Add(new("street", o.AllowUnknownStreet ? "warning" : "error",
                    $"Tên đường '{street}' chưa có trong danh mục" + (sug is null ? "" : $" (gần giống '{sug.Name}')") + (o.AllowUnknownStreet ? " — sẽ nhập và chờ đối soát" : "")));
            }

            // Coordinates (auto-swap when lat/lng are reversed)
            if (vals["lng"] is not null || vals["lat"] is not null)
            {
                if (TryNum(vals["lng"], out var x) && TryNum(vals["lat"], out var y))
                {
                    if (x is >= 8 and <= 24 && y is >= 102 and <= 110) { (x, y) = (y, x); issues.Add(new("lng", "warning", "Kinh độ/vĩ độ bị đảo, đã tự sửa")); }
                    if (x is < 102 or > 110 || y is < 8 or > 24) issues.Add(new("lng", "error", "Tọa độ nằm ngoài lãnh thổ Việt Nam"));
                    else { vals["lng"] = x.ToString(CultureInfo.InvariantCulture); vals["lat"] = y.ToString(CultureInfo.InvariantCulture); }
                }
                else issues.Add(new("lng", "error", "Tọa độ không phải số"));
            }

            // Hamlet: by name/code, else by coordinates, else default
            var hamlet = MatchHamlet(vals["hamlet"], lk);
            if (hamlet is null && TryNum(vals["lng"], out var hx) && TryNum(vals["lat"], out var hy))
            {
                var p = GeoMath.Pt(hx, hy);
                hamlet = lk.Hamlets.FirstOrDefault(h => h.Boundary?.Contains(p) == true);
            }
            hamlet ??= o.DefaultHamletId is { } dh ? lk.Hamlets.FirstOrDefault(h => h.Id == dh) : null;
            if (hamlet is null) issues.Add(new("hamlet", "error", vals["hamlet"] is null ? "Không xác định được khu phố (thiếu cột khu phố, tọa độ và khu phố mặc định)" : $"Khu phố '{vals["hamlet"]}' không có trong danh mục hoặc ngoài phạm vi của bạn"));
            else vals["hamletId"] = hamlet.Id.ToString();

            // Number
            if (vals["currentNumber"] is { } num)
            {
                if (HouseNumber.TryParse(num, out var hn)) vals["currentNumber"] = hn.ToString();
                else issues.Add(new("currentNumber", "warning", $"Số nhà '{num}' không đúng định dạng chuẩn (15, 15A, 15/1) — giữ nguyên"));
                if (vals.TryGetValue("streetId", out var sid) && sid is not null)
                {
                    var key = (sid, vals["currentNumber"]!.ToUpperInvariant());
                    if (lk.Existing.Contains((Guid.Parse(sid), key.Item2)))
                        issues.Add(new("currentNumber", o.SkipDuplicates ? "skip" : "warning", $"Số {vals["currentNumber"]} {vals["streetName"]} đã có trong hệ thống" + (o.SkipDuplicates ? " — bỏ qua" : " — sẽ gắn cờ trùng")));
                    else if (seen.TryGetValue(key, out var prevRow))
                        issues.Add(new("currentNumber", "warning", $"Trùng với dòng {prevRow} trong tệp"));
                    else seen[key] = i + 2;
                }
            }
            if (vals["ownerName"] is null && vals["representativeName"] is null) issues.Add(new("ownerName", "warning", "Thiếu chủ hộ / người đại diện"));

            // PII
            if (vals["ownerIdNumber"] is { } cccd)
            {
                var digits = Digits(cccd);
                if (digits.Length == 12) vals["ownerIdNumber"] = digits;
                else if (digits.Length == 11) { vals["ownerIdNumber"] = "0" + digits; issues.Add(new("ownerIdNumber", "warning", "CCCD 11 số (Excel mất số 0 đầu) — đã thêm số 0")); }
                else if (digits.Length == 9) issues.Add(new("ownerIdNumber", "warning", "Số CMND 9 số — vẫn lưu, đề nghị cập nhật CCCD"));
                else { issues.Add(new("ownerIdNumber", "error", $"CCCD '{cccd}' không hợp lệ (12 chữ số)")); }
            }
            if (vals["ownerPhone"] is { } phone)
            {
                var d = Digits(phone);
                if (d.StartsWith("84") && d.Length == 11) d = "0" + d[2..];
                if (d.Length == 9 && d[0] != '0') d = "0" + d;
                if (Regex.IsMatch(d, @"^0\d{9}$")) vals["ownerPhone"] = d;
                else issues.Add(new("ownerPhone", "error", $"Số điện thoại '{phone}' không hợp lệ"));
            }
            foreach (var f in new[] { "householdCount", "floors", "landAreaM2", "floorAreaM2" })
                if (vals[f] is { } v && !TryNum(v, out _)) issues.Add(new(f, "error", $"{Fields.First(x => x.Key == f).Label} '{v}' không phải số"));
            if (vals["buildingType"] is { } bt && !lk.BuildingTypes.ContainsKey(VnText.Key(bt))) issues.Add(new("buildingType", "warning", $"Loại công trình '{bt}' không có trong danh mục — bỏ trống"));
            if (vals["usageStatus"] is { } us && !lk.UsageStatuses.ContainsKey(VnText.Key(us))) issues.Add(new("usageStatus", "warning", $"Hiện trạng '{us}' không có trong danh mục — bỏ trống"));

            var status = issues.Any(x => x.Level == "error") ? "error" : issues.Any(x => x.Level == "skip") ? "skip" : issues.Any(x => x.Level == "warning") ? "warning" : "ok";
            results.Add(new RowResult(i + 2, status, issues, vals));
        }
        return results;
    }

    private static Street? MatchStreet(string name, Lookups lk) => lk.StreetByKey.GetValueOrDefault(VnText.StreetKey(name));

    private static IEnumerable<Street> Suggest(string name, Lookups lk)
    {
        var k = VnText.StreetKey(name);
        return lk.Streets.Select(s => (s, sc: s.Aliases.Append(s.Name).Max(a => VnText.Similarity(VnText.StreetKey(a), k)))).Where(x => x.sc >= 0.6).OrderByDescending(x => x.sc).Select(x => x.s).Take(3);
    }

    private static AdminUnit? MatchHamlet(string? v, Lookups lk)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        var k = VnText.Key(v);
        var digits = Digits(v);
        return lk.Hamlets.FirstOrDefault(h => VnText.Key(h.Name) == k || VnText.Key(h.Code) == k)
               ?? (digits.Length > 0 ? lk.Hamlets.FirstOrDefault(h => Digits(h.Name) == digits.TrimStart('0')) : null);
    }

    private static string Digits(string s) => new(s.Where(char.IsDigit).ToArray());

    public static bool TryNum(string? s, out double v)
    {
        v = 0;
        if (string.IsNullOrWhiteSpace(s)) return false;
        s = s.Trim().Replace(" ", "");
        // "1.234,5" (vi) vs "1,234.5" (en) vs "10,5355" (decimal comma)
        if (s.Contains(',') && s.Contains('.')) s = s.LastIndexOf(',') > s.LastIndexOf('.') ? s.Replace(".", "").Replace(',', '.') : s.Replace(",", "");
        else if (s.Count(c => c == ',') == 1) s = s.Replace(',', '.');
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
    }

    // ---------- 3. Commit ----------

    public async Task<object> CommitAsync(Guid id, CancellationToken ct)
    {
        var (batch, rows) = await LoadBatchAsync(id, ct);
        if (batch.Status != "Validated") throw new BusinessException("IMPORT_NOT_VALIDATED", batch.Status is "Imported" or "Undone" ? "Lô đã được nhập" : "Phải kiểm tra dữ liệu trước khi nhập");
        var mapping = JsonSerializer.Deserialize<Dictionary<string, string>>(batch.MappingJson!, Json)!;
        var options = JsonSerializer.Deserialize<ImportOptions>(batch.OptionsJson!, Json)!;
        var lk = await LoadLookupsAsync(ct);
        var results = Check(rows, mapping, options, lk);
        var s = await settings.GetAsync(ct);
        var now = DateTime.UtcNow;
        var statusIds = await db.RecordStatuses.AsNoTracking().ToDictionaryAsync(r => r.Code, r => r.Id, ct);
        var streetById = lk.Streets.ToDictionary(x => x.Id);
        var hamletById = lk.Hamlets.ToDictionary(x => x.Id);
        var imported = 0;
        AuditInterceptor.Suppress.Value = true;
        try
        {
            foreach (var chunk in results.Where(r => r.Status is "ok" or "warning").Chunk(500))
            {
                foreach (var r in chunk)
                {
                    var v = r.Values;
                    var h = new House
                    {
                        CommuneId = lk.Commune.Id, HamletId = Guid.Parse(v["hamletId"]!), Source = RecordSource.InitialImport, ImportBatchId = batch.Id, CreatedAt = now, CreatedBy = me.UserId,
                        NumberEditableUntil = now.AddHours(s.NumberLockHours), QrToken = HouseService.NewToken(16), Notes = v["notes"],
                        OldAddress = v["oldAddress"] is { } oa ? VnText.Nfc(oa) : null, RepresentativeName = v["representativeName"],
                    };
                    Street? st = v.TryGetValue("streetId", out var sid) && sid is not null ? streetById[Guid.Parse(sid)] : null;
                    if (st is not null) { h.StreetId = st.Id; h.ParentStreetId = st.ParentStreetId; h.PositionType = st.ParentStreetId is null ? PositionType.Frontage : PositionType.Alley; }
                    else h.RawStreetName = VnText.Nfc(v["street"]);
                    if (v["currentNumber"] is { } num)
                    {
                        h.CurrentNumber = num;
                        if (HouseNumber.TryParse(num, out var hn)) { h.MainNumber = hn.Main; h.SubSuffix = hn.Suffix; h.NumberType = hn.IsSub ? NumberType.Sub : NumberType.Main; h.Side = hn.Parity; }
                        h.NumberStatus = ParseNumberStatus(v["numberStatus"]) ?? NumberStatus.HasNumber;
                        if (r.Issues.Any(i => i.Field == "currentNumber" && i.Message.Contains("đã có"))) h.HasRuleWarning = true;
                    }
                    else h.NumberStatus = ParseNumberStatus(v["numberStatus"]) ?? NumberStatus.NoNumber;
                    if (v["ownerName"] is { } on) { h.OwnerName = VnText.Nfc(on); h.OwnerNameUnaccent = VnText.Key(on); }
                    if (v["ownerIdNumber"] is { } idn) { h.OwnerIdNumberEnc = pii.Encrypt(idn); h.OwnerIdNumberHash = pii.Hash(idn); }
                    if (v["ownerPhone"] is { } ph) { h.OwnerPhoneEnc = pii.Encrypt(ph); h.OwnerPhoneHash = pii.Hash(ph); }
                    if (TryNum(v["householdCount"], out var hc)) h.HouseholdCount = (int)hc;
                    if (TryNum(v["floors"], out var fl)) h.Floors = (int)fl;
                    if (TryNum(v["landAreaM2"], out var la)) h.LandAreaM2 = la;
                    if (TryNum(v["floorAreaM2"], out var fa)) h.FloorAreaM2 = fa;
                    if (v["buildingType"] is { } bt && lk.BuildingTypes.TryGetValue(VnText.Key(bt), out var btId)) h.BuildingTypeId = btId;
                    if (v["usageStatus"] is { } us && lk.UsageStatuses.TryGetValue(VnText.Key(us), out var usId)) h.UsageStatusId = usId;
                    if (TryNum(v["lng"], out var x) && TryNum(v["lat"], out var y)) { h.Location = GeoMath.Pt(x, y); h.LocationSource = LocationSource.Manual; }
                    HouseGeo.Recompute(h, st);
                    if (h.Side is null && h.ComputedSide is { } cs && st is not null) h.Side = ParityRules.ParityOf(cs, st.OddSide);
                    var hamletName = hamletById[h.HamletId!.Value].Name;
                    h.NewAddress = v["newAddress"] ?? AddressFormatter.Format(h.CurrentNumber, st?.Name ?? h.RawStreetName, hamletName, lk.Commune.Name, s.ProvinceName);
                    h.StatusId = statusIds.GetValueOrDefault(h.NumberStatus switch { NumberStatus.HasNumber => "HN_HAS", NumberStatus.NoNumber => "HN_NO", NumberStatus.PlannedNew => "HN_PLAN_NEW", _ => "HN_PLAN_CHANGE" });
                    h.HouseCode = await houses.NextHouseCodeAsync(lk.Commune.Code, ct);
                    db.Houses.Add(h);
                    if (h.CurrentNumber is not null)
                        db.HouseAddressHistory.Add(new HouseAddressHistory { HouseId = h.Id, NewNumber = h.CurrentNumber, OldAddress = h.OldAddress, NewAddress = h.NewAddress, ChangeType = AddressChangeType.New, Reason = $"Nhập từ tệp {batch.FileName}", ChangedBy = me.UserId, ChangedByName = me.FullName, ChangedAt = now });
                    imported++;
                }
                await db.SaveChangesAsync(ct);
                db.ChangeTracker.Clear();
            }
        }
        finally { AuditInterceptor.Suppress.Value = false; }

        batch = await db.ImportBatches.FirstAsync(b => b.Id == id, ct);
        batch.ImportedRows = imported; batch.Status = "Imported"; batch.ImportedAt = now;
        batch.ErrorRows = results.Count(r => r.Status == "error"); batch.SkippedRows = results.Count(r => r.Status == "skip"); batch.WarningRows = results.Count(r => r.Status == "warning");
        if (batch.ErrorRows + batch.SkippedRows > 0)
        {
            batch.ErrorFileKey = $"imports/{batch.Id}/errors.xlsx";
            await storage.PutAsync(batch.ErrorFileKey, new MemoryStream(BuildErrorFile(batch, rows, results)), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", ct);
        }
        db.AuditLogs.Add(new AuditLog { At = now, UserId = me.UserId, Username = me.Username, Ip = me.Ip, UserAgent = me.UserAgent, EntityType = nameof(ImportBatch), EntityId = batch.Id.ToString(), Action = "Import",
            Summary = $"Nhập {imported}/{rows.Count} hồ sơ từ tệp {batch.FileName} ({batch.ErrorRows} lỗi, {batch.SkippedRows} bỏ qua)" });
        await db.SaveChangesAsync(ct);
        await notifier.BroadcastAsync("houses");
        return new { batch.Id, Imported = imported, Errors = batch.ErrorRows, Skipped = batch.SkippedRows, Warnings = batch.WarningRows, HasErrorFile = batch.ErrorFileKey is not null };
    }

    private static NumberStatus? ParseNumberStatus(string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        var k = VnText.Key(v);
        foreach (var (code, label) in EnumLabels.All[nameof(NumberStatus)])
            if (VnText.Key(label) == k || code.Equals(v, StringComparison.OrdinalIgnoreCase)) return Enum.Parse<NumberStatus>(code);
        return k.Contains("chua") ? NumberStatus.NoNumber : k.Contains("moi") ? NumberStatus.PlannedNew : k.Contains("doi") ? NumberStatus.PlannedChange : null;
    }

    /// <summary>Original columns + row number + error description, so the commune can fix and re-import only the failed rows.</summary>
    private static byte[] BuildErrorFile(ImportBatch batch, List<Dictionary<string, string?>> rows, List<RowResult> results)
    {
        var cols = JsonSerializer.Deserialize<List<string>>(batch.ColumnsJson!, Json)!;
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Loi");
        ws.Cell(1, 1).Value = "Dòng trong tệp gốc"; ws.Cell(1, 2).Value = "Tình trạng"; ws.Cell(1, 3).Value = "Mô tả lỗi";
        for (var c = 0; c < cols.Count; c++) ws.Cell(1, c + 4).Value = cols[c];
        ws.Row(1).Style.Font.Bold = true; ws.Row(1).Style.Fill.BackgroundColor = XLColor.FromHtml("#FDE2E1");
        var r = 2;
        foreach (var res in results.Where(x => x.Status is "error" or "skip"))
        {
            ws.Cell(r, 1).Value = res.Row;
            ws.Cell(r, 2).Value = res.Status == "error" ? "Lỗi" : "Bỏ qua";
            ws.Cell(r, 3).Value = string.Join("; ", res.Issues.Where(i => i.Level is "error" or "skip").Select(i => i.Message));
            var src = rows[res.Row - 2];
            for (var c = 0; c < cols.Count; c++) { var cell = ws.Cell(r, c + 4); cell.Value = src.GetValueOrDefault(cols[c]) ?? ""; cell.Style.NumberFormat.Format = "@"; }
            r++;
        }
        ws.Columns(1, 3).AdjustToContents(); ws.Column(3).Width = Math.Min(80, ws.Column(3).Width);
        ws.SheetView.FreezeRows(1);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public async Task<(Stream, string)> ErrorFileAsync(Guid id, CancellationToken ct)
    {
        var b = await db.ImportBatches.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        if (b.ErrorFileKey is null) throw new NotFoundException("Lô nhập không có dòng lỗi");
        return (await storage.GetAsync(b.ErrorFileKey, ct), $"loi-nhap-{Path.GetFileNameWithoutExtension(b.FileName)}.xlsx");
    }

    // ---------- 4. Undo ----------

    public async Task<object> UndoAsync(Guid id, string reason, bool force, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("VALIDATION", "Phải nhập lý do hoàn tác");
        var batch = await db.ImportBatches.FirstOrDefaultAsync(b => b.Id == id, ct) ?? throw new NotFoundException();
        if (batch.ImportedBy != me.UserId && !me.Has(Perms.UsersManage)) throw new ForbiddenException("Chỉ người nhập hoặc quản trị được hoàn tác");
        if (batch.Status != "Imported") throw new BusinessException("IMPORT_NOT_UNDOABLE", "Lô chưa nhập hoặc đã hoàn tác");
        var list = await db.Houses.IgnoreQueryFilters().Where(h => h.ImportBatchId == id && !h.IsDeleted).ToListAsync(ct);
        var touched = list.Count(h => h.UpdatedAt is not null || h.ReviewStage != ReviewStage.Proposed);
        if (touched > 0 && !force)
            throw new BusinessException("IMPORT_UNDO_TOUCHED", $"{touched} hồ sơ của lô đã được chỉnh sửa hoặc duyệt sau khi nhập. Xác nhận hoàn tác cả các hồ sơ này?", 409);
        var now = DateTime.UtcNow;
        AuditInterceptor.Suppress.Value = true;
        try
        {
            foreach (var h in list) { h.IsDeleted = true; h.DeletedAt = now; h.DeletedBy = me.UserId; }
            batch.Status = "Undone"; batch.UndoneAt = now; batch.UndoneBy = me.UserId; batch.UndoReason = reason;
            await db.SaveChangesAsync(ct);
        }
        finally { AuditInterceptor.Suppress.Value = false; }
        db.AuditLogs.Add(new AuditLog { At = now, UserId = me.UserId, Username = me.Username, Ip = me.Ip, EntityType = nameof(ImportBatch), EntityId = id.ToString(), Action = "Delete", Summary = $"Hoàn tác lô nhập {batch.FileName}: xóa {list.Count} hồ sơ. Lý do: {reason}" });
        await db.SaveChangesAsync(ct);
        await notifier.BroadcastAsync("houses");
        return new { removed = list.Count };
    }

    // ---------- DM-03 street-name reconciliation ----------

    /// <summary>Raw street names (houses not linked to a catalogued street) with counts and suggestions.</summary>
    public async Task<object> UnmatchedStreetsAsync(CancellationToken ct)
    {
        var lk = await LoadLookupsAsync(ct);
        var raw = await db.Houses.AsNoTracking().Where(h => h.StreetId == null && h.RawStreetName != null)
            .GroupBy(h => h.RawStreetName!).Select(g => new { Name = g.Key, Count = g.Count() }).ToListAsync(ct);
        return raw.GroupBy(r => VnText.StreetKey(r.Name)).Select(g => new
        {
            Key = g.Key, Names = g.Select(x => x.Name).ToList(), Count = g.Sum(x => x.Count),
            Suggestions = Suggest(g.First().Name, lk).Select(s => new { s.Id, s.Name, Score = Math.Round(s.Aliases.Append(s.Name).Max(a => VnText.Similarity(VnText.StreetKey(a), g.Key)), 2) }),
        }).OrderByDescending(x => x.Count);
    }

    /// <summary>Assigns every house with one of these raw names to a street and remembers the names as aliases.</summary>
    public async Task<object> ReconcileAsync(List<string> names, Guid streetId, CancellationToken ct)
    {
        if (!me.Has(Perms.StreetsManage)) throw new ForbiddenException();
        var st = await db.Streets.FirstOrDefaultAsync(s => s.Id == streetId, ct) ?? throw new NotFoundException("Tuyến không tồn tại");
        var list = await db.Houses.Where(h => h.StreetId == null && h.RawStreetName != null && names.Contains(h.RawStreetName)).ToListAsync(ct);
        var s = await settings.GetAsync(ct);
        var commune = await db.AdminUnits.AsNoTracking().FirstAsync(a => a.Id == st.AdminUnitId, ct);
        var hamlets = await db.AdminUnits.AsNoTracking().Where(a => a.ParentId == commune.Id).ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        foreach (var h in list)
        {
            h.StreetId = st.Id; h.ParentStreetId = st.ParentStreetId;
            HouseGeo.Recompute(h, st);
            h.NewAddress = AddressFormatter.Format(h.CurrentNumber, st.Name, h.HamletId is { } hid ? hamlets.GetValueOrDefault(hid) : null, commune.Name, s.ProvinceName);
            h.RawStreetName = null;
        }
        foreach (var n in names.Where(n => VnText.StreetKey(n) != VnText.StreetKey(st.Name) && !st.Aliases.Contains(n))) st.Aliases = [.. st.Aliases, n];
        await db.SaveChangesAsync(ct);
        await notifier.BroadcastAsync("houses");
        return new { updated = list.Count };
    }

    /// <summary>Blank template with every importable column + one example row.</summary>
    public static byte[] Template()
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("HoSoSoNha");
        string[] example = ["Khu phố 1", "Hùng Vương", "15A", "Nguyễn Văn A", "", "072200001234", "0912345678", "Số 15A, KP1, Phường 1, TP Tây Ninh", "", "1", "2", "80", "150", "Nhà ở riêng lẻ", "Để ở", "Đã có số", "106.4123", "10.5360", ""];
        for (var i = 0; i < Fields.Length; i++)
        {
            ws.Cell(1, i + 1).Value = Fields[i].Label + (Fields[i].Required ? " *" : "");
            ws.Cell(2, i + 1).Value = example[i];
            ws.Cell(2, i + 1).Style.NumberFormat.Format = "@";
        }
        ws.Row(1).Style.Font.Bold = true; ws.Row(1).Style.Fill.BackgroundColor = XLColor.FromHtml("#DCEBFF");
        ws.Columns().AdjustToContents(); ws.SheetView.FreezeRows(1);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public async Task<object> ListAsync(CancellationToken ct)
        => await db.ImportBatches.AsNoTracking().Where(b => me.Has(Perms.UsersManage) || b.ImportedBy == me.UserId).OrderByDescending(b => b.CreatedAt).Take(200)
            .Select(b => new { b.Id, b.FileName, b.SheetName, b.Status, b.TotalRows, b.ImportedRows, b.ErrorRows, b.WarningRows, b.SkippedRows, b.CreatedAt, b.ImportedAt, b.ImportedByName, b.UndoneAt, b.UndoReason, HasErrorFile = b.ErrorFileKey != null }).ToListAsync(ct);
}
