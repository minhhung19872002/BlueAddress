using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using BlueAddress.Application.Common;
using BlueAddress.Application.Features.Geo;
using BlueAddress.Application.Numbering;
using BlueAddress.Application.Settings;
using BlueAddress.Domain;
using Microsoft.EntityFrameworkCore;

namespace BlueAddress.Application.Features.Houses;

/// <summary>HS-02, HS-03, HS-05, HS-07, HS-10 and §9 number suggestion — business rules for house records.</summary>
public partial class HouseService(IAppDbContext db, ICurrentUser me, IPiiProtector pii, ISettingsService settings, INotifier notifier)
{
    // ---------- Create / update ----------

    public async Task<SaveResult> CreateAsync(HouseInput input, CancellationToken ct = default)
    {
        if (input.Id is { } cid && await db.Houses.IgnoreQueryFilters().AnyAsync(h => h.Id == cid, ct))
        {
            // Idempotent create (offline sync re-send): return existing record.
            var ex = await db.Houses.IgnoreQueryFilters().FirstAsync(h => h.Id == cid, ct);
            return new SaveResult(ex.Id, ex.HouseCode, ex.Version, []);
        }
        var s = await settings.GetAsync(ct);
        var h = new House { Id = input.Id ?? Guid.CreateVersion7() };
        if (input.HamletId is null && input.Lng is not null && input.Lat is not null)
        {
            // Auto-detect the hamlet from the location (boundary containment).
            var p = GeoMath.Pt(input.Lng.Value, input.Lat.Value);
            input.HamletId = await db.AdminUnits.AsNoTracking().Where(a => a.Level == AdminLevel.Hamlet && a.Boundary != null && a.Boundary.Contains(p))
                .Select(a => (Guid?)a.Id).FirstOrDefaultAsync(ct);
        }
        var (commune, hamlet) = await ResolveAreaAsync(input.HamletId, ct);
        h.CommuneId = commune.Id;
        h.HamletId = hamlet?.Id;
        if (!me.Has(Perms.HouseCreate)) throw new ForbiddenException();
        EnsureScopeForWrite(h.CommuneId, h.HamletId, input.TaskId);

        h.Source = input.Source ?? (input.TaskId is not null ? RecordSource.Survey : RecordSource.Created);
        await ApplyAsync(h, input, s, isNew: true, ct);
        h.HouseCode = await NextHouseCodeAsync(commune.Code, ct);
        h.QrToken = NewToken(16);
        h.CreatedAt = DateTime.UtcNow;
        h.NumberEditableUntil = h.CreatedAt.AddHours(s.NumberLockHours);
        if (input.NeedsReconfirm) h.NumberNeedsReconfirm = true;

        var warnings = await ValidateAsync(h, s, ct);
        h.HasRuleWarning = warnings.Any(w => w.Code == "DUPLICATE_NUMBER");
        db.Houses.Add(h);
        if (!string.IsNullOrEmpty(h.CurrentNumber))
            db.HouseAddressHistory.Add(new HouseAddressHistory
            {
                HouseId = h.Id, NewNumber = h.CurrentNumber, OldAddress = h.OldAddress, NewAddress = h.NewAddress,
                ChangeType = AddressChangeType.New, Reason = input.FromSuggestion ? "Gợi ý tự động — cán bộ xác nhận" : input.Reason ?? "Lập hồ sơ",
                ChangedBy = me.UserId, ChangedByName = me.FullName, ChangedAt = DateTime.UtcNow,
            });
        if (input.TaskId is { } tid && await db.FieldTasks.AnyAsync(t => t.Id == tid, ct))
            db.FieldTaskHouses.Add(new FieldTaskHouse { TaskId = tid, HouseId = h.Id, AddedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(ct);
        await notifier.BroadcastAsync("houses");
        return new SaveResult(h.Id, h.HouseCode, h.Version, warnings);
    }

    public async Task<SaveResult> UpdateAsync(Guid id, HouseInput input, CancellationToken ct = default)
    {
        var h = await db.Houses.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Không tìm thấy hồ sơ hoặc hồ sơ nằm ngoài phạm vi dữ liệu của bạn");
        if (input.Version is { } v && v != h.Version)
            throw new ConflictException("Hồ sơ đã được người khác cập nhật. Vui lòng so sánh và chọn dữ liệu cần giữ.", await GetAsync(id, ct));
        await EnsureCanEditAsync(h, ct);
        var s = await settings.GetAsync(ct);

        var oldNumber = h.CurrentNumber;
        var oldAddress = h.NewAddress;
        var oldOld = h.OldAddress;
        var oldLoc = h.Location;
        var newNumber = input.CurrentNumber is null ? null : HouseNumber.Normalize(input.CurrentNumber);
        var numberChanged = !string.Equals(newNumber ?? "", oldNumber ?? "", StringComparison.OrdinalIgnoreCase);

        // HS-03: number is editable only within N hours after creation.
        if (numberChanged && DateTime.UtcNow > h.NumberEditableUntil)
        {
            if (!me.Has(Perms.HouseEditNumberAfterLock))
                throw new BusinessException("HS_NUMBER_LOCKED", "Hết thời hạn chỉnh sửa số nhà. Chỉ người có quyền đặc biệt mới được sửa.", 403);
            if (string.IsNullOrWhiteSpace(input.Reason))
                throw new BusinessException("HS_REASON_REQUIRED", "Phải nhập lý do khi sửa số nhà sau thời hạn khóa");
        }
        if (input.HamletId is not null && input.HamletId != h.HamletId)
        {
            var (commune, hamlet) = await ResolveAreaAsync(input.HamletId, ct);
            EnsureScopeForWrite(commune.Id, hamlet?.Id, null);
            h.CommuneId = commune.Id; h.HamletId = hamlet?.Id;
        }
        await ApplyAsync(h, input, s, isNew: false, ct);
        if (input.FromSuggestion) h.NumberNeedsReconfirm = false;
        if (input.NeedsReconfirm) h.NumberNeedsReconfirm = true;

        var warnings = await ValidateAsync(h, s, ct);
        h.HasRuleWarning = warnings.Any(w => w.Code == "DUPLICATE_NUMBER");
        var now = DateTime.UtcNow;
        if (numberChanged || !string.Equals(oldAddress, h.NewAddress) || !string.Equals(oldOld, h.OldAddress))
            db.HouseAddressHistory.Add(new HouseAddressHistory
            {
                HouseId = h.Id, OldNumber = oldNumber, NewNumber = h.CurrentNumber, OldAddress = oldAddress ?? oldOld, NewAddress = h.NewAddress,
                ChangeType = input.ChangeType ?? (string.IsNullOrEmpty(oldNumber) ? AddressChangeType.New : AddressChangeType.Adjust),
                Reason = input.FromSuggestion ? "Gợi ý tự động — cán bộ xác nhận" + (string.IsNullOrWhiteSpace(input.Reason) ? "" : ": " + input.Reason) : input.Reason,
                DecisionNo = input.DecisionNo, ChangedBy = me.UserId, ChangedByName = me.FullName, ChangedAt = now,
            });
        if (!Equals(oldLoc?.Coordinate, h.Location?.Coordinate) && (oldLoc is not null || h.Location is not null))
            db.HouseLocationHistory.Add(new HouseLocationHistory { HouseId = h.Id, OldLocation = oldLoc, NewLocation = h.Location, ChangedBy = me.UserId, ChangedAt = now });

        // HS-10: resubmitting a flagged house clears the flag and waits for acceptance.
        if (h.NeedsResurvey && IsFieldOnlyEditor())
        {
            h.NeedsResurvey = false;
            foreach (var th in await db.FieldTaskHouses.Where(t => t.HouseId == h.Id && t.Result == TaskHouseResult.Resurvey).ToListAsync(ct)) th.Result = TaskHouseResult.Pending;
        }
        await db.SaveChangesAsync(ct);
        await notifier.BroadcastAsync("houses");
        return new SaveResult(h.Id, h.HouseCode, h.Version, warnings);
    }

    /// <summary>HS-05: move location (drag on map) — history + recompute chainage/side.</summary>
    public async Task<SaveResult> MoveAsync(Guid id, double lng, double lat, double? accuracy, LocationSource source, CancellationToken ct = default)
    {
        var h = await db.Houses.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        await EnsureCanEditAsync(h, ct);
        if (!me.Has(Perms.HouseLocationEdit)) throw new ForbiddenException("Bạn không có quyền hiệu chỉnh vị trí");
        var old = h.Location;
        h.Location = GeoMath.Pt(lng, lat);
        h.LocationAccuracyM = accuracy; h.LocationSource = source;
        var street = h.StreetId is null ? null : await db.Streets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == h.StreetId, ct);
        HouseGeo.Recompute(h, street);
        db.HouseLocationHistory.Add(new HouseLocationHistory { HouseId = id, OldLocation = old, NewLocation = h.Location, ChangedBy = me.UserId, ChangedAt = DateTime.UtcNow });
        var s = await settings.GetAsync(ct);
        var warnings = await ValidateAsync(h, s, ct);
        await db.SaveChangesAsync(ct);
        await notifier.BroadcastAsync("houses");
        return new SaveResult(h.Id, h.HouseCode, h.Version, warnings);
    }

    public async Task<int> DeleteManyAsync(IEnumerable<Guid> ids, string reason, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("VALIDATION", "Phải nhập lý do xóa");
        var list = await db.Houses.Where(h => ids.Contains(h.Id)).ToListAsync(ct);
        foreach (var h in list)
        {
            h.Notes = string.IsNullOrEmpty(h.Notes) ? $"[Đã xóa: {reason}]" : h.Notes + $"\n[Đã xóa: {reason}]";
            db.Houses.Remove(h);
        }
        await db.SaveChangesAsync(ct);
        await notifier.BroadcastAsync("houses");
        return list.Count;
    }

    // ---------- Read ----------

    public async Task<object> GetAsync(Guid id, CancellationToken ct = default)
    {
        var h = await db.Houses.AsNoTracking().Include(x => x.Street).Include(x => x.Hamlet).Include(x => x.Status)
            .Include(x => x.Photos).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Không tìm thấy hồ sơ hoặc hồ sơ nằm ngoài phạm vi dữ liệu của bạn");
        var showPii = me.Has(Perms.HouseViewPii);
        var cccd = pii.Decrypt(h.OwnerIdNumberEnc);
        var phone = pii.Decrypt(h.OwnerPhoneEnc);
        var s = await settings.GetAsync(ct);
        var plate = await db.HousePlates.AsNoTracking().Where(p => p.HouseId == id && p.Status != PlateStatus.Revoked).OrderByDescending(p => p.IssuedAt).FirstOrDefaultAsync(ct);
        var parent = h.ParentStreetId is null ? null : await db.Streets.AsNoTracking().Where(x => x.Id == h.ParentStreetId).Select(x => x.Name).FirstOrDefaultAsync(ct);
        return new
        {
            h.Id, h.HouseCode, h.QrToken, QrUrl = $"{s.PortalUrl.TrimEnd('/')}/q/{h.QrToken}",
            h.CommuneId, h.HamletId, Hamlet = h.Hamlet?.Name, h.StreetId, Street = h.Street?.Name, StreetOddSide = h.Street?.OddSide.ToString(), h.ParentStreetId, ParentStreet = parent, h.RawStreetName,
            h.CurrentNumber, h.MainNumber, h.SubSuffix, NumberType = h.NumberType.ToString(), PositionType = h.PositionType.ToString(), Side = h.Side?.ToString(),
            NumberStatus = h.NumberStatus.ToString(), h.OldAddress, h.NewAddress,
            h.OwnerName, // NĐ 13/2023: always masked here; the full value is only returned by GetPiiAsync, which writes an audit entry.
            OwnerIdNumber = VnText.MaskId(cccd), OwnerPhone = VnText.MaskPhone(phone), PiiMasked = true, CanViewPii = showPii,
            h.RepresentativeName, h.HouseholdCount, h.BuildingTypeId, h.Floors, h.LandAreaM2, h.FloorAreaM2, h.UsageStatusId, h.NeedsPlate, h.Notes,
            Lng = h.Location?.X, Lat = h.Location?.Y, h.LocationAccuracyM, LocationSource = h.LocationSource?.ToString(), h.ChainageM, ComputedSide = h.ComputedSide?.ToString(),
            SuggestedSide = HouseGeo.SuggestedParity(h, h.Street)?.ToString(), h.DistanceToStreetM,
            ReviewStage = h.ReviewStage.ToString(), h.SubmittedAt, Status = h.Status is null ? null : new { h.Status.Name, h.Status.ColorHex, h.Status.Code },
            h.NeedsResurvey, h.ResurveyReason, h.ResurveyMarkedAt, h.HasRuleWarning, h.NumberNeedsReconfirm,
            Source = h.Source.ToString(), h.ImportBatchId, h.NumberEditableUntil, NumberLocked = DateTime.UtcNow > h.NumberEditableUntil,
            CanEditNumber = DateTime.UtcNow <= h.NumberEditableUntil || me.Has(Perms.HouseEditNumberAfterLock),
            PlateStatus = h.PlateStatus?.ToString(), Plate = plate is null ? null : new { plate.Id, plate.PlateNumber, Status = plate.Status.ToString(), plate.IssuedAt, plate.InstalledAt },
            Photos = h.Photos.OrderBy(p => p.UploadedAt).Select(p => new { p.Id, PhotoType = p.PhotoType.ToString(), p.TakenAt, p.UploadedAt, Lng = p.Location?.X, Lat = p.Location?.Y, p.Width, p.Height }),
            h.CreatedAt, h.CreatedBy, CreatedByName = await UserName(h.CreatedBy, ct), h.UpdatedAt, UpdatedByName = await UserName(h.UpdatedBy, ct), h.Version,
        };
    }

    /// <summary>Full PII view is logged (NĐ 13/2023).</summary>
    public async Task<object> GetPiiAsync(Guid id, CancellationToken ct = default)
    {
        if (!me.Has(Perms.HouseViewPii)) throw new ForbiddenException("Bạn không có quyền xem dữ liệu cá nhân đầy đủ");
        var h = await db.Houses.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        db.AuditLogs.Add(new AuditLog { At = DateTime.UtcNow, UserId = me.UserId, Username = me.Username, Ip = me.Ip, UserAgent = me.UserAgent, EntityType = nameof(House), EntityId = id.ToString(), Action = "ViewPii", Summary = $"Xem CCCD/SĐT đầy đủ của hồ sơ {h.HouseCode}" });
        await db.SaveChangesAsync(ct);
        return new { OwnerIdNumber = pii.Decrypt(h.OwnerIdNumberEnc), OwnerPhone = pii.Decrypt(h.OwnerPhoneEnc) };
    }

    private async Task<string?> UserName(Guid? id, CancellationToken ct) => id is null ? null : await db.Users.IgnoreQueryFilters().Where(u => u.Id == id).Select(u => u.FullName).FirstOrDefaultAsync(ct);

    /// <summary>HS-06 timeline: field changes, address history, review history, plate history, location history.</summary>
    public async Task<object> HistoryAsync(Guid id, CancellationToken ct = default)
    {
        if (!await db.Houses.AnyAsync(h => h.Id == id, ct)) throw new NotFoundException();
        var changes = await db.HouseChangeLogs.AsNoTracking().Where(c => c.HouseId == id).OrderByDescending(c => c.ChangedAt).Take(500).ToListAsync(ct);
        var showPii = me.Has(Perms.HouseViewPii);
        foreach (var c in changes.Where(c => c.Field is nameof(House.OwnerIdNumberEnc) or nameof(House.OwnerPhoneEnc))) { c.OldValue = "***"; c.NewValue = "***"; }
        var addr = await db.HouseAddressHistory.AsNoTracking().Where(c => c.HouseId == id).OrderByDescending(c => c.ChangedAt).ToListAsync(ct);
        var review = await db.HouseReviewEvents.AsNoTracking().Where(c => c.HouseId == id).OrderByDescending(c => c.At).ToListAsync(ct);
        var loc = await db.HouseLocationHistory.AsNoTracking().Where(c => c.HouseId == id).OrderByDescending(c => c.ChangedAt)
            .Select(l => new { l.Id, OldLng = l.OldLocation != null ? l.OldLocation.X : (double?)null, OldLat = l.OldLocation != null ? l.OldLocation.Y : (double?)null,
                NewLng = l.NewLocation != null ? l.NewLocation.X : (double?)null, NewLat = l.NewLocation != null ? l.NewLocation.Y : (double?)null, l.ChangedAt, l.ChangedBy }).ToListAsync(ct);
        var plateIds = await db.HousePlates.AsNoTracking().Where(p => p.HouseId == id).Select(p => new { p.Id, p.PlateNumber }).ToListAsync(ct);
        var pids = plateIds.Select(p => p.Id).ToList();
        var plates = await db.HousePlateEvents.AsNoTracking().Where(e => pids.Contains(e.PlateId)).OrderByDescending(e => e.At).ToListAsync(ct);
        return new
        {
            Changes = changes, Address = addr, Review = review, Location = loc,
            Plates = plates.Select(e => new { e.Id, e.PlateId, PlateNumber = plateIds.First(p => p.Id == e.PlateId).PlateNumber, FromStatus = e.FromStatus?.ToString(), ToStatus = e.ToStatus.ToString(), e.Note, e.ByUserName, e.At }),
        };
    }

    // ---------- Duplicate / validation ----------

    public async Task<List<HouseWarning>> CheckNumberAsync(Guid? houseId, Guid streetId, string number, Parity? side, double? lng, double? lat, CancellationToken ct = default)
    {
        var s = await settings.GetAsync(ct);
        var h = new House { Id = houseId ?? Guid.Empty, StreetId = streetId, CurrentNumber = HouseNumber.Normalize(number), Side = side, Location = HouseGeo.ToPoint(lng, lat) };
        if (HouseNumber.TryParse(number, out var hn)) { h.MainNumber = hn.Main; h.SubSuffix = hn.Suffix; }
        var street = await db.Streets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == streetId, ct);
        HouseGeo.Recompute(h, street);
        return await ValidateAsync(h, s, ct, checkPhotos: false);
    }

