using BlueAddress.Application.Common;
using BlueAddress.Application.Features.Geo;
using BlueAddress.Application.Numbering;
using BlueAddress.Application.Settings;
using BlueAddress.Domain;
using Microsoft.EntityFrameworkCore;

namespace BlueAddress.Application.Features.Houses;

public enum ReviewAction { Submit, Check, Approve, Sign, Reject, Return }

/// <summary>
/// HS-07 review stages: Đề xuất → Đã kiểm tra → Đã duyệt → Đã ký duyệt, branch Từ chối.
/// "Trả lại để hiệu chỉnh" = back to Đề xuất + NeedsResurvey + reason + notification (tình huống 5).
/// HS-10 mark for re-survey.
/// </summary>
public class HouseReviewService(IAppDbContext db, ICurrentUser me, INotifier notifier)
{
    public static readonly Dictionary<ReviewAction, string> Labels = new()
    {
        [ReviewAction.Submit] = "Chuyển kiểm tra", [ReviewAction.Check] = "Kiểm tra đạt", [ReviewAction.Approve] = "Phê duyệt",
        [ReviewAction.Sign] = "Ký duyệt", [ReviewAction.Reject] = "Từ chối", [ReviewAction.Return] = "Trả lại để hiệu chỉnh",
    };

    public async Task<int> ApplyAsync(IReadOnlyCollection<Guid> ids, ReviewAction action, string? reason, CancellationToken ct = default)
    {
        Require(action);
        if (action is ReviewAction.Reject or ReviewAction.Return && string.IsNullOrWhiteSpace(reason))
            throw new BusinessException("HS_REASON_REQUIRED", "Phải nhập lý do khi từ chối hoặc trả lại hồ sơ");
        var houses = await db.Houses.Where(h => ids.Contains(h.Id)).ToListAsync(ct);
        if (houses.Count == 0) throw new NotFoundException("Không tìm thấy hồ sơ trong phạm vi dữ liệu của bạn");
        var now = DateTime.UtcNow;
        var notify = new List<(Guid user, string title, string body, string link)>();
        var errors = new List<string>();
        foreach (var h in houses)
        {
            var from = h.ReviewStage;
            ReviewStage? to = action switch
            {
                ReviewAction.Submit when from == ReviewStage.Proposed => ReviewStage.Proposed,
                ReviewAction.Check when from == ReviewStage.Proposed => ReviewStage.Checked,
                ReviewAction.Approve when from == ReviewStage.Checked => ReviewStage.Approved,
                ReviewAction.Sign when from == ReviewStage.Approved => ReviewStage.Signed,
                ReviewAction.Reject when from != ReviewStage.Signed && from != ReviewStage.Rejected => ReviewStage.Rejected,
                ReviewAction.Return when from is ReviewStage.Proposed or ReviewStage.Checked or ReviewStage.Approved or ReviewStage.Rejected => ReviewStage.Proposed,
                _ => null,
            };
            if (to is null) { errors.Add($"{h.HouseCode}: không thể '{Labels[action]}' khi đang ở giai đoạn {EnumLabels.Label(from)}"); continue; }
            h.ReviewStage = to.Value;
            switch (action)
            {
                case ReviewAction.Submit:
                    h.SubmittedAt = now; h.SubmittedBy = me.UserId;
                    break;
                case ReviewAction.Return:
                    h.SubmittedAt = null; h.NeedsResurvey = true; h.ResurveyReason = reason; h.ResurveyMarkedAt = now; h.ResurveyMarkedBy = me.UserId;
                    foreach (var th in await db.FieldTaskHouses.Where(t => t.HouseId == h.Id).ToListAsync(ct)) { th.Result = TaskHouseResult.Resurvey; th.ReviewNote = reason; th.ReviewedAt = now; }
                    break;
                case ReviewAction.Reject:
                    h.SubmittedAt = null;
                    break;
            }
            db.HouseReviewEvents.Add(new HouseReviewEvent { HouseId = h.Id, FromStage = from, ToStage = to.Value, Action = action.ToString(), ByUserId = me.UserId, ByUserName = me.FullName ?? me.Username, At = now, Reason = reason });
            db.AuditLogs.Add(new AuditLog { At = now, UserId = me.UserId, Username = me.Username, Ip = me.Ip, UserAgent = me.UserAgent, EntityType = nameof(House), EntityId = h.Id.ToString(),
                Action = action == ReviewAction.Approve ? "Approve" : "Review", Summary = $"{Labels[action]}: {EnumLabels.Label(from)} → {EnumLabels.Label(to.Value)}{(reason is null ? "" : " — " + reason)}" });
            var title = $"Hồ sơ {h.HouseCode}: {Labels[action]}";
            var body = $"{h.NewAddress}{(reason is null ? "" : " — Lý do: " + reason)}";
            if (action != ReviewAction.Submit)
            {
                if (h.CreatedBy is { } creator && creator != me.UserId) notify.Add((creator, title, body, $"/houses/{h.Id}"));
                if (h.SubmittedBy is { } sub && sub != me.UserId && sub != h.CreatedBy) notify.Add((sub, title, body, $"/houses/{h.Id}"));
            }
        }
        if (errors.Count > 0 && errors.Count == houses.Count) throw new BusinessException("HS_STAGE_INVALID", string.Join("; ", errors.Take(5)), 409);
        await db.SaveChangesAsync(ct);

        if (action == ReviewAction.Submit)
        {
            // Tình huống 4: người tiếp nhận (cán bộ có quyền kiểm tra trong phạm vi) nhận thông báo.
            var communeIds = houses.Select(h => h.CommuneId).Distinct().ToList();
            var checkers = await db.Users.AsNoTracking()
                .Where(u => !u.IsLocked && u.UserRoles.Any(ur => ur.Role!.RolePermissions.Any(rp => rp.PermissionCode == Perms.ReviewCheck)))
                .Where(u => u.AccountLevel == AccountLevel.System || (u.AdminUnitId != null && communeIds.Contains(u.AdminUnitId.Value)))
                .Select(u => u.Id).ToListAsync(ct);
            var link = houses.Count == 1 ? $"/houses/{houses[0].Id}" : "/houses?kpi=waitCheck";
            await notifier.NotifyAsync(checkers.Where(c => c != me.UserId), houses.Count == 1 ? $"Hồ sơ {houses[0].HouseCode} chờ kiểm tra" : $"{houses.Count} hồ sơ chờ kiểm tra",
                $"{me.FullName} chuyển {(houses.Count == 1 ? houses[0].NewAddress : $"{houses.Count} hồ sơ")} sang kiểm tra", link, "review", ct);
        }
        foreach (var g in notify.GroupBy(n => n.user))
        {
            if (g.Count() == 1) await notifier.NotifyAsync([g.Key], g.First().title, g.First().body, g.First().link, "review", ct);
            else await notifier.NotifyAsync([g.Key], $"{g.Count()} hồ sơ: {Labels[action]}", reason, "/houses", "review", ct);
        }
        await notifier.BroadcastAsync("houses");
        return houses.Count - errors.Count;
    }

