using System.Security.Cryptography;
using BlueAddress.Application.Common;
using BlueAddress.Application.Settings;
using BlueAddress.Domain;
using BlueAddress.Infrastructure.Export;
using BlueAddress.Infrastructure.Persistence;
using BlueAddress.Infrastructure.Signing;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace BlueAddress.Infrastructure.Services;

public record DossierInput(DossierRequestType RequestType, DossierChannel Channel, string ApplicantName, string? ApplicantIdNumber, string? ApplicantPhone,
    string? ApplicantAddress, string? Content, Guid? HouseId, Guid? AssigneeId, Guid? FeedbackId);
public record DossierQuery(string? Search, DossierStatus? Status, DossierStep? Step, DossierRequestType? RequestType, string? Due, bool Mine = false, int Page = 1, int PageSize = 20);
public record AdvanceInput(string? Note, Guid? NextAssigneeId, bool Skip = false, string? Result = null);
public record ReasonBody(string? Reason);
public record AssignBody(Guid UserId, string? Note);
public record LinkHouseBody(Guid HouseId);
public record SurveyTaskBody(Guid AssigneeUserId, DateOnly? DueDate, string? Notes);
public record NoteBody(string Content);

/// <summary>
/// HC-01 tiếp nhận (số HS-YYYY-nnnnnn theo sequence từng năm, mã tra cứu, phiếu tiếp nhận), HC-02 quy trình 8 bước có người xử lý + thời hạn từng bước,
/// từ chối, mở lại (bắt buộc lý do), tạo nhiệm vụ khảo sát cho mobile; HC-03 liên kết hồ sơ số nhà, đính kèm theo bước, ghi chú, lịch sử;
/// giấy chứng nhận số nhà + ký số (3 cách).
/// </summary>
public class DossierService(AppDbContext db, ICurrentUser me, ISettingsService settings, IPiiProtector pii, IFileStorage storage, INotifier notifier,
    INotificationChannel channel, IEnumerable<IDigitalSignatureProvider> signers)
{
    public static readonly DossierStep[] Flow = [DossierStep.Receive, DossierStep.Assign, DossierStep.Appraise, DossierStep.Survey, DossierStep.ApproveNumber, DossierStep.IssuePlate, DossierStep.Return];
    /// <summary>Steps that may be skipped with a note (e.g. "Xác nhận số nhà" needs no survey / new plate).</summary>
    public static readonly DossierStep[] Skippable = [DossierStep.Survey, DossierStep.IssuePlate];
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public static string NewCode(int len = 8) => new(Enumerable.Range(0, len).Select(_ => Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]).ToArray());

    private void Require(params string[] perms)
    {
        if (!perms.Any(me.Has)) throw new BusinessException("FORBIDDEN", "Bạn không có quyền thực hiện thao tác này", 403);
    }

    /// <summary>Adds working days (Mon–Fri). Public holidays are not modelled yet (docs/CAU_HOI_NGHIEP_VU.md).</summary>
    public static DateTime AddWorkingDays(DateTime utc, int days)
    {
        var d = utc.AddHours(7);
        while (days > 0)
        {
            d = d.AddDays(1);
            if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) days--;
        }
        // Due at 17:00 Vietnam time of that working day.
        return new DateTime(d.Year, d.Month, d.Day, 17, 0, 0, DateTimeKind.Utc).AddHours(-7);
    }

    private async Task<DateTime> StepDueAsync(DossierStep step, DateTime from, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        return from.AddHours(s.DossierStepHours.TryGetValue(step.ToString(), out var h) ? h : 24);
    }

    private async Task<string> NextNumberAsync(CancellationToken ct)
    {
        var year = DateTime.UtcNow.AddHours(7).Year;
        // One PostgreSQL sequence per year: concurrency-safe, never reused.
        await db.Database.ExecuteSqlRawAsync($"CREATE SEQUENCE IF NOT EXISTS dossier_no_{year}", ct);
        var n = await db.Database.SqlQueryRaw<long>($"SELECT nextval('dossier_no_{year}') AS \"Value\"").SingleAsync(ct);
        return $"HS-{year}-{n:000000}";
    }

    private Task<List<Guid>> UsersWithAsync(string perm, Guid communeId, CancellationToken ct) => db.Users.AsNoTracking()
        .Where(u => !u.IsLocked && u.UserRoles.Any(ur => ur.Role!.RolePermissions.Any(rp => rp.PermissionCode == perm)))
        .Where(u => u.AdminUnitId == null || u.AdminUnitId == communeId || db.AdminUnits.Any(a => a.Id == u.AdminUnitId && a.ParentId == communeId))
        .Select(u => u.Id).ToListAsync(ct);

    private async Task<string?> UserNameAsync(Guid? id, CancellationToken ct) =>
        id is null ? null : await db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => u.Id == id).Select(u => u.FullName).FirstOrDefaultAsync(ct);

    private async Task<Guid> CommuneOfAsync(Guid? houseId, CancellationToken ct)
    {
        if (houseId is { } hid) return await db.Houses.Where(h => h.Id == hid).Select(h => (Guid?)h.CommuneId).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Không tìm thấy hồ sơ nhà");
        if (me.CommuneId is { } c) return c;
        return await db.AdminUnits.Where(a => a.Level == AdminLevel.Commune).OrderBy(a => a.SortOrder).Select(a => a.Id).FirstAsync(ct);
    }

    // ---------------- HC-01 ----------------

    public async Task<object> CreateAsync(DossierInput i, CancellationToken ct = default)
    {
        Require(Perms.DossierReceive);
        if (string.IsNullOrWhiteSpace(i.ApplicantName)) throw new BusinessException("VALIDATION", "Họ tên người nộp là bắt buộc");
        var s = await settings.GetAsync(ct);
        var now = DateTime.UtcNow;
        var d = new AdminDossier
        {
            DossierNo = await NextNumberAsync(ct), RequestType = i.RequestType, Channel = i.Channel, CommuneId = await CommuneOfAsync(i.HouseId, ct),
            ApplicantName = i.ApplicantName.Trim(), ApplicantIdNumberEnc = pii.Encrypt(Clean(i.ApplicantIdNumber)), ApplicantPhoneEnc = pii.Encrypt(Clean(i.ApplicantPhone)),
            ApplicantAddress = i.ApplicantAddress?.Trim(), Content = i.Content?.Trim(), HouseId = i.HouseId, ReceivedAt = now, DueDate = AddWorkingDays(now, s.DossierDueDays),
            TrackingCode = NewCode(), CurrentStep = DossierStep.Assign,
        };
        db.AdminDossiers.Add(d);
        db.DossierSteps.Add(new DossierStepRecord { DossierId = d.Id, Step = DossierStep.Receive, AssigneeUserId = me.UserId, AssigneeName = me.FullName, StartedAt = now, DueAt = await StepDueAsync(DossierStep.Receive, now, ct), CompletedAt = now, Note = "Tiếp nhận hồ sơ" });
        var assignee = i.AssigneeId;
        db.DossierSteps.Add(new DossierStepRecord { DossierId = d.Id, Step = DossierStep.Assign, AssigneeUserId = assignee, AssigneeName = await UserNameAsync(assignee, ct), StartedAt = now, DueAt = await StepDueAsync(DossierStep.Assign, now, ct) });
        d.CurrentAssigneeId = assignee;
        if (i.FeedbackId is { } fid)
            await db.CitizenFeedback.Where(f => f.Id == fid).ExecuteUpdateAsync(u => u.SetProperty(f => f.Status, FeedbackStatus.Processing)
                .SetProperty(f => f.Response, $"Đã tiếp nhận thành hồ sơ hành chính {d.DossierNo}").SetProperty(f => f.HandledBy, me.UserId), ct);
        await db.SaveChangesAsync(ct);
        var to = assignee is { } a ? [a] : await UsersWithAsync(Perms.DossierAssign, d.CommuneId, ct);
        await notifier.NotifyAsync(to.Where(x => x != me.UserId), "Hồ sơ hành chính mới cần phân công", $"{d.DossierNo} – {EnumLabels.Label(d.RequestType)} – {d.ApplicantName}", $"/dossiers/{d.Id}", "dossier", ct);
        return new { d.Id, d.DossierNo, d.TrackingCode };
    }

    private static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : new string(v.Where(char.IsLetterOrDigit).ToArray());

    public async Task<object> ListAsync(DossierQuery q, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var soon = now.AddHours(24);
        var x = db.AdminDossiers.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var s = q.Search.Trim();
            var like = "%" + s + "%";
            x = x.Where(d => EF.Functions.ILike(d.DossierNo, like) || EF.Functions.ILike(d.ApplicantName, like) || d.TrackingCode == s.ToUpper() || (d.Content != null && EF.Functions.ILike(d.Content, like)));
        }
        if (q.Status is { } st) x = x.Where(d => d.Status == st);
        if (q.Step is { } sp) x = x.Where(d => d.CurrentStep == sp);
        if (q.RequestType is { } rt) x = x.Where(d => d.RequestType == rt);
        if (q.Mine && me.UserId is { } uid) x = x.Where(d => d.CurrentAssigneeId == uid);
        x = q.Due switch
        {
            "overdue" => x.Where(d => d.Status == DossierStatus.Processing && (d.DueDate < now || db.DossierSteps.Any(r => r.DossierId == d.Id && r.CompletedAt == null && r.DueAt < now))),
            "soon" => x.Where(d => d.Status == DossierStatus.Processing && d.DueDate >= now && d.DueDate < soon.AddDays(1)),
            _ => x,
        };
        var total = await x.CountAsync(ct);
        var rows = await x.OrderByDescending(d => d.ReceivedAt).Skip((Math.Max(1, q.Page) - 1) * q.PageSize).Take(Math.Clamp(q.PageSize, 1, 200))
            .Select(d => new
            {
                d.Id, d.DossierNo, d.RequestType, d.Channel, d.ApplicantName, d.CurrentStep, d.Status, d.ReceivedAt, d.DueDate, d.CompletedAt, d.TrackingCode, d.HouseId,
                HouseNumber = d.House != null ? d.House.CurrentNumber : null, HouseCode = d.House != null ? d.House.HouseCode : null,
                Assignee = db.Users.Where(u => u.Id == d.CurrentAssigneeId).Select(u => u.FullName).FirstOrDefault(),
                StepDueAt = db.DossierSteps.Where(r => r.DossierId == d.Id && r.CompletedAt == null).Select(r => (DateTime?)r.DueAt).FirstOrDefault(),
                Signed = d.SignedPdfKey != null,
            }).ToListAsync(ct);
        var items = rows.Select(r => new
        {
            r.Id, r.DossierNo, r.RequestType, r.Channel, r.ApplicantName, r.CurrentStep, r.Status, r.ReceivedAt, r.DueDate, r.CompletedAt, r.TrackingCode, r.HouseId, r.HouseNumber, r.HouseCode, r.Assignee, r.StepDueAt, r.Signed,
            // Tiêu chí 21: tô màu sắp đến hạn / trễ hạn.
            DueState = r.Status != DossierStatus.Processing ? (r.CompletedAt > r.DueDate ? "late" : "ok")
                : r.DueDate < now || r.StepDueAt < now ? "overdue" : r.DueDate < soon.AddDays(1) || r.StepDueAt < now.AddHours(4) ? "soon" : "ok",
        });
        var counts = await db.AdminDossiers.AsNoTracking().GroupBy(_ => 1).Select(g => new
        {
            processing = g.Count(d => d.Status == DossierStatus.Processing),
            overdue = g.Count(d => d.Status == DossierStatus.Processing && (d.DueDate < now || db.DossierSteps.Any(r => r.DossierId == d.Id && r.CompletedAt == null && r.DueAt < now))),
            completed = g.Count(d => d.Status == DossierStatus.Completed),
            rejected = g.Count(d => d.Status == DossierStatus.Rejected),
            mine = g.Count(d => d.Status == DossierStatus.Processing && d.CurrentAssigneeId == me.UserId),
        }).FirstOrDefaultAsync(ct);
        return new { items, total, counts };
    }

    private async Task<AdminDossier> LoadAsync(Guid id, CancellationToken ct) =>
        await db.AdminDossiers.Include(d => d.Steps).FirstOrDefaultAsync(d => d.Id == id, ct) ?? throw new NotFoundException("Không tìm thấy hồ sơ hành chính");

    public async Task<object> GetAsync(Guid id, CancellationToken ct = default)
    {
        var d = await db.AdminDossiers.AsNoTracking().Include(x => x.Steps).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Không tìm thấy hồ sơ hành chính");
        var now = DateTime.UtcNow;
        var house = d.HouseId is { } hid ? await db.Houses.AsNoTracking().Where(h => h.Id == hid).Select(h => new
        {
            h.Id, h.HouseCode, h.CurrentNumber, h.NewAddress, h.OldAddress, h.NumberStatus, h.ReviewStage, h.PlateStatus, h.OwnerName,
            Street = h.Street != null ? h.Street.Name : h.RawStreetName, Hamlet = h.Hamlet != null ? h.Hamlet.Name : null, Lng = h.Location != null ? h.Location.X : (double?)null, Lat = h.Location != null ? h.Location.Y : (double?)null,
        }).FirstOrDefaultAsync(ct) : null;
        var attachments = await db.DossierAttachments.AsNoTracking().Where(a => a.DossierId == id).OrderBy(a => a.UploadedAt)
            .Select(a => new { a.Id, a.FileName, a.DocType, a.StepId, a.UploadedAt, a.Size, By = db.Users.Where(u => u.Id == a.UploadedBy).Select(u => u.FullName).FirstOrDefault() }).ToListAsync(ct);
        var notes = await db.DossierNotes.AsNoTracking().Where(n => n.DossierId == id).OrderBy(n => n.At).ToListAsync(ct);
        var surveyTask = d.SurveyTaskId is { } tid ? await db.FieldTasks.AsNoTracking().Where(t => t.Id == tid).Select(t => new { t.Id, t.Status, Assignee = t.Assignee!.FullName, t.DueDate }).FirstOrDefaultAsync(ct) : null;
        var open = d.Steps.FirstOrDefault(s => s.CompletedAt == null);
        return new
        {
            d.Id, d.DossierNo, d.RequestType, d.Channel, d.ApplicantName, ApplicantIdNumber = VnText.MaskId(pii.Decrypt(d.ApplicantIdNumberEnc)), ApplicantPhone = VnText.MaskPhone(pii.Decrypt(d.ApplicantPhoneEnc)),
            d.ApplicantAddress, d.Content, d.CurrentStep, d.Status, d.ReceivedAt, d.DueDate, d.CompletedAt, d.Result, d.RejectReason, d.TrackingCode, d.CurrentAssigneeId,
            CurrentAssignee = await UserNameAsync(d.CurrentAssigneeId, ct), d.CertificateNo, HasCertificate = d.CertificatePdfKey != null, Signed = d.SignedPdfKey != null, d.SignedAt, d.SignedBy, d.SignatureProvider, d.Version,
            Overdue = d.Status == DossierStatus.Processing && (d.DueDate < now || open?.DueAt < now),
            Steps = d.Steps.OrderBy(s => s.StartedAt).ThenBy(s => Array.IndexOf(Flow, s.Step)).Select(s => new
            {
                s.Id, s.Step, s.AssigneeUserId, s.AssigneeName, s.StartedAt, s.DueAt, s.CompletedAt, s.Note,
                IsOverdue = s.IsOverdue || (s.CompletedAt == null && s.DueAt < now),
                State = s.CompletedAt == null ? (s.DueAt < now ? "overdue" : s.DueAt < now.AddHours(4) ? "soon" : "open") : s.IsOverdue ? "late" : "done",
            }),
            House = house, Attachments = attachments, Notes = notes.Select(n => new { n.Id, n.Content, n.ByUserName, n.At }), SurveyTask = surveyTask,
            Flow, Skippable,
        };
    }

    // ---------------- HC-02 ----------------

    private string StepPerm(DossierStep s) => s switch
    {
        DossierStep.Assign => Perms.DossierAssign,
        DossierStep.ApproveNumber => Perms.DossierApprove,
        _ => Perms.DossierProcess,
    };

    public async Task<object> AdvanceAsync(Guid id, AdvanceInput i, CancellationToken ct = default)
    {
        var d = await LoadAsync(id, ct);
        if (d.Status != DossierStatus.Processing) throw new BusinessException("DOSSIER_CLOSED", "Hồ sơ đã kết thúc, cần mở lại trước khi xử lý", 409);
        var step = d.CurrentStep;
        var isAssignee = d.CurrentAssigneeId == me.UserId;
        if (!(me.Has(StepPerm(step)) || (isAssignee && step != DossierStep.ApproveNumber && me.Has(Perms.DossierProcess))))
            throw new BusinessException("FORBIDDEN", $"Bạn không có quyền xử lý bước {EnumLabels.Label(step)}", 403);
        if (i.Skip && !Skippable.Contains(step)) throw new BusinessException("STEP_NOT_SKIPPABLE", $"Không được bỏ qua bước {EnumLabels.Label(step)}");
        if (i.Skip && string.IsNullOrWhiteSpace(i.Note)) throw new BusinessException("VALIDATION", "Bỏ qua bước phải ghi lý do");
        Guid? next = i.NextAssigneeId;
        switch (step)
        {
            case DossierStep.Assign when next is null:
                throw new BusinessException("VALIDATION", "Chọn cán bộ thụ lý để phân công");
            case DossierStep.Appraise when d.HouseId is null:
                throw new BusinessException("DOSSIER_NO_HOUSE", "Thẩm định xong cần liên kết hồ sơ số nhà (chọn có sẵn hoặc tạo mới) – HC-03");
            case DossierStep.Survey when !i.Skip && d.SurveyTaskId is { } tid && await db.FieldTasks.AnyAsync(t => t.Id == tid && t.Status != FieldTaskStatus.Completed, ct):
                throw new BusinessException("SURVEY_OPEN", "Nhiệm vụ khảo sát của hồ sơ chưa được nghiệm thu");
            case DossierStep.ApproveNumber when d.RequestType is not DossierRequestType.Confirm:
            {
                var h = await db.Houses.AsNoTracking().Where(x => x.Id == d.HouseId).Select(x => new { x.CurrentNumber, x.ReviewStage }).FirstAsync(ct);
                if (string.IsNullOrWhiteSpace(h.CurrentNumber)) throw new BusinessException("HOUSE_NO_NUMBER", "Hồ sơ nhà chưa có số – dùng chức năng gợi ý số nhà và lưu trước khi duyệt");
                break;
            }
            case DossierStep.IssuePlate when !i.Skip && d.HouseId is { } hid2 && !await db.HousePlates.AnyAsync(p => p.HouseId == hid2 && !p.IsDeleted && p.Status != PlateStatus.Revoked, ct):
                throw new BusinessException("NO_PLATE", "Chưa cấp biển số cho nhà này (Biển số nhà → Cấp biển) hoặc chọn bỏ qua bước");
        }
        var now = DateTime.UtcNow;
        var cur = d.Steps.FirstOrDefault(s => s.CompletedAt == null && s.Step == step);
        if (cur is null)
        {
            cur = new DossierStepRecord { DossierId = d.Id, Step = step, StartedAt = now, DueAt = now };
            db.DossierSteps.Add(cur);
        }
        cur.CompletedAt = now;
        cur.IsOverdue = now > cur.DueAt;
        cur.AssigneeUserId ??= me.UserId;
        cur.AssigneeName ??= me.FullName;
        cur.Note = (i.Skip ? "[Bỏ qua] " : "") + (i.Note?.Trim() ?? (step == DossierStep.Assign ? $"Phân công cho {await UserNameAsync(next, ct)}" : null));
        if (cur.AssigneeUserId != me.UserId) cur.Note = $"{cur.Note} (thực hiện bởi {me.FullName})".Trim();

        var idx = Array.IndexOf(Flow, step);
        if (step == DossierStep.Return)
        {
            d.Status = DossierStatus.Completed;
            d.CompletedAt = now;
            d.Result = string.IsNullOrWhiteSpace(i.Result) ? DefaultResult(d) : i.Result.Trim();
            d.CurrentAssigneeId = null;
            await db.SaveChangesAsync(ct);
            await TellApplicantAsync(d, $"Hồ sơ {d.DossierNo} đã có kết quả: {d.Result}", ct);
            await notifier.BroadcastAsync("dashboard");
            return new { d.Status, d.CurrentStep };
        }
        var nextStep = Flow[idx + 1];
        // Keep the same handler through the processing steps unless re-assigned.
        var assignee = next ?? (nextStep == DossierStep.ApproveNumber ? null : d.CurrentAssigneeId ?? me.UserId);
        d.CurrentStep = nextStep;
        d.CurrentAssigneeId = assignee;
        db.DossierSteps.Add(new DossierStepRecord { DossierId = d.Id, Step = nextStep, AssigneeUserId = assignee, AssigneeName = await UserNameAsync(assignee, ct), StartedAt = now, DueAt = await StepDueAsync(nextStep, now, ct) });
        await db.SaveChangesAsync(ct);
        var to = assignee is { } a ? [a] : await UsersWithAsync(StepPerm(nextStep), d.CommuneId, ct);
        await notifier.NotifyAsync(to.Where(x => x != me.UserId), $"Hồ sơ {d.DossierNo}: bước {EnumLabels.Label(nextStep)}", $"{EnumLabels.Label(d.RequestType)} – {d.ApplicantName}", $"/dossiers/{d.Id}", "dossier", ct);
        return new { d.Status, d.CurrentStep };
    }

    private static string DefaultResult(AdminDossier d) => d.RequestType switch
    {
        DossierRequestType.Confirm => "Đã cấp giấy xác nhận số nhà",
        DossierRequestType.Reissue => "Đã cấp lại giấy chứng nhận số nhà",
        DossierRequestType.AdjustNumber => "Đã điều chỉnh số nhà và cấp giấy chứng nhận",
        _ => "Đã cấp số nhà và giấy chứng nhận số nhà",
    };

    private async Task TellApplicantAsync(AdminDossier d, string message, CancellationToken ct)
    {
        var phone = pii.Decrypt(d.ApplicantPhoneEnc);
        if (!string.IsNullOrWhiteSpace(phone)) await channel.SendAsync(phone, $"Hồ sơ {d.DossierNo}", $"{message}. Tra cứu: mã {d.TrackingCode}", ct);
    }

    public async Task<object> AssignAsync(Guid id, AssignBody b, CancellationToken ct = default)
    {
        Require(Perms.DossierAssign);
        var d = await LoadAsync(id, ct);
        if (d.Status != DossierStatus.Processing) throw new BusinessException("DOSSIER_CLOSED", "Hồ sơ đã kết thúc", 409);
        var name = await UserNameAsync(b.UserId, ct) ?? throw new NotFoundException("Không tìm thấy cán bộ");
        var cur = d.Steps.FirstOrDefault(s => s.CompletedAt == null);
        if (cur is not null) { cur.AssigneeUserId = b.UserId; cur.AssigneeName = name; }
        d.CurrentAssigneeId = b.UserId;
        db.DossierNotes.Add(new DossierNote { DossierId = id, Content = $"Chuyển người xử lý bước {EnumLabels.Label(d.CurrentStep)} cho {name}{(string.IsNullOrWhiteSpace(b.Note) ? "" : ": " + b.Note.Trim())}", ByUserId = me.UserId, ByUserName = me.FullName, At = DateTime.UtcNow });
        await db.SaveChangesAsync(ct);
        await notifier.NotifyAsync([b.UserId], $"Hồ sơ {d.DossierNo} được giao cho bạn", $"Bước {EnumLabels.Label(d.CurrentStep)} – {d.ApplicantName}", $"/dossiers/{d.Id}", "dossier", ct);
        return new { ok = true };
    }

    public async Task<object> RejectAsync(Guid id, ReasonBody b, CancellationToken ct = default)
    {
        Require(Perms.DossierProcess, Perms.DossierApprove);
        if (string.IsNullOrWhiteSpace(b.Reason)) throw new BusinessException("VALIDATION", "Từ chối phải ghi lý do");
        var d = await LoadAsync(id, ct);
        if (d.Status != DossierStatus.Processing) throw new BusinessException("DOSSIER_CLOSED", "Hồ sơ đã kết thúc", 409);
        var now = DateTime.UtcNow;
        foreach (var s in d.Steps.Where(s => s.CompletedAt == null)) { s.CompletedAt = now; s.IsOverdue = now > s.DueAt; s.Note = "Dừng do từ chối hồ sơ"; }
        db.DossierSteps.Add(new DossierStepRecord { DossierId = id, Step = DossierStep.Rejected, AssigneeUserId = me.UserId, AssigneeName = me.FullName, StartedAt = now, DueAt = now, CompletedAt = now, Note = b.Reason.Trim() });
        d.Status = DossierStatus.Rejected;
        d.CurrentStep = DossierStep.Rejected;
        d.RejectReason = b.Reason.Trim();
        d.CompletedAt = now;
        d.CurrentAssigneeId = null;
        await db.SaveChangesAsync(ct);
        await TellApplicantAsync(d, $"Hồ sơ {d.DossierNo} không được giải quyết. Lý do: {d.RejectReason}", ct);
        return new { d.Status };
    }

    public async Task<object> ReopenAsync(Guid id, ReasonBody b, CancellationToken ct = default)
    {
        Require(Perms.DossierReopen);
        if (string.IsNullOrWhiteSpace(b.Reason)) throw new BusinessException("VALIDATION", "Mở lại hồ sơ phải ghi lý do");
        var d = await LoadAsync(id, ct);
        if (d.Status == DossierStatus.Processing) throw new BusinessException("DOSSIER_OPEN", "Hồ sơ đang được xử lý", 409);
        var now = DateTime.UtcNow;
        // Back to Appraise (re-check), keeping all history.
        var back = DossierStep.Appraise;
        d.Status = DossierStatus.Processing;
        d.CurrentStep = back;
        d.CompletedAt = null;
        d.Result = null;
        var s = await settings.GetAsync(ct);
        if (d.DueDate < now) d.DueDate = AddWorkingDays(now, Math.Max(1, s.DossierDueDays / 2));
        var handler = d.Steps.Where(x => x.Step == DossierStep.Appraise).OrderByDescending(x => x.StartedAt).Select(x => x.AssigneeUserId).FirstOrDefault() ?? me.UserId;
        d.CurrentAssigneeId = handler;
        db.DossierSteps.Add(new DossierStepRecord { DossierId = id, Step = back, AssigneeUserId = handler, AssigneeName = await UserNameAsync(handler, ct), StartedAt = now, DueAt = await StepDueAsync(back, now, ct), Note = $"Mở lại: {b.Reason.Trim()}" });
        db.DossierNotes.Add(new DossierNote { DossierId = id, Content = $"Mở lại hồ sơ – lý do: {b.Reason.Trim()}", ByUserId = me.UserId, ByUserName = me.FullName, At = now });
        await db.SaveChangesAsync(ct);
        if (handler is { } h && h != me.UserId)
            await notifier.NotifyAsync([h], $"Hồ sơ {d.DossierNo} được mở lại", b.Reason.Trim(), $"/dossiers/{d.Id}", "dossier", ct);
        return new { d.Status, d.CurrentStep };
    }

    // ---------------- HC-03 ----------------

    public async Task<object> LinkHouseAsync(Guid id, LinkHouseBody b, CancellationToken ct = default)
    {
        Require(Perms.DossierProcess, Perms.DossierReceive);
        var d = await LoadAsync(id, ct);
        var h = await db.Houses.AsNoTracking().Where(x => x.Id == b.HouseId).Select(x => new { x.Id, x.HouseCode, x.CommuneId }).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Không tìm thấy hồ sơ nhà");
        d.HouseId = h.Id;
        db.DossierNotes.Add(new DossierNote { DossierId = id, Content = $"Liên kết hồ sơ số nhà {h.HouseCode}", ByUserId = me.UserId, ByUserName = me.FullName, At = DateTime.UtcNow });
        await db.SaveChangesAsync(ct);
        return new { ok = true };
    }

    public async Task<object> AddNoteAsync(Guid id, NoteBody b, CancellationToken ct = default)
    {
        Require(Perms.DossierProcess, Perms.DossierReceive, Perms.DossierApprove, Perms.DossierAssign);
        if (string.IsNullOrWhiteSpace(b.Content)) throw new BusinessException("VALIDATION", "Nội dung ghi chú trống");
        _ = await LoadAsync(id, ct);
        var n = new DossierNote { DossierId = id, Content = b.Content.Trim(), ByUserId = me.UserId, ByUserName = me.FullName, At = DateTime.UtcNow };
        db.DossierNotes.Add(n);
        await db.SaveChangesAsync(ct);
        return new { n.Id };
    }

    private static readonly string[] AllowedExt = [".pdf", ".jpg", ".jpeg", ".png", ".doc", ".docx", ".xls", ".xlsx"];

    public async Task<object> AddAttachmentAsync(Guid id, Stream file, string fileName, string? docType, long size, CancellationToken ct = default)
    {
        Require(Perms.DossierProcess, Perms.DossierReceive);
        var d = await LoadAsync(id, ct);
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (!AllowedExt.Contains(ext)) throw new BusinessException("FILE_TYPE", "Chỉ nhận tệp PDF, ảnh, Word, Excel");
        if (size > 20 * 1024 * 1024) throw new BusinessException("FILE_TOO_LARGE", "Tệp tối đa 20 MB");
        var a = new DossierAttachment
        {
            DossierId = id, StepId = d.Steps.FirstOrDefault(s => s.CompletedAt == null)?.Id, FileName = Path.GetFileName(fileName), DocType = string.IsNullOrWhiteSpace(docType) ? "Khác" : docType.Trim(),
            UploadedBy = me.UserId, UploadedAt = DateTime.UtcNow, Size = size,
        };
        a.ObjectKey = $"dossiers/{id}/{a.Id}{ext}";
        await storage.PutAsync(a.ObjectKey, file, ext == ".pdf" ? "application/pdf" : "application/octet-stream", ct);
        db.DossierAttachments.Add(a);
        await db.SaveChangesAsync(ct);
        return new { a.Id };
    }

    public async Task<(Stream data, string name)> GetAttachmentAsync(Guid id, Guid attId, CancellationToken ct = default)
    {
        _ = await LoadAsync(id, ct);
        var a = await db.DossierAttachments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == attId && x.DossierId == id, ct) ?? throw new NotFoundException("Không tìm thấy tệp");
        return (await storage.GetAsync(a.ObjectKey, ct), a.FileName);
    }

    public async Task DeleteAttachmentAsync(Guid id, Guid attId, CancellationToken ct = default)
    {
        Require(Perms.DossierProcess, Perms.DossierReceive);
        _ = await LoadAsync(id, ct);
        var a = await db.DossierAttachments.FirstOrDefaultAsync(x => x.Id == attId && x.DossierId == id, ct) ?? throw new NotFoundException("Không tìm thấy tệp");
        db.DossierAttachments.Remove(a);
        await db.SaveChangesAsync(ct);
        await storage.DeleteAsync(a.ObjectKey, ct);
    }

    /// <summary>Bước "Khảo sát": tạo nhiệm vụ khảo sát cho app mobile trong đợt khảo sát theo hồ sơ hành chính của năm.</summary>
    public async Task<object> CreateSurveyTaskAsync(Guid id, SurveyTaskBody b, CancellationToken ct = default)
    {
        Require(Perms.DossierProcess);
        var d = await LoadAsync(id, ct);
        if (d.CurrentStep != DossierStep.Survey) throw new BusinessException("STEP_INVALID", "Chỉ tạo nhiệm vụ khảo sát ở bước Khảo sát");
        if (d.SurveyTaskId is not null && await db.FieldTasks.AnyAsync(t => t.Id == d.SurveyTaskId && t.Status != FieldTaskStatus.Completed, ct))
            throw new BusinessException("SURVEY_OPEN", "Hồ sơ đã có nhiệm vụ khảo sát đang thực hiện", 409);
        var user = await db.Users.AsNoTracking().Where(u => u.Id == b.AssigneeUserId && !u.IsLocked && u.UserRoles.Any(ur => ur.Role!.RolePermissions.Any(rp => rp.PermissionCode == Perms.SurveyTaskExecute)))
            .Select(u => new { u.Id, u.FullName }).FirstOrDefaultAsync(ct) ?? throw new BusinessException("USER_NOT_FIELD", "Cán bộ không có quyền thực hiện khảo sát");
        var year = DateTime.UtcNow.AddHours(7).Year;
        var name = $"Khảo sát theo hồ sơ hành chính {year}";
        var camp = await db.Campaigns.FirstOrDefaultAsync(c => c.Type == CampaignType.Survey && c.Name == name && c.CommuneId == d.CommuneId, ct);
        if (camp is null)
        {
            camp = new Campaign { Type = CampaignType.Survey, Name = name, CommuneId = d.CommuneId, StartDate = new DateOnly(year, 1, 1), EndDate = new DateOnly(year, 12, 31), Status = CampaignStatus.Running };
            db.Campaigns.Add(camp);
        }
        var due = b.DueDate ?? DateOnly.FromDateTime(d.Steps.First(s => s.CompletedAt == null).DueAt.AddHours(7));
        var t = new FieldTask { CampaignId = camp.Id, AssigneeUserId = user.Id, QuotaHouses = 1, DueDate = due, Notes = $"Hồ sơ {d.DossierNo}: {EnumLabels.Label(d.RequestType)} – {d.ApplicantAddress ?? d.Content}{(string.IsNullOrWhiteSpace(b.Notes) ? "" : " – " + b.Notes.Trim())}" };
        db.FieldTasks.Add(t);
        if (d.HouseId is { } hid) db.FieldTaskHouses.Add(new FieldTaskHouse { TaskId = t.Id, HouseId = hid, AddedAt = DateTime.UtcNow });
        db.FieldTaskEvents.Add(new FieldTaskEvent { TaskId = t.Id, EventType = "Assigned", Message = $"Tạo từ hồ sơ hành chính {d.DossierNo}, giao cho {user.FullName}", ByUserId = me.UserId, ByUserName = me.FullName, At = DateTime.UtcNow });
        d.SurveyTaskId = t.Id;
        var cur = d.Steps.First(s => s.CompletedAt == null);
        cur.AssigneeUserId = user.Id;
        cur.AssigneeName = user.FullName;
        await db.SaveChangesAsync(ct);
        await notifier.NotifyAsync([user.Id], "Nhiệm vụ khảo sát mới", $"Hồ sơ {d.DossierNo}: hạn {due:dd/MM/yyyy}", $"/tasks/{t.Id}", "task", ct);
        return new { t.Id };
    }

    // ---------------- Phiếu tiếp nhận, giấy chứng nhận, ký số ----------------

    public async Task<byte[]> ReceiptAsync(Guid id, CancellationToken ct = default)
    {
        var d = await LoadAsync(id, ct);
        var s = await settings.GetAsync(ct);
        var receiver = d.Steps.FirstOrDefault(x => x.Step == DossierStep.Receive)?.AssigneeName ?? "";
        var atts = await db.DossierAttachments.AsNoTracking().Where(a => a.DossierId == id).OrderBy(a => a.UploadedAt).Select(a => a.DocType + ": " + a.FileName).ToListAsync(ct);
        var url = $"{PortalBase(s)}/tra-cuu-ket-qua?ma={d.TrackingCode}";
        return DossierPdf.Receipt(new ReceiptData(d.DossierNo, EnumLabels.Label(d.RequestType), EnumLabels.Label(d.Channel), d.ApplicantName, d.ApplicantAddress, d.Content,
            d.ReceivedAt, d.DueDate, d.TrackingCode, receiver, atts, url), s, QrPrint.Png(url, 8));
    }

    public static string PortalBase(AppSettings s) => s.PortalUrl.TrimEnd('/');

    private async Task<byte[]> BuildCertificateAsync(AdminDossier d, string? signedBy, DateTime? signedAt, string? provider, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var h = await db.Houses.AsNoTracking().Include(x => x.Street).Include(x => x.Hamlet).FirstOrDefaultAsync(x => x.Id == d.HouseId, ct)
            ?? throw new BusinessException("DOSSIER_NO_HOUSE", "Hồ sơ chưa liên kết hồ sơ số nhà");
        if (string.IsNullOrWhiteSpace(h.CurrentNumber)) throw new BusinessException("HOUSE_NO_NUMBER", "Nhà chưa có số – không thể in giấy chứng nhận");
        var commune = await db.AdminUnits.AsNoTracking().Where(a => a.Id == h.CommuneId).Select(a => a.Name).FirstOrDefaultAsync(ct) ?? "";
        byte[]? map = null;
        if (h.Location is { } loc)
        {
            var near = await db.Streets.AsNoTracking().Where(x => x.Geometry != null && x.Geometry.IsWithinDistance(loc, 0.004)).Select(x => new { x.Id, x.Geometry }).ToListAsync(ct);
            var neighbours = await db.Houses.AsNoTracking().Where(x => x.Id != h.Id && x.Location != null && x.Location.IsWithinDistance(loc, 0.0018)).Select(x => x.Location!).Take(300).ToListAsync(ct);
            map = DossierPdf.LocationMap(loc.X, loc.Y, near.Where(x => x.Id != h.StreetId).Select(x => x.Geometry!), neighbours, near.FirstOrDefault(x => x.Id == h.StreetId)?.Geometry);
        }
        var qrUrl = $"{PortalBase(s)}/q/{h.QrToken}";
        var street = h.Street?.Name ?? h.RawStreetName ?? "";
        var full = h.NewAddress ?? $"Số {h.CurrentNumber}, {street}, {h.Hamlet?.Name}, {commune}, {s.ProvinceName}";
        return DossierPdf.Certificate(new CertificateData(d.CertificateNo!, d.ApplicantName, h.OwnerName, h.CurrentNumber, street, h.Hamlet?.Name, commune, s.ProvinceName, full, h.OldAddress, h.HouseCode,
            h.Location?.X, h.Location?.Y, qrUrl, d.CompletedAt ?? DateTime.UtcNow, signedBy, signedAt, provider), s, QrPrint.Png(qrUrl, 8), map);
    }

    /// <summary>Generates (or regenerates, dropping any signature) the unsigned certificate.</summary>
    public async Task<object> GenerateCertificateAsync(Guid id, CancellationToken ct = default)
    {
        Require(Perms.DossierProcess, Perms.DossierApprove, Perms.DossierSign);
        var d = await LoadAsync(id, ct);
        if (d.CurrentStep is DossierStep.Receive or DossierStep.Assign or DossierStep.Appraise or DossierStep.Survey || d.Status == DossierStatus.Rejected)
            throw new BusinessException("STEP_INVALID", "Chỉ in giấy chứng nhận khi hồ sơ đã qua bước Duyệt/Cấp số");
        if (d.CurrentStep == DossierStep.ApproveNumber) throw new BusinessException("STEP_INVALID", "Hồ sơ chưa được duyệt cấp số");
        if (d.CertificateNo is null)
        {
            var year = DateTime.UtcNow.AddHours(7).Year;
            await db.Database.ExecuteSqlRawAsync($"CREATE SEQUENCE IF NOT EXISTS certificate_no_{year}", ct);
            d.CertificateNo = (await db.Database.SqlQueryRaw<long>($"SELECT nextval('certificate_no_{year}') AS \"Value\"").SingleAsync(ct)).ToString();
        }
        var pdf = await BuildCertificateAsync(d, null, null, null, ct);
        d.CertificatePdfKey = $"dossiers/{id}/certificate.pdf";
        await storage.PutAsync(d.CertificatePdfKey, new MemoryStream(pdf), "application/pdf", ct);
        d.SignedPdfKey = null; d.SignedAt = null; d.SignedBy = null; d.SignatureProvider = null;
        await db.SaveChangesAsync(ct);
        return new { d.CertificateNo };
    }

    public async Task<byte[]> CertificateAsync(Guid id, bool signed, CancellationToken ct = default)
    {
        var d = await LoadAsync(id, ct);
        var key = signed ? d.SignedPdfKey : d.CertificatePdfKey;
        if (key is null) throw new NotFoundException(signed ? "Giấy chứng nhận chưa được ký số" : "Chưa tạo giấy chứng nhận");
        await using var s = await storage.GetAsync(key, ct);
        using var ms = new MemoryStream();
        await s.CopyToAsync(ms, ct);
        return ms.ToArray();
    }

    /// <summary>(b) / (c): server-side signing. The certificate is re-rendered with the visible signature frame, then signed.</summary>
    public async Task<object> SignAsync(Guid id, string? provider, CancellationToken ct = default)
    {
        Require(Perms.DossierSign);
        var d = await LoadAsync(id, ct);
        if (d.CertificatePdfKey is null) throw new BusinessException("NO_CERTIFICATE", "Tạo giấy chứng nhận trước khi ký");
        var s = await settings.GetAsync(ct);
        var name = provider ?? s.SignatureProvider;
        var signer = signers.FirstOrDefault(x => x.Name == name) ?? throw new BusinessException("SIGN_PROVIDER", $"Không có phương thức ký '{name}'");
        var signerName = string.IsNullOrWhiteSpace(s.CertSignerName) ? me.FullName ?? "" : s.CertSignerName;
        var at = DateTime.UtcNow;
        var label = name == "demo" ? "Ký số giả lập (demo)" : "Ký số từ xa";
        var pdf = await BuildCertificateAsync(d, signerName, at, label, ct);
        var res = await signer.SignAsync(pdf, signerName, $"Ký giấy chứng nhận số nhà {d.CertificateNo}/{s.CertNumberSuffix}", ct);
        await SaveSignedAsync(d, res.SignedPdf, signerName, at, res.Provider, ct);
        return new { d.SignedAt, d.SignedBy, d.SignatureProvider };
    }

    /// <summary>(a) Upload a PDF signed outside (USB token). Rejected when the signature is missing or invalid.</summary>
    public async Task<SignatureVerification> UploadSignedAsync(Guid id, Stream file, CancellationToken ct = default)
    {
        Require(Perms.DossierSign);
        var d = await LoadAsync(id, ct);
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms, ct);
        var bytes = ms.ToArray();
        if (bytes.Length < 5 || !bytes.AsSpan(0, 5).SequenceEqual("%PDF-"u8)) throw new BusinessException("FILE_TYPE", "Tệp không phải PDF");
        var v = PdfSignatureVerifier.Verify(bytes);
        if (!v.HasSignature || !v.IsValid) throw new BusinessException("SIGNATURE_INVALID", v.Message);
        await SaveSignedAsync(d, bytes, v.Signer ?? "USB token", v.SignedAt ?? DateTime.UtcNow, "Tải lên bản đã ký (USB token)", ct);
        return v;
    }

    private async Task SaveSignedAsync(AdminDossier d, byte[] pdf, string signer, DateTime at, string provider, CancellationToken ct)
    {
        d.SignedPdfKey = $"dossiers/{d.Id}/certificate-signed.pdf";
        await storage.PutAsync(d.SignedPdfKey, new MemoryStream(pdf), "application/pdf", ct);
        d.SignedAt = at;
        d.SignedBy = signer;
        d.SignatureProvider = provider;
        db.DossierNotes.Add(new DossierNote { DossierId = d.Id, Content = $"Ký số giấy chứng nhận ({provider}) – người ký {signer}", ByUserId = me.UserId, ByUserName = me.FullName, At = DateTime.UtcNow });
        await db.SaveChangesAsync(ct);
    }

    public async Task<SignatureVerification> VerifyAsync(Guid id, CancellationToken ct = default) => PdfSignatureVerifier.Verify(await CertificateAsync(id, true, ct));

    /// <summary>Officials who can take a step (assign dialog).</summary>
    public async Task<object> HandlersAsync(string perm, CancellationToken ct = default) => await db.Users.AsNoTracking()
        .Where(u => !u.IsLocked && u.UserRoles.Any(ur => ur.Role!.RolePermissions.Any(rp => rp.PermissionCode == perm)))
        .Where(u => me.CommuneId == null || u.AdminUnitId == null || u.AdminUnitId == me.CommuneId || db.AdminUnits.Any(a => a.Id == u.AdminUnitId && a.ParentId == me.CommuneId))
        .OrderBy(u => u.FullName).Select(u => new { u.Id, u.FullName, u.Username }).ToListAsync(ct);
}