    private async Task<List<HouseWarning>> ValidateAsync(House h, AppSettings s, CancellationToken ct, bool checkPhotos = true)
    {
        var w = new List<HouseWarning>();
        if (h.StreetId is not null && !string.IsNullOrEmpty(h.CurrentNumber))
        {
            // Duplicates must be detected across the whole street, regardless of the caller's hamlet scope.
            var dup = await db.Houses.IgnoreQueryFilters().AsNoTracking().Where(x => !x.IsDeleted && x.StreetId == h.StreetId && x.Id != h.Id && x.CurrentNumber == h.CurrentNumber)
                .Select(x => new { x.Id, x.HouseCode, x.OwnerName }).FirstOrDefaultAsync(ct);
            if (dup is not null)
                w.Add(new("DUPLICATE_NUMBER", $"Số {h.CurrentNumber} đã tồn tại trên tuyến này (hồ sơ {dup.HouseCode}). Hồ sơ sẽ được gắn cờ cảnh báo.", "error", dup.Id));
        }
        if (HouseNumber.TryParse(h.CurrentNumber, out var hn))
        {
            if (h.Side is { } side && hn.Parity != side)
                w.Add(new("PARITY_MISMATCH", $"Số {hn} là số {(hn.Parity == Parity.Odd ? "lẻ" : "chẵn")} nhưng hồ sơ khai báo phía {(side == Parity.Odd ? "lẻ" : "chẵn")}", "warning"));
            if (h.StreetId is not null && h.ComputedSide is { } cs)
            {
                var oddSide = await db.Streets.AsNoTracking().Where(x => x.Id == h.StreetId).Select(x => x.OddSide).FirstOrDefaultAsync(ct);
                var expected = ParityRules.ParityOf(cs, oddSide);
                if (expected != hn.Parity)
                    w.Add(new("SIDE_MISMATCH", $"Theo vị trí trên bản đồ, nhà nằm phía {(expected == Parity.Odd ? "lẻ" : "chẵn")} nhưng số {hn} là số {(hn.Parity == Parity.Odd ? "lẻ" : "chẵn")}", "warning"));
            }
        }
        else if (!string.IsNullOrWhiteSpace(h.CurrentNumber))
            w.Add(new("NUMBER_FORMAT", $"Số nhà '{h.CurrentNumber}' không đúng định dạng (ví dụ 15, 15A, 15/1)", "warning"));
        if (h.DistanceToStreetM > s.FarFromStreetM)
            w.Add(new("FAR_FROM_STREET", $"Vị trí cách tuyến đường {h.DistanceToStreetM:0} m (> {s.FarFromStreetM} m)", "warning"));
        if (h.Location is null) w.Add(new("NO_LOCATION", "Hồ sơ chưa có tọa độ vị trí", "warning"));
        if (h.LocationAccuracyM > s.GpsAccuracyThresholdM)
            w.Add(new("GPS_ACCURACY", $"Độ chính xác GPS {h.LocationAccuracyM:0} m kém hơn ngưỡng {s.GpsAccuracyThresholdM} m", "warning"));
        if (checkPhotos && h.Id != Guid.Empty)
        {
            var have = await db.HousePhotos.Where(p => p.HouseId == h.Id).Select(p => p.PhotoType).Distinct().ToListAsync(ct);
            var missing = s.RequiredPhotoTypes.Where(t => !have.Contains(t)).ToList();
            if (missing.Count > 0) w.Add(new("MISSING_PHOTO", "Thiếu ảnh bắt buộc: " + string.Join(", ", missing.Select(EnumLabels.Label)), "warning"));
        }
        return w;
    }