    private void Require(ReviewAction a)
    {
        var perm = a switch
        {
            ReviewAction.Submit => me.Has(Perms.HouseCreate) || me.Has(Perms.HouseUpdate) || me.Has(Perms.SurveyTaskExecute),
            ReviewAction.Check => me.Has(Perms.ReviewCheck),
            ReviewAction.Approve => me.Has(Perms.ReviewApprove),
            ReviewAction.Sign => me.Has(Perms.ReviewSign),
            ReviewAction.Reject => me.Has(Perms.ReviewReject),
            ReviewAction.Return => me.Has(Perms.ReviewReject) || me.Has(Perms.HouseMarkResurvey) || me.Has(Perms.ReviewCheck),
            _ => false,
        };
        if (!perm) throw new ForbiddenException($"Bạn không có quyền '{Labels[a]}'");
    }

    /// <summary>HS-10: mark houses for re-survey with reason; notifies the responsible surveyors.</summary>
    public async Task<int> MarkResurveyAsync(IReadOnlyCollection<Guid> ids, string reason, CancellationToken ct = default)
    {
        if (!me.Has(Perms.HouseMarkResurvey)) throw new ForbiddenException();
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("HS_REASON_REQUIRED", "Phải nhập lý do khảo sát lại");
        var houses = await db.Houses.Where(h => ids.Contains(h.Id)).ToListAsync(ct);
        var now = DateTime.UtcNow;
        foreach (var h in houses)
        {
            h.NeedsResurvey = true; h.ResurveyReason = reason; h.ResurveyMarkedAt = now; h.ResurveyMarkedBy = me.UserId;
            if (h.ReviewStage is ReviewStage.Checked or ReviewStage.Approved) h.ReviewStage = ReviewStage.Proposed;
            h.SubmittedAt = null;
            db.HouseReviewEvents.Add(new HouseReviewEvent { HouseId = h.Id, FromStage = h.ReviewStage, ToStage = h.ReviewStage, Action = "MarkResurvey", ByUserId = me.UserId, ByUserName = me.FullName, At = now, Reason = reason });
        }
        var hids = houses.Select(h => h.Id).ToList();
        foreach (var th in await db.FieldTaskHouses.Where(t => hids.Contains(t.HouseId)).ToListAsync(ct)) { th.Result = TaskHouseResult.Resurvey; th.ReviewNote = reason; th.ReviewedAt = now; }
        await db.SaveChangesAsync(ct);
        // Responsible surveyor = assignee of the task containing the house, else creator.
        var assignees = await db.FieldTaskHouses.Where(t => hids.Contains(t.HouseId))
            .Join(db.FieldTasks, t => t.TaskId, ft => ft.Id, (t, ft) => ft.AssigneeUserId).Distinct().ToListAsync(ct);
        var creators = houses.Where(h => h.CreatedBy is not null).Select(h => h.CreatedBy!.Value);
        await notifier.NotifyAsync(assignees.Concat(creators).Where(u => u != me.UserId).Distinct(), $"{houses.Count} nhà cần khảo sát lại", reason, "/houses?kpi=resurvey", "resurvey", ct);
        await notifier.BroadcastAsync("houses");
        return houses.Count;
    }
}

