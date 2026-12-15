using BlueAddress.Application.Common;
using BlueAddress.Application.Features.Geo;
using BlueAddress.Application.Features.Houses;
using BlueAddress.Application.Numbering;
using BlueAddress.Domain;
using BlueAddress.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NetTopologySuite.Geometries;

namespace BlueAddress.Infrastructure.Seed;

/// <summary>
/// Demo data (SPEC §16): ~30 streets (12 roads + hẻm) digitised inside Phường Tân An, ~3000 houses with numbers,
/// a mix of statuses, sub-numbers, intentional duplicates / parity errors (for rule warnings), plates and review stages.
/// Street geometry is simulated (Overpass is not reachable from every network) — replace with tools/osm-streets-import.
/// </summary>
public class DemoSeeder(AppDbContext db, IPiiProtector pii, ILogger<DemoSeeder> log)
{
    private static readonly string[] HoList = ["Nguyễn", "Trần", "Lê", "Phạm", "Huỳnh", "Hoàng", "Phan", "Võ", "Đặng", "Bùi", "Đỗ", "Hồ", "Ngô", "Dương", "Lý", "Trương", "Đoàn", "Lâm"];
    private static readonly string[] Dem = ["Văn", "Thị", "Minh", "Thanh", "Ngọc", "Hữu", "Quốc", "Thị Kim", "Hoàng", "Đức", "Thị Mỹ", "Công"];
    private static readonly string[] Ten = ["An", "Bình", "Cường", "Dũng", "Hà", "Hải", "Hạnh", "Hòa", "Hùng", "Hương", "Khánh", "Lan", "Linh", "Long", "Mai", "Nam", "Nga", "Phúc", "Phương", "Quang", "Sơn", "Tâm", "Thảo", "Thắng", "Trang", "Trung", "Tuấn", "Vân", "Việt", "Yến"];

    // (name, from (lng,lat), to (lng,lat)) — inside the commune box 106.4025–106.4245 × 10.5283–10.5427.
    private static readonly (string Code, string Name, double X1, double Y1, double X2, double Y2, string Start, string End)[] Roads =
    [
        ("D01", "Hùng Vương", 106.4030, 10.5300, 106.4240, 10.5306, "Ngã ba Cầu Tân An", "Vòng xoay Tân An"),
        ("D02", "Nguyễn Huệ", 106.4030, 10.5330, 106.4240, 10.5334, "Đường Võ Văn Tần", "Bến xe Tân An"),
        ("D03", "Cách Mạng Tháng Tám", 106.4030, 10.5358, 106.4240, 10.5354, "Chợ Tân An", "Ngã tư Bình Minh"),
        ("D04", "Trần Hưng Đạo", 106.4030, 10.5382, 106.4240, 10.5388, "UBND phường", "Trường THCS Tân An"),
        ("D05", "Lê Lợi", 106.4030, 10.5404, 106.4240, 10.5400, "Công viên Tân An", "Đường 30 Tháng 4"),
        ("D06", "Phạm Văn Đồng", 106.4030, 10.5420, 106.4240, 10.5422, "Cầu Rạch Rễ", "Khu dân cư Tân An"),
        ("D07", "Võ Văn Tần", 106.4045, 10.5288, 106.4049, 10.5424, "Quốc lộ 22", "Khu phố 1"),
        ("D08", "30 Tháng 4", 106.4085, 10.5288, 106.4081, 10.5424, "Đường Hùng Vương", "Đường Phạm Văn Đồng"),
        ("D09", "Nguyễn Trãi", 106.4125, 10.5288, 106.4131, 10.5424, "Đường Hùng Vương", "Khu phố 2"),
        ("D10", "Lý Thường Kiệt", 106.4168, 10.5288, 106.4164, 10.5424, "Trạm y tế phường", "Khu phố 3"),
        ("D11", "Hai Bà Trưng", 106.4205, 10.5288, 106.4209, 10.5424, "Đường Hùng Vương", "Đường Phạm Văn Đồng"),
        ("D12", "Điện Biên Phủ", 106.4232, 10.5288, 106.4230, 10.5424, "Ngã ba Cầu Tân An", "Khu phố 4"),
    ];

