using BlueAddress.Api.Infrastructure;
using BlueAddress.Application.Common;
using BlueAddress.Application.Settings;
using BlueAddress.Domain;
using BlueAddress.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BlueAddress.Api.Controllers;

/// <summary>
/// DD-06 kéo dữ liệu về máy (pull): danh mục, tuyến, phân vùng, cấu hình; hồ sơ nhà trong phạm vi được giao, đồng bộ tăng dần.
/// Ghi (push) dùng chung API web: POST/PUT /houses (Idempotency-Key, Version → 409), POST /houses/{id}/photos (clientId).
/// </summary>
[ApiController, Route("api/v1/mobile"), Authorize]
public class MobileController(AppDbContext db, ICurrentUser me, ISettingsService settings) : ControllerBase
{
    [HttpGet("bootstrap")]
    public async Task<object> Bootstrap(CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var units = await db.AdminUnits.AsNoTracking().OrderBy(a => a.SortOrder).ToListAsync(ct);
        var hamlets = units.Where(a => a.Level == AdminLevel.Hamlet && (me.HamletId == null || a.Id == me.HamletId)).Select(a => new
        {
            a.Id, a.Code, a.Name, a.ParentId, Assigned = me.HamletId == null || a.Id == me.HamletId,
            Boundary = a.Boundary is null ? null : a.Boundary.Coordinates.Select(c => new[] { Math.Round(c.X, 7), Math.Round(c.Y, 7) }),
        });
        var streets = (await db.Streets.AsNoTracking().OrderBy(x => x.Name).ToListAsync(ct)).Select(x => new
        {
            x.Id, x.Code, x.Name, Type = x.Type.ToString(), x.ParentStreetId, OddSide = x.OddSide.ToString(), x.Aliases, x.LengthM,
            Geometry = x.Geometry?.Coordinates.Select(c => new[] { c.X, c.Y }),
        }).ToList();
        return new
        {
            ServerTime = DateTime.UtcNow,
            Commune = units.Where(a => a.Level == AdminLevel.Commune).Select(a => new { a.Id, a.Name }).FirstOrDefault(),
            Hamlets = hamlets,
            Streets = streets.Select(x => new { x.Id, x.Code, x.Name, x.Type, x.ParentStreetId, x.OddSide, x.Aliases, x.LengthM, Geometry = x.Geometry?.Select(c => new[] { Math.Round(c[0], 7), Math.Round(c[1], 7) }) }),
            BuildingTypes = await db.BuildingTypes.AsNoTracking().Where(b => b.IsActive).OrderBy(b => b.SortOrder).Select(b => new { b.Id, b.Name }).ToListAsync(ct),
            UsageStatuses = await db.UsageStatuses.AsNoTracking().Where(b => b.IsActive).OrderBy(b => b.SortOrder).Select(b => new { b.Id, b.Name }).ToListAsync(ct),
            Enums = EnumLabels.All,
            Settings = new
            {
                s.UnitName, s.ProvinceName, s.SubSuffixStyle, s.NumberLockHours, s.GpsAccuracyThresholdM, s.FarFromStreetM, s.RequiredPhotoTypes,
                s.StreetBasemap, s.SatelliteBasemap, s.FallbackBasemap, s.MobileMapKey, s.OfficeLocation, NearbyDuplicateRadiusM = 30,
            },
        };
    }

    /// <summary>
    /// Hồ sơ nhà trong phạm vi. Lần đầu: không truyền <paramref name="since"/>. Sau đó truyền <c>nextSince</c> của lần trước.
    /// Phân trang keyset theo (thời điểm thay đổi, Id): truyền <paramref name="after"/> = <c>nextAfter</c> khi <c>hasMore</c>.
    /// </summary>
    [HttpGet("houses"), HasPermission(Perms.HouseView)]
    public async Task<object> Houses([FromQuery] DateTime? since, [FromQuery] string? after, [FromQuery] int limit = 2000, CancellationToken ct = default)
    {
        limit = Math.Clamp(limit, 100, 5000);
        var serverTime = DateTime.UtcNow;
        var q = db.Houses.AsNoTracking().Select(h => new { h, Changed = h.UpdatedAt ?? h.CreatedAt });
        if (since is not null) { var t = DateTime.SpecifyKind(since.Value, DateTimeKind.Utc); q = q.Where(x => x.Changed > t); }
        if (!string.IsNullOrEmpty(after))
        {
            var parts = after.Split('_');
            if (parts.Length != 2 || !long.TryParse(parts[0], out var ticks) || !Guid.TryParse(parts[1], out var lastId)) throw new BusinessException("VALIDATION", "Tham số after không hợp lệ");
            var at = new DateTime(ticks, DateTimeKind.Utc);
            q = q.Where(x => x.Changed > at || (x.Changed == at && x.h.Id.CompareTo(lastId) > 0));
        }
        var rows = await q.OrderBy(x => x.Changed).ThenBy(x => x.h.Id).Take(limit + 1).Select(x => new
        {
            x.h.Id, x.h.HouseCode, x.h.QrToken, x.h.HamletId, x.h.StreetId, x.h.ParentStreetId, x.h.RawStreetName, x.h.CurrentNumber, x.h.MainNumber, x.h.SubSuffix,
            NumberType = x.h.NumberType.ToString(), Side = x.h.Side.ToString(), ComputedSide = x.h.ComputedSide.ToString(), x.h.ChainageM, x.h.DistanceToStreetM,
            NumberStatus = x.h.NumberStatus.ToString(), ReviewStage = x.h.ReviewStage.ToString(), PlateStatus = x.h.PlateStatus.ToString(),
            x.h.NeedsResurvey, x.h.ResurveyReason, x.h.HasRuleWarning, x.h.NeedsPlate, x.h.OwnerName, x.h.RepresentativeName, x.h.NewAddress, x.h.OldAddress,
            x.h.HouseholdCount, x.h.Floors, x.h.LandAreaM2, x.h.FloorAreaM2, x.h.BuildingTypeId, x.h.UsageStatusId, x.h.Notes, x.h.NumberEditableUntil,
            Lng = x.h.Location != null ? x.h.Location.X : (double?)null, Lat = x.h.Location != null ? x.h.Location.Y : (double?)null,
            x.h.Version, x.Changed, x.h.CreatedBy, x.h.CreatedAt,
        }).ToListAsync(ct);
        var hasMore = rows.Count > limit;
        if (hasMore) rows.RemoveAt(rows.Count - 1);
        var last = rows.LastOrDefault();

        // Deleted (soft) houses since the last pull, same data scope applied by hand (query filters are bypassed here).
        List<Guid> deleted = [];
        if (since is not null && string.IsNullOrEmpty(after))
        {
            var t = DateTime.SpecifyKind(since.Value, DateTimeKind.Utc);
            var dq = db.Houses.IgnoreQueryFilters().AsNoTracking().Where(h => h.IsDeleted && h.DeletedAt > t);
            if (me.Level != AccountLevel.System) dq = dq.Where(h => h.CommuneId == me.CommuneId);
            if (me.HamletId is { } hid) dq = dq.Where(h => h.HamletId == hid);
            deleted = await dq.Select(h => h.Id).ToListAsync(ct);
        }
        return new
        {
            Items = rows, Deleted = deleted, HasMore = hasMore,
            NextAfter = hasMore && last is not null ? $"{last.Changed.Ticks}_{last.Id}" : null,
            // Next delta starts from the start of this pull (minus a small clock-skew margin; client dedups by id).
            NextSince = hasMore ? since : serverTime.AddSeconds(-5),
        };
    }
}