/// <summary>§9 "Gợi ý số nhà" — wraps the pure NumberSuggester with data from the database.</summary>
public class NumberSuggestService(IAppDbContext db, ISettingsService settings)
{
    public async Task<object> SuggestAsync(Guid? houseId, Guid? streetId, double? lng, double? lat, Parity? side, CancellationToken ct = default)
    {
        House? h = null;
        if (houseId is not null) h = await db.Houses.AsNoTracking().FirstOrDefaultAsync(x => x.Id == houseId, ct) ?? throw new NotFoundException();
        var sid = streetId ?? h?.StreetId ?? throw new BusinessException("SUGGEST_NO_STREET", "Chưa xác định tuyến đường");
        var street = await db.Streets.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sid, ct) ?? throw new NotFoundException("Tuyến không tồn tại");
        if (street.Geometry is null) throw new BusinessException("SUGGEST_NO_GEOMETRY", "Tuyến chưa được số hóa trên bản đồ, chưa thể gợi ý số");
        var point = lng is not null && lat is not null ? GeoMath.Pt(lng.Value, lat.Value) : h?.Location ?? throw new BusinessException("SUGGEST_NO_LOCATION", "Nhà chưa có tọa độ, chưa thể gợi ý số");
        var pos = GeoMath.Locate(street.Geometry, point);
        var parity = side ?? ParityRules.ParityOf(pos.Side, street.OddSide);
        var targetSide = ParityRules.SideOf(parity, street.OddSide);

        var neighbors = await db.Houses.IgnoreQueryFilters().AsNoTracking()
            .Where(x => !x.IsDeleted && x.StreetId == sid && x.Id != houseId && x.CurrentNumber != null && x.ChainageM != null)
            .Select(x => new { x.Id, x.CurrentNumber, x.ChainageM, x.ComputedSide, x.Side }).ToListAsync(ct);
        var sameSide = neighbors.Where(n => n.ComputedSide == targetSide || (n.ComputedSide == null && n.Side == parity))
            .Select(n => new NumberedNeighbor(n.Id, n.CurrentNumber!, n.ChainageM!.Value)).ToList();
        var s = await settings.GetAsync(ct);
        var r = NumberSuggester.Suggest(new SuggestInput(pos.ChainageM, parity, sameSide, s.SubSuffixStyle, street.NumberingMethod, street.DistanceUnitM));
        return new
        {
            r.Number, r.Reason, r.Alternatives, r.PrevNumber, r.NextNumber, r.IsSub,
            Parity = parity.ToString(), pos.ChainageM, Side = pos.Side.ToString(), pos.DistanceM, StreetId = sid, Street = street.Name,
        };
    }
}