    // ---------- Apply input ----------

    private async Task ApplyAsync(House h, HouseInput i, AppSettings s, bool isNew, CancellationToken ct)
    {
        if (isNew)
        {
            if (i.StreetId is null && string.IsNullOrWhiteSpace(i.RawStreetName)) throw new BusinessException("VALIDATION", "Phải chọn tuyến đường");
            if (string.IsNullOrWhiteSpace(i.OwnerName) && string.IsNullOrWhiteSpace(i.RepresentativeName))
                throw new BusinessException("VALIDATION", "Phải nhập chủ hộ hoặc người đại diện");
        }
        if (i.OwnerIdNumber is { Length: > 0 } && !CccdRegex().IsMatch(i.OwnerIdNumber.Trim()) && !i.OwnerIdNumber.Contains('*'))
            throw new BusinessException("VALIDATION", "Số CCCD phải gồm đúng 12 chữ số");
        if (i.OwnerPhone is { Length: > 0 } && !PhoneRegex().IsMatch(i.OwnerPhone.Trim()) && !i.OwnerPhone.Contains('*'))
            throw new BusinessException("VALIDATION", "Số điện thoại không hợp lệ (10 số, bắt đầu bằng 0)");
        if (i.Floors is < 0 or > 200) throw new BusinessException("VALIDATION", "Số tầng không hợp lệ");
        if (i.Lng is not null && (i.Lng < 102 || i.Lng > 110 || i.Lat < 8 || i.Lat > 24)) throw new BusinessException("VALIDATION", "Tọa độ nằm ngoài lãnh thổ Việt Nam");

        Street? street = null;
        if (i.StreetId is not null)
        {
            street = await db.Streets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == i.StreetId, ct) ?? throw new BusinessException("VALIDATION", "Tuyến đường không tồn tại");
            h.StreetId = street.Id;
            h.ParentStreetId = i.ParentStreetId ?? street.ParentStreetId;
            h.RawStreetName = null;
            h.PositionType = i.PositionType ?? (street.ParentStreetId is not null ? PositionType.Alley : PositionType.Frontage);
        }
        else if (isNew || i.RawStreetName is not null)
        {
            h.RawStreetName = i.RawStreetName ?? h.RawStreetName;
        }
        if (i.PositionType is not null) h.PositionType = i.PositionType.Value;
        if (i.CurrentNumber is not null)
        {
            var num = HouseNumber.Normalize(i.CurrentNumber);
            h.CurrentNumber = num.Length == 0 ? null : num;
            if (HouseNumber.TryParse(num, out var hn)) { h.MainNumber = hn.Main; h.SubSuffix = hn.Suffix; h.NumberType = hn.IsSub ? NumberType.Sub : NumberType.Main; }
            else { h.MainNumber = null; h.SubSuffix = null; }
        }
        if (i.NumberType is not null && h.SubSuffix is null) h.NumberType = i.NumberType.Value;
        if (i.Side is not null) h.Side = i.Side;
        if (i.NumberStatus is not null) h.NumberStatus = i.NumberStatus.Value;
        else if (isNew) h.NumberStatus = string.IsNullOrEmpty(h.CurrentNumber) ? NumberStatus.NoNumber : NumberStatus.HasNumber;
        if (i.OldAddress is not null) h.OldAddress = VnText.Nfc(i.OldAddress);
        if (i.OwnerName is not null) { h.OwnerName = VnText.Nfc(i.OwnerName); h.OwnerNameUnaccent = VnText.Key(i.OwnerName); }
        if (i.OwnerIdNumber is not null && !i.OwnerIdNumber.Contains('*'))
        { h.OwnerIdNumberEnc = pii.Encrypt(i.OwnerIdNumber.Trim()); h.OwnerIdNumberHash = pii.Hash(i.OwnerIdNumber); }
        if (i.OwnerPhone is not null && !i.OwnerPhone.Contains('*'))
        { h.OwnerPhoneEnc = pii.Encrypt(i.OwnerPhone.Trim()); h.OwnerPhoneHash = pii.Hash(i.OwnerPhone); }
        if (i.RepresentativeName is not null) h.RepresentativeName = VnText.Nfc(i.RepresentativeName);
        if (i.HouseholdCount is not null) h.HouseholdCount = i.HouseholdCount;
        if (i.BuildingTypeId is not null) h.BuildingTypeId = i.BuildingTypeId;
        if (i.Floors is not null) h.Floors = i.Floors;
        if (i.LandAreaM2 is not null) h.LandAreaM2 = i.LandAreaM2;
        if (i.FloorAreaM2 is not null) h.FloorAreaM2 = i.FloorAreaM2;
        if (i.UsageStatusId is not null) h.UsageStatusId = i.UsageStatusId;
        if (i.NeedsPlate is not null) h.NeedsPlate = i.NeedsPlate.Value;
        if (i.Notes is not null) h.Notes = i.Notes;
        if (i.Lng is not null && i.Lat is not null)
        {
            var p = GeoMath.Pt(i.Lng.Value, i.Lat.Value);
            if (h.Location is null || !h.Location.Coordinate.Equals2D(p.Coordinate))
            {
                if (!isNew && !me.Has(Perms.HouseLocationEdit) && !IsFieldOnlyEditor()) throw new ForbiddenException("Bạn không có quyền hiệu chỉnh vị trí");
                h.Location = p;
            }
            h.LocationAccuracyM = i.LocationAccuracyM ?? h.LocationAccuracyM;
            h.LocationSource = i.LocationSource ?? h.LocationSource ?? LocationSource.Map;
        }
        street ??= h.StreetId is null ? null : await db.Streets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == h.StreetId, ct);
        HouseGeo.Recompute(h, street);
        if (h.Side is null && h.ComputedSide is not null && street is not null) h.Side = ParityRules.ParityOf(h.ComputedSide.Value, street.OddSide);

        // Address: auto-generate unless explicitly provided.
        var hamletName = h.HamletId is null ? null : await db.AdminUnits.AsNoTracking().Where(a => a.Id == h.HamletId).Select(a => a.Name).FirstOrDefaultAsync(ct);
        var communeName = await db.AdminUnits.AsNoTracking().Where(a => a.Id == h.CommuneId).Select(a => a.Name).FirstOrDefaultAsync(ct);
        var auto = AddressFormatter.Format(h.CurrentNumber, street?.Name ?? h.RawStreetName, hamletName, communeName, s.ProvinceName);
        // The edit form sends back the stored address: if it is unchanged and was itself auto-generated,
        // regenerate it (number/street/hamlet may have changed); a hand-written address is kept.
        var keepCustom = !string.IsNullOrWhiteSpace(i.NewAddress)
            && !(i.NewAddress == h.NewAddress && h.NewAddress == PreviousAutoAddress(h.StandardizedAddressJson));
        h.NewAddress = keepCustom ? VnText.Nfc(i.NewAddress!) : auto;
        h.StandardizedAddressJson = JsonSerializer.Serialize(new { number = h.CurrentNumber, street = street?.Name ?? h.RawStreetName, hamlet = hamletName, commune = communeName, province = s.ProvinceName });
        h.StatusId = await StatusIdAsync(h.NumberStatus, ct);
    }

    private static readonly Dictionary<NumberStatus, string> StatusCodes = new()
    {
        [NumberStatus.HasNumber] = "HN_HAS", [NumberStatus.NoNumber] = "HN_NO", [NumberStatus.PlannedNew] = "HN_PLAN_NEW", [NumberStatus.PlannedChange] = "HN_PLAN_CHANGE",
    };

    /// <summary>The address that was auto-generated at the last save (from StandardizedAddressJson), or null.</summary>
    private static string? PreviousAutoAddress(string? json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try
        {
            var p = JsonSerializer.Deserialize<JsonElement>(json);
            string? S(string k) => p.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            return AddressFormatter.Format(S("number"), S("street"), S("hamlet"), S("commune"), S("province"));
        }
        catch (JsonException) { return null; }
    }

    public async Task<Guid?> StatusIdAsync(NumberStatus ns, CancellationToken ct)
    {
        var code = StatusCodes[ns];
        return await db.RecordStatuses.AsNoTracking().Where(r => r.Code == code).Select(r => (Guid?)r.Id).FirstOrDefaultAsync(ct);
    }

    // ---------- Scope / permission helpers ----------

    /// <summary>Surveyors (field-only editors) may only edit flagged houses or their own unsubmitted proposals (HS-10).</summary>
    public bool IsFieldOnlyEditor() => (me.Has(Perms.SurveyTaskExecute) || me.Has(Perms.InstallTaskExecute)) && !me.Has(Perms.HouseDelete) && !me.Has(Perms.ReviewCheck);

    private async Task EnsureCanEditAsync(House h, CancellationToken ct)
    {
        if (!me.Has(Perms.HouseUpdate) && !me.Has(Perms.SurveyTaskExecute)) throw new ForbiddenException();
        if (IsFieldOnlyEditor())
        {
            var own = h.CreatedBy == me.UserId && h.ReviewStage == ReviewStage.Proposed && h.SubmittedAt is null;
            if (!h.NeedsResurvey && !own)
                throw new BusinessException("HS_NOT_FLAGGED", "Cán bộ khảo sát chỉ được sửa những nhà đang được đánh dấu cần khảo sát lại", 403);
        }
        if (h.ReviewStage == ReviewStage.Signed && !me.Has(Perms.ReviewSign))
            throw new BusinessException("HS_SIGNED", "Hồ sơ đã ký duyệt, không thể sửa", 403);
        await Task.CompletedTask;
    }

    private void EnsureScopeForWrite(Guid communeId, Guid? hamletId, Guid? taskId)
    {
        if (me.Level == AccountLevel.System || !me.IsAuthenticated) return;
        if (me.ScopeUnresolved) throw new ForbiddenException("Tài khoản chưa được gán phạm vi dữ liệu");
        if (me.CommuneId != communeId) throw new ForbiddenException("Đơn vị nằm ngoài phạm vi dữ liệu của bạn");
        if (me.Level == AccountLevel.Hamlet && hamletId != me.HamletId && taskId is null)
            throw new ForbiddenException("Khu phố nằm ngoài phạm vi dữ liệu của bạn");
    }

    private async Task<(AdminUnit commune, AdminUnit? hamlet)> ResolveAreaAsync(Guid? hamletId, CancellationToken ct)
    {
        if (hamletId is not null)
        {
            var hamlet = await db.AdminUnits.AsNoTracking().FirstOrDefaultAsync(a => a.Id == hamletId, ct) ?? throw new BusinessException("VALIDATION", "Khu phố không tồn tại");
            if (hamlet.Level == AdminLevel.Commune) return (hamlet, null);
            var commune = await db.AdminUnits.AsNoTracking().FirstAsync(a => a.Id == hamlet.ParentId, ct);
            return (commune, hamlet);
        }
        var cid = me.CommuneId;
        var c = cid is not null ? await db.AdminUnits.AsNoTracking().FirstOrDefaultAsync(a => a.Id == cid, ct)
            : await db.AdminUnits.AsNoTracking().Where(a => a.Level == AdminLevel.Commune).OrderBy(a => a.SortOrder).FirstOrDefaultAsync(ct);
        return (c ?? throw new BusinessException("VALIDATION", "Phải chọn khu phố"), null);
    }

    public async Task<string> NextHouseCodeAsync(string communeCode, CancellationToken ct)
    {
        var n = await db.NextCounterAsync("house:" + communeCode, ct);
        return $"{communeCode}-{n:000000}";
    }

    public static string NewToken(int len)
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789";
        var bytes = RandomNumberGenerator.GetBytes(len);
        return new string(bytes.Select(b => alphabet[b % alphabet.Length]).ToArray());
    }

    [GeneratedRegex(@"^\d{12}$")] private static partial Regex CccdRegex();
    [GeneratedRegex(@"^0\d{9}$")] private static partial Regex PhoneRegex();
}