    public async Task SeedIfEmptyAsync(CancellationToken ct = default)
    {
        db.EnterSystemScope();
        if (await db.Streets.IgnoreQueryFilters().AnyAsync(ct) || await db.Houses.IgnoreQueryFilters().AnyAsync(ct)) return;
        var commune = await db.AdminUnits.FirstOrDefaultAsync(a => a.Level == AdminLevel.Commune, ct);
        if (commune is null) return;
        var hamlets = await db.AdminUnits.Where(a => a.ParentId == commune.Id).OrderBy(a => a.SortOrder).ToListAsync(ct);
        var statuses = await db.RecordStatuses.ToDictionaryAsync(s => s.Code, s => s.Id, ct);
        var buildingTypes = await db.BuildingTypes.Select(b => b.Id).ToListAsync(ct);
        var usage = await db.UsageStatuses.Select(b => b.Id).ToListAsync(ct);
        var admin = await db.Users.Where(u => u.Username == "admin").Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);
        var rnd = new Random(20260415);
        var t0 = DateTime.UtcNow;
        AuditInterceptor.Suppress.Value = true;
        try
        {
            // ---- Streets (DM-02) ----
            var streets = new List<Street>();
            foreach (var r in Roads)
                streets.Add(NewStreet(r.Code, r.Name, StreetType.Duong, null, Wiggle(r.X1, r.Y1, r.X2, r.Y2, 6, rnd), commune.Id, r.Start, r.End));
            // 18 hẻm: perpendicular branches off the main roads (named per TT 08/2024 after the house number at the mouth).
            var alleys = new List<(Street parent, double at, Side side, double len)>();
            for (var i = 0; i < 18; i++)
            {
                var parent = streets[i % 6]; // horizontal roads
                var at = 120 + (i / 6) * 520 + rnd.Next(0, 180);
                alleys.Add((parent, at, i % 2 == 0 ? Side.Left : Side.Right, 110 + rnd.Next(0, 90)));
            }
            var gf = GeoMath.Factory;
            var alleyIdx = 0;
            foreach (var (parent, at, side, len) in alleys)
            {
                var mouth = GeoMath.PointAt(parent.Geometry!, at, side, 0);
                var end = GeoMath.PointAt(parent.Geometry!, at, side, len);
                var line = gf.CreateLineString([mouth.Coordinate, new Coordinate((mouth.X + end.X) / 2 + 0.00004, (mouth.Y + end.Y) / 2), end.Coordinate]);
                // Number at the mouth computed after houses exist — placeholder name updated below.
                var s = NewStreet($"H{++alleyIdx:00}", $"Hẻm {parent.Name} {alleyIdx}", StreetType.Hem, parent.Id, line, commune.Id, $"Đường {parent.Name}", "Cuối hẻm");
                s.ParentStreetId = parent.Id;
                streets.Add(s);
            }
            foreach (var s in streets)
            {
                s.LengthM = HouseGeo.StreetLength(s.Geometry);
                foreach (var h in hamlets.Where(h => h.Boundary is not null && h.Boundary.Intersects(s.Geometry)))
                    s.Hamlets.Add(new StreetHamlet { StreetId = s.Id, HamletId = h.Id });
            }
            db.Streets.AddRange(streets);
            await db.SaveChangesAsync(ct);

            // Street signs (DM-07)
            foreach (var s in streets.Take(12))
            {
                db.StreetSigns.Add(new StreetSign { StreetId = s.Id, Location = GeoMath.PointAt(s.Geometry!, 5, Side.Left, 8), Status = StreetSignStatus.Installed, InstalledAt = t0.AddDays(-200) });
                db.StreetSigns.Add(new StreetSign { StreetId = s.Id, Location = GeoMath.PointAt(s.Geometry!, s.LengthM!.Value - 5, Side.Right, 8), Status = rnd.Next(4) == 0 ? StreetSignStatus.Damaged : StreetSignStatus.Installed, InstalledAt = t0.AddDays(-200) });
            }

            // ---- Houses (HS) ----
            var houses = new List<House>();
            var plates = new List<HousePlate>();
            var counter = 0;
            foreach (var s in streets)
            {
                var length = s.LengthM!.Value;
                var isAlley = s.Type == StreetType.Hem;
                var spacing = isAlley ? 9.0 : 10.5;
                foreach (var side in new[] { Side.Left, Side.Right })
                {
                    var parity = ParityRules.ParityOf(side, s.OddSide);
                    var n = parity == Parity.Odd ? 1 : 2;
                    for (var ch = 6 + rnd.NextDouble() * 4; ch < length - 4; ch += spacing + rnd.NextDouble() * 5)
                    {
                        // Leave the alley mouths free on main roads.
                        if (!isAlley && alleys.Any(a => a.parent == s && a.side == side && Math.Abs(a.at - ch) < 6)) { n += 2; continue; }
                        var p = GeoMath.PointAt(s.Geometry!, ch, side, isAlley ? 7 + rnd.NextDouble() * 3 : 13 + rnd.NextDouble() * 6);
                        var hamlet = hamlets.FirstOrDefault(h => h.Boundary!.Contains(p)) ?? hamlets[0];
                        var roll = rnd.NextDouble();
                        var h = new House
                        {
                            Id = Guid.CreateVersion7(), CommuneId = commune.Id, HamletId = hamlet.Id, StreetId = s.Id, ParentStreetId = s.ParentStreetId,
                            PositionType = isAlley ? PositionType.Alley : PositionType.Frontage, Location = p, LocationAccuracyM = Math.Round(3 + rnd.NextDouble() * 8, 1),
                            LocationSource = LocationSource.Gps, Source = RecordSource.InitialImport, HouseholdCount = 1 + (rnd.Next(10) == 0 ? 1 : 0),
                            Floors = 1 + rnd.Next(4), LandAreaM2 = Math.Round(60 + rnd.NextDouble() * 160, 1), BuildingTypeId = buildingTypes.Count > 0 ? buildingTypes[rnd.Next(buildingTypes.Count)] : null,
                            UsageStatusId = usage.Count > 0 ? usage[rnd.Next(Math.Min(2, usage.Count))] : null, NeedsPlate = true,
                            CreatedAt = t0.AddDays(-rnd.Next(5, 240)).AddMinutes(-rnd.Next(0, 1440)), CreatedBy = admin,
                        };
                        h.FloorAreaM2 = Math.Round(h.LandAreaM2!.Value * h.Floors!.Value * 0.8, 1);
                        h.NumberEditableUntil = h.CreatedAt.AddHours(48);
                        HouseGeo.Recompute(h, s);
                        var owner = Name(rnd);
                        h.OwnerName = owner; h.OwnerNameUnaccent = VnText.Key(owner);
                        if (rnd.Next(5) > 0)
                        {
                            var cccd = "0" + (72 + rnd.Next(0, 2)).ToString("00") + rnd.Next(0, 2) + rnd.Next(10_000_000, 99_999_999).ToString("00000000");
                            h.OwnerIdNumberEnc = pii.Encrypt(cccd); h.OwnerIdNumberHash = pii.Hash(cccd);
                        }
                        if (rnd.Next(3) > 0)
                        {
                            var phone = "09" + rnd.Next(10_000_000, 99_999_999);
                            h.OwnerPhoneEnc = pii.Encrypt(phone); h.OwnerPhoneHash = pii.Hash(phone);
                        }
                        if (roll < 0.10)
                        {
                            h.NumberStatus = NumberStatus.NoNumber; // chưa có số
                            h.OldAddress = $"Tổ {rnd.Next(1, 20)}, ấp cũ {hamlet.Name.Replace("Khu phố", "").Trim()}, xã Tân An cũ";
                        }
                        else
                        {
                            // ~7 % are sub-numbers squeezed in after the previous main number (e.g. 13A after 13).
                            string number;
                            if (roll < 0.17 && n > 2) number = (n - 2) + "A";
                            else { number = n.ToString(); n += 2; }
                            h.CurrentNumber = number;
                            if (HouseNumber.TryParse(number, out var hn)) { h.MainNumber = hn.Main; h.SubSuffix = hn.Suffix; h.NumberType = hn.IsSub ? NumberType.Sub : NumberType.Main; }
                            h.Side = parity;
                            h.NumberStatus = roll < 0.22 ? NumberStatus.PlannedNew : roll < 0.27 ? NumberStatus.PlannedChange : NumberStatus.HasNumber;
                            h.OldAddress = $"Số {rnd.Next(1, 400)}, tổ {rnd.Next(1, 20)}, {hamlet.Name}, xã Tân An cũ";
                        }
                        h.StatusId = statuses.GetValueOrDefault(h.NumberStatus switch
                        {
                            NumberStatus.HasNumber => "HN_HAS", NumberStatus.NoNumber => "HN_NO", NumberStatus.PlannedNew => "HN_PLAN_NEW", _ => "HN_PLAN_CHANGE",
                        });
                        h.NewAddress = AddressFormatter.Format(h.CurrentNumber, s.Name, hamlet.Name, commune.Name, "Tỉnh Tây Ninh");
                        var stageRoll = rnd.NextDouble();
                        h.ReviewStage = stageRoll < 0.45 ? ReviewStage.Signed : stageRoll < 0.65 ? ReviewStage.Approved : stageRoll < 0.78 ? ReviewStage.Checked : stageRoll < 0.98 ? ReviewStage.Proposed : ReviewStage.Rejected;
                        if (h.ReviewStage == ReviewStage.Proposed && rnd.Next(2) == 0) h.SubmittedAt = h.CreatedAt.AddDays(1);
                        if (rnd.Next(60) == 0) { h.NeedsResurvey = true; h.ResurveyReason = "Vị trí điểm chưa khớp thực địa, đề nghị đo lại"; h.ResurveyMarkedAt = t0.AddDays(-3); }
                        h.HouseCode = $"{commune.Code}-{++counter:000000}";
                        h.QrToken = HouseService.NewToken(16);
                        h.StandardizedAddressJson = System.Text.Json.JsonSerializer.Serialize(new { number = h.CurrentNumber, street = s.Name, hamlet = hamlet.Name, commune = commune.Name, province = "Tỉnh Tây Ninh" });
                        houses.Add(h);

                        // Plates for houses that already have their number.
                        if (h.NumberStatus == NumberStatus.HasNumber && h.ReviewStage is ReviewStage.Signed or ReviewStage.Approved)
                        {
                            var pr = rnd.NextDouble();
                            var pl = new HousePlate
                            {
                                HouseId = h.Id, PlateNumber = $"{h.CurrentNumber}/{s.Code}", IssueType = PlateIssueType.New, IssuedAt = h.CreatedAt.AddDays(10),
                                Status = pr < 0.55 ? PlateStatus.Installed : pr < 0.65 ? PlateStatus.NotInstalled : PlateStatus.Issued,
                            };
                            if (pl.Status == PlateStatus.Installed) { pl.InstalledAt = pl.IssuedAt.AddDays(rnd.Next(3, 30)); pl.Location = h.Location; }
                            if (pl.Status == PlateStatus.NotInstalled) pl.NotInstalledReason = "Chủ nhà vắng mặt";
                            h.PlateStatus = pl.Status;
                            plates.Add(pl);
                        }
                    }
                }
            }
            // Intentional rule errors for the warning list (tình huống 9): duplicates and wrong parity.
            var numbered = houses.Where(h => h.CurrentNumber is not null && h.NumberType == NumberType.Main).ToList();
            for (var i = 0; i < 6; i++)
            {
                var a = numbered[rnd.Next(numbered.Count)];
                var b = numbered.FirstOrDefault(x => x.StreetId == a.StreetId && x != a && x.Side == a.Side && Math.Abs((x.ChainageM ?? 0) - (a.ChainageM ?? 0)) < 40);
                if (b is null) continue;
                b.CurrentNumber = a.CurrentNumber; b.MainNumber = a.MainNumber; b.HasRuleWarning = true; a.HasRuleWarning = true;
            }
            for (var i = 0; i < 4; i++)
            {
                var a = numbered[rnd.Next(numbered.Count)];
                a.MainNumber += 1; a.CurrentNumber = a.MainNumber.ToString();
            }
            db.Houses.AddRange(houses);
            db.HousePlates.AddRange(plates);
            await db.SaveChangesAsync(ct);
            foreach (var pl in plates)
            {
                db.HousePlateEvents.Add(new HousePlateEvent { PlateId = pl.Id, ToStatus = PlateStatus.Issued, At = pl.IssuedAt, ByUserName = "Dữ liệu ban đầu" });
                if (pl.Status != PlateStatus.Issued) db.HousePlateEvents.Add(new HousePlateEvent { PlateId = pl.Id, FromStatus = PlateStatus.Issued, ToStatus = pl.Status, At = pl.InstalledAt ?? pl.IssuedAt.AddDays(5), Note = pl.NotInstalledReason, ByUserName = "Dữ liệu ban đầu" });
            }
            foreach (var h in houses.Where(h => h.CurrentNumber is not null))
                db.HouseAddressHistory.Add(new HouseAddressHistory { HouseId = h.Id, NewNumber = h.CurrentNumber, OldAddress = h.OldAddress, NewAddress = h.NewAddress, ChangeType = AddressChangeType.New, Reason = "Dữ liệu ban đầu", ChangedAt = h.CreatedAt, ChangedByName = "Dữ liệu ban đầu" });
            await db.NextCounterAsync("house:" + commune.Code, ct); // ensure the row exists
            await db.Database.ExecuteSqlRawAsync("UPDATE counters SET value = {0} WHERE key = {1}", [counter, "house:" + commune.Code], ct);
            db.AuditLogs.Add(new AuditLog { At = DateTime.UtcNow, Username = "system", EntityType = nameof(House), Action = "Import", Summary = $"Khởi tạo dữ liệu mẫu: {streets.Count} tuyến, {houses.Count} hồ sơ nhà, {plates.Count} biển số" });
            await db.SaveChangesAsync(ct);
            log.LogInformation("Demo seed: {Streets} streets, {Houses} houses, {Plates} plates", streets.Count, houses.Count, plates.Count);
        }
        finally { AuditInterceptor.Suppress.Value = false; }
    }

    private static Street NewStreet(string code, string name, StreetType type, Guid? parent, LineString line, Guid communeId, string start, string end) => new()
    {
        Id = Guid.CreateVersion7(), Code = code, Name = name, Type = type, ParentStreetId = parent, AdminUnitId = communeId, Geometry = line,
        StartPointName = start, EndPointName = end, NumberingDirection = "Từ " + start + " đến " + end, OddSide = Side.Left, WidthM = type == StreetType.Hem ? 3.5 : 12,
        Aliases = type == StreetType.Duong ? ["Đường " + name, "Đ. " + name, "D. " + name] : [],
    };

    private static LineString Wiggle(double x1, double y1, double x2, double y2, int segments, Random rnd)
    {
        var coords = new List<Coordinate>();
        for (var i = 0; i <= segments; i++)
        {
            var t = (double)i / segments;
            var jitter = i == 0 || i == segments ? 0 : (rnd.NextDouble() - 0.5) * 0.00018;
            var horizontal = Math.Abs(x2 - x1) > Math.Abs(y2 - y1);
            coords.Add(new Coordinate(x1 + (x2 - x1) * t + (horizontal ? 0 : jitter), y1 + (y2 - y1) * t + (horizontal ? jitter : 0)));
        }
        return GeoMath.Factory.CreateLineString(coords.ToArray());
    }

    private static string Name(Random rnd) => $"{HoList[rnd.Next(HoList.Length)]} {Dem[rnd.Next(Dem.Length)]} {Ten[rnd.Next(Ten.Length)]}";
}
