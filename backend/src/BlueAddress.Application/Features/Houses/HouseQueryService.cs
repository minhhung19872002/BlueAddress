using BlueAddress.Application.Common;
using BlueAddress.Application.Numbering;
using BlueAddress.Domain;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace BlueAddress.Application.Features.Houses;

public record HouseRow(
    Guid Id, string HouseCode, string? CurrentNumber, string? Street, Guid? StreetId, string? Hamlet, Guid? HamletId, string? NewAddress, string? OldAddress,
    string? OwnerName, string? RepresentativeName, string? OwnerIdNumberEnc, string? OwnerPhoneEnc, NumberStatus NumberStatus, NumberType NumberType,
    PositionType PositionType, Parity? Side, ReviewStage ReviewStage, RecordSource Source, PlateStatus? PlateStatus, bool NeedsResurvey, bool HasRuleWarning,
    string? StatusName, string? StatusColor, double? Lng, double? Lat, double? ChainageM, DateTime CreatedAt, DateTime? UpdatedAt, string? BuildingType,
    int? Floors, int? HouseholdCount, string? Notes, DateTime? SubmittedAt, string? ResurveyReason);

/// <summary>HS-01 list / KPI / map queries sharing a single filter (BD-04).</summary>
public class HouseQueryService(IAppDbContext db, IPiiProtector pii)
{
    public IQueryable<House> Query(HouseFilter f)
    {
        var q = db.Houses.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(f.Q))
        {
            var raw = f.Q.Trim();
            var key = VnText.Key(raw);
            var digits = new string(raw.Where(char.IsDigit).ToArray());
            var hash = digits.Length >= 9 ? pii.Hash(digits) : null;
            // "15A Hùng Vương" → number + street
            var parts = raw.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            string? num = parts.Length == 2 && HouseNumber.TryParse(parts[0], out var hn) ? hn.ToString() : null;
            var streetKey = num is not null ? "%" + VnText.StreetKey(parts[1]) + "%" : null;
            var like = "%" + raw + "%";
            var keyLike = "%" + key + "%";
            var numberOnly = HouseNumber.TryParse(raw, out var on) ? on.ToString() : null;
            q = q.Where(h =>
                h.HouseCode == raw.ToUpper() || EF.Functions.ILike(h.HouseCode, like) ||
                (numberOnly != null && h.CurrentNumber == numberOnly) ||
                (h.OwnerNameUnaccent != null && EF.Functions.Like(h.OwnerNameUnaccent, keyLike)) ||
                (h.RepresentativeName != null && EF.Functions.ILike(h.RepresentativeName, like)) ||
                (hash != null && (h.OwnerIdNumberHash == hash || h.OwnerPhoneHash == hash)) ||
                (h.NewAddress != null && EF.Functions.ILike(h.NewAddress, num != null ? raw + "%" : like)) ||
                (num == null && h.OldAddress != null && EF.Functions.ILike(h.OldAddress, like)) ||
                (num != null && h.CurrentNumber == num && h.Street != null && EF.Functions.ILike(EF.Functions.Unaccent(h.Street.Name.ToLower()), streetKey!)) ||
                (h.Street != null && EF.Functions.ILike(EF.Functions.Unaccent(h.Street.Name.ToLower()), keyLike)));
        }
        if (f.HamletId is not null) q = q.Where(h => h.HamletId == f.HamletId);
        if (f.HamletIds is { Count: > 0 }) q = q.Where(h => h.HamletId != null && f.HamletIds.Contains(h.HamletId.Value));
        if (f.StreetId is not null) q = q.Where(h => h.StreetId == f.StreetId || h.ParentStreetId == f.StreetId);
        if (f.NumberStatus is not null) q = q.Where(h => h.NumberStatus == f.NumberStatus);
        if (f.NumberType is not null) q = q.Where(h => h.NumberType == f.NumberType);
        if (f.PositionType is not null) q = q.Where(h => h.PositionType == f.PositionType);
        if (f.ReviewStage is not null) q = q.Where(h => h.ReviewStage == f.ReviewStage);
        if (f.Source is not null) q = q.Where(h => h.Source == f.Source);
        if (f.PlateStatus is not null) q = q.Where(h => h.PlateStatus == f.PlateStatus);
        if (f.Plate == "none") q = q.Where(h => h.PlateStatus == null || h.PlateStatus != PlateStatus.Installed);
        if (f.NeedsResurvey is not null) q = q.Where(h => h.NeedsResurvey == f.NeedsResurvey);
        if (f.HasWarning is not null) q = q.Where(h => h.HasRuleWarning == f.HasWarning);
        if (f.CreatedFrom is not null) q = q.Where(h => h.CreatedAt >= f.CreatedFrom.Value.ToUniversalTime());
        if (f.CreatedTo is not null) q = q.Where(h => h.CreatedAt <= f.CreatedTo.Value.ToUniversalTime());
        if (f.CreatedBy is not null) q = q.Where(h => h.CreatedBy == f.CreatedBy);
        if (f.ImportBatchId is not null) q = q.Where(h => h.ImportBatchId == f.ImportBatchId);
        if (f.Ids is { Count: > 0 }) q = q.Where(h => f.Ids.Contains(h.Id));
        if (f.MinLng is not null && f.MinLat is not null && f.MaxLng is not null && f.MaxLat is not null)
        {
            var env = Bbox(f.MinLng.Value, f.MinLat.Value, f.MaxLng.Value, f.MaxLat.Value);
            q = q.Where(h => h.Location != null && h.Location.Intersects(env));
        }
        q = f.Kpi switch
        {
            "hasNumber" => q.Where(h => h.NumberStatus == NumberStatus.HasNumber),
            "noNumber" => q.Where(h => h.NumberStatus == NumberStatus.NoNumber),
            "plannedNew" => q.Where(h => h.NumberStatus == NumberStatus.PlannedNew),
            "plannedChange" => q.Where(h => h.NumberStatus == NumberStatus.PlannedChange),
            "waitCheck" => q.Where(h => h.ReviewStage == ReviewStage.Proposed && h.SubmittedAt != null),
            "waitApprove" => q.Where(h => h.ReviewStage == ReviewStage.Checked),
            "resurvey" => q.Where(h => h.NeedsResurvey),
            "noPlate" => q.Where(h => h.NeedsPlate && (h.PlateStatus == null || h.PlateStatus != PlateStatus.Installed)),
            "warning" => q.Where(h => h.HasRuleWarning),
            _ => q,
        };
        return q;
    }

    public static Polygon Bbox(double minLng, double minLat, double maxLng, double maxLat) =>
        GeoMath.Factory.CreatePolygon([new(minLng, minLat), new(maxLng, minLat), new(maxLng, maxLat), new(minLng, maxLat), new(minLng, minLat)]);

    public IQueryable<HouseRow> Rows(IQueryable<House> q) => q.Select(h => new HouseRow(
        h.Id, h.HouseCode, h.CurrentNumber, h.Street != null ? h.Street.Name : h.RawStreetName, h.StreetId, h.Hamlet != null ? h.Hamlet.Name : null, h.HamletId,
        h.NewAddress, h.OldAddress, h.OwnerName, h.RepresentativeName, h.OwnerIdNumberEnc, h.OwnerPhoneEnc, h.NumberStatus, h.NumberType, h.PositionType, h.Side,
        h.ReviewStage, h.Source, h.PlateStatus, h.NeedsResurvey, h.HasRuleWarning, h.Status != null ? h.Status.Name : null, h.Status != null ? h.Status.ColorHex : null,
        h.Location != null ? h.Location.X : null, h.Location != null ? h.Location.Y : null, h.ChainageM, h.CreatedAt, h.UpdatedAt,
        db.BuildingTypes.Where(b => b.Id == h.BuildingTypeId).Select(b => b.Name).FirstOrDefault(), h.Floors, h.HouseholdCount, h.Notes, h.SubmittedAt, h.ResurveyReason));

    public IQueryable<House> Sort(IQueryable<House> q, string? sort, bool desc) => (sort ?? "").ToLowerInvariant() switch
    {
        "housecode" => desc ? q.OrderByDescending(h => h.HouseCode) : q.OrderBy(h => h.HouseCode),
        "currentnumber" => desc ? q.OrderByDescending(h => h.MainNumber).ThenByDescending(h => h.SubSuffix) : q.OrderBy(h => h.MainNumber).ThenBy(h => h.SubSuffix),
        "street" => desc ? q.OrderByDescending(h => h.Street!.Name).ThenByDescending(h => h.MainNumber) : q.OrderBy(h => h.Street!.Name).ThenBy(h => h.MainNumber),
        "ownername" => desc ? q.OrderByDescending(h => h.OwnerName) : q.OrderBy(h => h.OwnerName),
        "chainagem" => desc ? q.OrderByDescending(h => h.ChainageM) : q.OrderBy(h => h.ChainageM),
        "updatedat" => desc ? q.OrderByDescending(h => h.UpdatedAt) : q.OrderBy(h => h.UpdatedAt),
        "createdat" => desc ? q.OrderByDescending(h => h.CreatedAt) : q.OrderBy(h => h.CreatedAt),
        _ => q.OrderByDescending(h => h.CreatedAt),
    };

    /// <summary>KPI bar at the top of HS-01 (clicking filters by it).</summary>
    public async Task<object> KpisAsync(HouseFilter f, CancellationToken ct)
    {
        var baseF = new HouseFilter { Q = f.Q, HamletId = f.HamletId, StreetId = f.StreetId, Source = f.Source, CreatedFrom = f.CreatedFrom, CreatedTo = f.CreatedTo };
        var q = Query(baseF);
        var r = await q.GroupBy(_ => 1).Select(g => new
        {
            Total = g.Count(),
            HasNumber = g.Count(h => h.NumberStatus == NumberStatus.HasNumber),
            NoNumber = g.Count(h => h.NumberStatus == NumberStatus.NoNumber),
            PlannedNew = g.Count(h => h.NumberStatus == NumberStatus.PlannedNew),
            PlannedChange = g.Count(h => h.NumberStatus == NumberStatus.PlannedChange),
            WaitCheck = g.Count(h => h.ReviewStage == ReviewStage.Proposed && h.SubmittedAt != null),
            WaitApprove = g.Count(h => h.ReviewStage == ReviewStage.Checked),
            Resurvey = g.Count(h => h.NeedsResurvey),
            NoPlate = g.Count(h => h.NeedsPlate && (h.PlateStatus == null || h.PlateStatus != PlateStatus.Installed)),
            Warning = g.Count(h => h.HasRuleWarning),
        }).FirstOrDefaultAsync(ct);
        return r ?? (object)new { Total = 0, HasNumber = 0, NoNumber = 0, PlannedNew = 0, PlannedChange = 0, WaitCheck = 0, WaitApprove = 0, Resurvey = 0, NoPlate = 0, Warning = 0 };
    }

    public string? Decrypt(string? enc) => pii.Decrypt(enc);
}
