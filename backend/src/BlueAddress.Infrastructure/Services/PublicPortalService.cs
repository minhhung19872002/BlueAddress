using System.Collections.Concurrent;
using System.Security.Cryptography;
using BlueAddress.Application.Common;
using BlueAddress.Application.Numbering;
using BlueAddress.Application.Settings;
using BlueAddress.Domain;
using BlueAddress.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace BlueAddress.Infrastructure.Services;

/// <summary>
/// CK-01 DTO riêng cho cổng công khai. CHỈ gồm số nhà, tuyến, khu phố, xã/phường, tỉnh, vị trí.
/// Tuyệt đối không có họ tên, CCCD, SĐT, ghi chú nội bộ, lịch sử (test tự động <c>PublicTests</c> kiểm tra).
/// </summary>
public record PublicHouse(string Token, string? Number, string? Street, string? Hamlet, string Commune, string Province, string Address, double? Lng, double? Lat);

public record CaptchaChallenge(string Token, string Question);

public class FeedbackForm
{
    public FeedbackType Type { get; set; }
    public string Content { get; set; } = "";
    public string? ContactPhone { get; set; }
    public string? ContactEmail { get; set; }
    public string? QrToken { get; set; }
    public string? AddressText { get; set; }
    public double? Lng { get; set; }
    public double? Lat { get; set; }
    public string CaptchaToken { get; set; } = "";
    public string CaptchaAnswer { get; set; } = "";
    /// <summary>Honeypot field: must stay empty (bots fill every input).</summary>
    public string? Website { get; set; }
}

public record TrackStep(string Step, DateTime StartedAt, DateTime? CompletedAt);
public record TrackResult(string Kind, string Code, string Title, string Status, string StatusLabel, DateTime CreatedAt, DateTime? DueDate, DateTime? CompletedAt,
    string? Result, string? CurrentStep, List<TrackStep>? Steps);

/// <summary>Cổng tra cứu công khai: không đăng nhập, luôn chạy ở phạm vi hệ thống và tự giới hạn trường trả về.</summary>
public class PublicPortalService(AppDbContext db, ISettingsService settings, IPiiProtector pii, IFileStorage storage, INotifier notifier)
{
    private static readonly ConcurrentDictionary<string, DateTime> UsedCaptcha = new();

    private async Task<PublicHouse?> ProjectAsync(IQueryable<House> q, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var rows = await q.Select(h => new
        {
            h.QrToken, h.CurrentNumber, Street = h.Street != null ? h.Street.Name : null, Hamlet = h.Hamlet != null ? h.Hamlet.Name : null,
            Commune = db.AdminUnits.Where(a => a.Id == h.CommuneId).Select(a => a.Name).FirstOrDefault(), h.NewAddress,
            Lng = h.Location != null ? h.Location.X : (double?)null, Lat = h.Location != null ? h.Location.Y : (double?)null,
        }).Take(1).ToListAsync(ct);
        var r = rows.FirstOrDefault();
        return r is null ? null : Map(r.QrToken, r.CurrentNumber, r.Street, r.Hamlet, r.Commune, r.NewAddress, r.Lng, r.Lat, s);
    }

    private static PublicHouse Map(string token, string? number, string? street, string? hamlet, string? commune, string? newAddress, double? lng, double? lat, AppSettings s)
    {
        var addr = newAddress ?? string.Join(", ", new[] { number is null ? null : "Số " + number, street, hamlet, commune, s.ProvinceName }.Where(x => !string.IsNullOrWhiteSpace(x)));
        return new PublicHouse(token, number, street, hamlet, commune ?? "", s.ProvinceName, addr, lng is null ? null : Math.Round(lng.Value, 6), lat is null ? null : Math.Round(lat.Value, 6));
    }

    /// <summary>Only approved / numbered records are published.</summary>
    private IQueryable<House> Published() => db.Houses.AsNoTracking().Where(h => h.NumberStatus == NumberStatus.HasNumber && h.CurrentNumber != null);

    public async Task<PublicHouse> ByQrAsync(string token, CancellationToken ct = default)
    {
        db.EnterSystemScope();
        if (string.IsNullOrWhiteSpace(token) || token.Length > 64) throw new NotFoundException("Không tìm thấy địa chỉ");
        return await ProjectAsync(Published().Where(h => h.QrToken == token), ct) ?? throw new NotFoundException("Không tìm thấy địa chỉ hoặc địa chỉ chưa được công bố");
    }

    /// <summary>"15A Hùng Vương" → số nhà + tên đường (không dấu). Chỉ trả trường công khai.</summary>
    public async Task<List<PublicHouse>> SearchAsync(string q, CancellationToken ct = default)
    {
        db.EnterSystemScope();
        q = (q ?? "").Trim();
        if (q.Length < 2) return [];
        if (q.Length > 100) q = q[..100];
        var s = await settings.GetAsync(ct);
        var parts = q.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        var hasNum = HouseNumber.TryParse(parts[0], out var hn);
        var num = hasNum ? hn.ToString() : null;
        var streetKey = "%" + VnText.StreetKey(hasNum ? (parts.Length > 1 ? parts[1] : "") : q) + "%";
        var x = Published();
        if (num is not null) x = x.Where(h => h.CurrentNumber == num);
        if (!hasNum || parts.Length > 1) x = x.Where(h => h.Street != null && EF.Functions.ILike(EF.Functions.Unaccent(h.Street.Name.ToLower()), streetKey));
        var rows = await x.OrderBy(h => h.Street!.Name).ThenBy(h => h.MainNumber).ThenBy(h => h.SubSuffix).Take(20).Select(h => new
        {
            h.QrToken, h.CurrentNumber, Street = h.Street != null ? h.Street.Name : null, Hamlet = h.Hamlet != null ? h.Hamlet.Name : null,
            Commune = db.AdminUnits.Where(a => a.Id == h.CommuneId).Select(a => a.Name).FirstOrDefault(), h.NewAddress,
            Lng = h.Location != null ? h.Location.X : (double?)null, Lat = h.Location != null ? h.Location.Y : (double?)null,
        }).ToListAsync(ct);
        return rows.Select(r => Map(r.QrToken, r.CurrentNumber, r.Street, r.Hamlet, r.Commune, r.NewAddress, r.Lng, r.Lat, s)).ToList();
    }

    // ---------------- CAPTCHA (stateless HMAC token, single use) ----------------

    public CaptchaChallenge NewCaptcha()
    {
        var a = RandomNumberGenerator.GetInt32(2, 10);
        var b = RandomNumberGenerator.GetInt32(1, 10);
        var plus = RandomNumberGenerator.GetInt32(2) == 0 || a <= b;
        var answer = plus ? a + b : a - b;
        var exp = DateTimeOffset.UtcNow.AddMinutes(10).ToUnixTimeSeconds();
        var nonce = DossierService.NewCode(10);
        var payload = $"{exp}.{nonce}";
        return new CaptchaChallenge($"{payload}.{Sign(payload, answer)}", $"{a} {(plus ? "+" : "−")} {b} = ?");
    }

    private string Sign(string payload, int answer) => pii.Hash($"captcha|{payload}|{answer}")!;

    public void CheckCaptcha(string token, string answer)
    {
        var parts = (token ?? "").Split('.');
        if (parts.Length != 3 || !long.TryParse(parts[0], out var exp) || !int.TryParse((answer ?? "").Trim(), out var ans))
            throw new BusinessException("CAPTCHA_INVALID", "Mã kiểm tra không đúng");
        if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() > exp) throw new BusinessException("CAPTCHA_EXPIRED", "Mã kiểm tra đã hết hạn, vui lòng làm mới");
        var payload = $"{parts[0]}.{parts[1]}";
        if (!CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(Sign(payload, ans)), System.Text.Encoding.ASCII.GetBytes(parts[2])))
            throw new BusinessException("CAPTCHA_INVALID", "Kết quả phép tính chưa đúng");
        foreach (var kv in UsedCaptcha.Where(kv => kv.Value < DateTime.UtcNow).ToList()) UsedCaptcha.TryRemove(kv.Key, out _);
        if (!UsedCaptcha.TryAdd(parts[1], DateTimeOffset.FromUnixTimeSeconds(exp).UtcDateTime)) throw new BusinessException("CAPTCHA_USED", "Mã kiểm tra đã được dùng, vui lòng làm mới");
    }

    // ---------------- Phản ánh / đề nghị (chấm điểm III.15) ----------------

    public async Task<object> SubmitFeedbackAsync(FeedbackForm f, Stream? photo, CancellationToken ct = default)
    {
        db.EnterSystemScope();
        if (!string.IsNullOrEmpty(f.Website)) throw new BusinessException("CAPTCHA_INVALID", "Yêu cầu không hợp lệ");
        CheckCaptcha(f.CaptchaToken, f.CaptchaAnswer);
        var content = (f.Content ?? "").Trim();
        if (content.Length < 10) throw new BusinessException("VALIDATION", "Nội dung tối thiểu 10 ký tự");
        if (content.Length > 2000) throw new BusinessException("VALIDATION", "Nội dung tối đa 2000 ký tự");
        var phone = new string((f.ContactPhone ?? "").Where(char.IsDigit).ToArray());
        if (phone.Length > 0 && (phone.Length < 9 || phone.Length > 11)) throw new BusinessException("VALIDATION", "Số điện thoại không hợp lệ");
        var email = string.IsNullOrWhiteSpace(f.ContactEmail) ? null : f.ContactEmail.Trim();
        if (email is not null && (email.Length > 120 || !System.Net.Mail.MailAddress.TryCreate(email, out _))) throw new BusinessException("VALIDATION", "Email không hợp lệ");

        var house = string.IsNullOrWhiteSpace(f.QrToken) ? null
            : await db.Houses.AsNoTracking().Where(h => h.QrToken == f.QrToken).Select(h => new { h.Id, h.CommuneId }).FirstOrDefaultAsync(ct);
        var commune = house?.CommuneId ?? await db.AdminUnits.Where(a => a.Level == AdminLevel.Commune).OrderBy(a => a.SortOrder).Select(a => (Guid?)a.Id).FirstOrDefaultAsync(ct);
        var fb = new CitizenFeedback
        {
            HouseId = house?.Id, CommuneId = commune, QrToken = house is null ? null : f.QrToken, Type = f.Type, Content = content,
            ContactPhoneEnc = phone.Length > 0 ? pii.Encrypt(phone) : null, ContactEmail = email, AddressText = f.AddressText?.Trim() is { Length: > 0 } a ? a[..Math.Min(300, a.Length)] : null,
            Location = f.Lng is { } lng && f.Lat is { } lat && Math.Abs(lng) <= 180 && Math.Abs(lat) <= 90 ? new Point(lng, lat) { SRID = 4326 } : null,
            TrackingCode = "PA" + DossierService.NewCode(8),
        };
        if (photo is not null)
        {
            using var ms = new MemoryStream();
            await photo.CopyToAsync(ms, ct);
            if (ms.Length > 10 * 1024 * 1024) throw new BusinessException("FILE_TOO_LARGE", "Ảnh tối đa 10 MB");
            // Re-encode: drops EXIF (GPS / device data) and anything that is not a real image.
            var (jpg, _, _) = PhotoService.Resize(ms.ToArray(), 1600, 82);
            fb.PhotoKey = $"feedback/{fb.Id}.jpg";
            await storage.PutAsync(fb.PhotoKey, new MemoryStream(jpg), "image/jpeg", ct);
        }
        db.CitizenFeedback.Add(fb);
        await db.SaveChangesAsync(ct);
        var handlers = await db.Users.AsNoTracking().Where(u => !u.IsLocked && u.UserRoles.Any(ur => ur.Role!.RolePermissions.Any(rp => rp.PermissionCode == Perms.FeedbackHandle)))
            .Where(u => commune == null || u.AdminUnitId == null || u.AdminUnitId == commune || db.AdminUnits.Any(x => x.Id == u.AdminUnitId && x.ParentId == commune))
            .Select(u => u.Id).ToListAsync(ct);
        await notifier.NotifyAsync(handlers, $"Phản ánh mới: {EnumLabels.Label(f.Type)}", content.Length > 120 ? content[..120] + "…" : content, $"/feedback/{fb.Id}", "feedback", ct);
        return new { fb.TrackingCode };
    }

    /// <summary>Tra cứu kết quả theo mã: phản ánh (PA…) hoặc hồ sơ hành chính. Không trả thông tin cá nhân hay tên cán bộ.</summary>
    public async Task<TrackResult> TrackAsync(string code, CancellationToken ct = default)
    {
        db.EnterSystemScope();
        code = (code ?? "").Trim().ToUpperInvariant();
        if (code.Length is < 6 or > 20) throw new NotFoundException("Không tìm thấy mã tra cứu");
        var fb = await db.CitizenFeedback.AsNoTracking().FirstOrDefaultAsync(f => f.TrackingCode == code, ct);
        if (fb is not null)
            return new TrackResult("feedback", fb.TrackingCode, EnumLabels.Label(fb.Type), fb.Status.ToString(), EnumLabels.Label(fb.Status), fb.CreatedAt, null, fb.RespondedAt,
                fb.Response, null, null);
        var d = await db.AdminDossiers.AsNoTracking().Include(x => x.Steps).FirstOrDefaultAsync(x => x.TrackingCode == code || x.DossierNo == code, ct)
            ?? throw new NotFoundException("Không tìm thấy mã tra cứu");
        return new TrackResult("dossier", d.DossierNo, EnumLabels.Label(d.RequestType), d.Status.ToString(), EnumLabels.Label(d.Status), d.ReceivedAt, d.DueDate, d.CompletedAt,
            d.Status == DossierStatus.Rejected ? "Không giải quyết: " + d.RejectReason : d.Result, EnumLabels.Label(d.CurrentStep),
            d.Steps.OrderBy(s => s.StartedAt).Select(s => new TrackStep(EnumLabels.Label(s.Step), s.StartedAt, s.CompletedAt)).ToList());
    }
}

public record FeedbackQuery(FeedbackStatus? Status, FeedbackType? Type, string? Search, int Page = 1, int PageSize = 20);
public record FeedbackHandleBody(FeedbackStatus Status, string? Response, Guid? HouseId);

/// <summary>Xử lý phản ánh của người dân (quyền feedback.handle); kết quả gửi qua INotificationChannel và hiện trên trang tra cứu.</summary>
public class FeedbackService(AppDbContext db, ICurrentUser me, IPiiProtector pii, IFileStorage storage, INotificationChannel channel)
{
    private IQueryable<CitizenFeedback> Scoped() => db.CitizenFeedback.AsNoTracking()
        .Where(f => me.CommuneId == null || f.CommuneId == null || f.CommuneId == me.CommuneId);

    public async Task<object> ListAsync(FeedbackQuery q, CancellationToken ct = default)
    {
        var x = Scoped();
        if (q.Status is { } s) x = x.Where(f => f.Status == s);
        if (q.Type is { } t) x = x.Where(f => f.Type == t);
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var like = "%" + q.Search.Trim() + "%";
            x = x.Where(f => EF.Functions.ILike(f.Content, like) || EF.Functions.ILike(f.TrackingCode, like) || (f.AddressText != null && EF.Functions.ILike(f.AddressText, like)));
        }
        var total = await x.CountAsync(ct);
        var items = await x.OrderBy(f => f.Status == FeedbackStatus.New ? 0 : f.Status == FeedbackStatus.Processing ? 1 : 2).ThenByDescending(f => f.CreatedAt)
            .Skip((Math.Max(1, q.Page) - 1) * q.PageSize).Take(Math.Clamp(q.PageSize, 1, 200))
            .Select(f => new
            {
                f.Id, f.TrackingCode, f.Type, f.Status, f.Content, f.AddressText, f.CreatedAt, f.RespondedAt, HasPhoto = f.PhotoKey != null, f.HouseId,
                HouseNumber = db.Houses.Where(h => h.Id == f.HouseId).Select(h => h.CurrentNumber).FirstOrDefault(),
                HouseStreet = db.Houses.Where(h => h.Id == f.HouseId).Select(h => h.Street!.Name).FirstOrDefault(),
            }).ToListAsync(ct);
        var counts = await Scoped().GroupBy(f => f.Status).Select(g => new { Status = g.Key, N = g.Count() }).ToListAsync(ct);
        return new { items, total, counts = counts.ToDictionary(c => c.Status.ToString(), c => c.N) };
    }

    public async Task<object> GetAsync(Guid id, CancellationToken ct = default)
    {
        var f = await Scoped().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Không tìm thấy phản ánh");
        var house = f.HouseId is { } hid ? await db.Houses.AsNoTracking().Where(h => h.Id == hid).Select(h => new { h.Id, h.HouseCode, h.CurrentNumber, Street = h.Street!.Name, h.NewAddress }).FirstOrDefaultAsync(ct) : null;
        return new
        {
            f.Id, f.TrackingCode, f.Type, f.Status, f.Content, f.AddressText, f.CreatedAt, f.Response, f.RespondedAt, f.ContactEmail,
            ContactPhone = VnText.MaskPhone(pii.Decrypt(f.ContactPhoneEnc)), HasPhoto = f.PhotoKey != null,
            Lng = f.Location?.X, Lat = f.Location?.Y, House = house,
            HandledBy = await db.Users.IgnoreQueryFilters().Where(u => u.Id == f.HandledBy).Select(u => u.FullName).FirstOrDefaultAsync(ct),
            Dossier = await db.AdminDossiers.AsNoTracking().Where(d => d.Content != null && d.Content.Contains(f.TrackingCode)).Select(d => new { d.Id, d.DossierNo }).FirstOrDefaultAsync(ct),
        };
    }

    public async Task<Stream> PhotoAsync(Guid id, CancellationToken ct = default)
    {
        var key = await Scoped().Where(f => f.Id == id).Select(f => f.PhotoKey).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Không có ảnh");
        return await storage.GetAsync(key, ct);
    }

    public async Task<object> HandleAsync(Guid id, FeedbackHandleBody b, CancellationToken ct = default)
    {
        var f = await db.CitizenFeedback.FirstOrDefaultAsync(x => x.Id == id && (me.CommuneId == null || x.CommuneId == null || x.CommuneId == me.CommuneId), ct)
            ?? throw new NotFoundException("Không tìm thấy phản ánh");
        if (b.Status is FeedbackStatus.Resolved or FeedbackStatus.Rejected && string.IsNullOrWhiteSpace(b.Response))
            throw new BusinessException("VALIDATION", "Nhập nội dung trả lời người dân");
        f.Status = b.Status;
        f.Response = b.Response?.Trim() ?? f.Response;
        f.HandledBy = me.UserId;
        if (b.HouseId is { } hid) f.HouseId = hid;
        if (b.Status is FeedbackStatus.Resolved or FeedbackStatus.Rejected) f.RespondedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        if (b.Status is FeedbackStatus.Resolved or FeedbackStatus.Rejected)
        {
            var msg = $"Phản ánh {f.TrackingCode}: {EnumLabels.Label(f.Status)}. {f.Response}";
            if (pii.Decrypt(f.ContactPhoneEnc) is { Length: > 0 } phone) await channel.SendAsync(phone, "Kết quả xử lý phản ánh", msg, ct);
            if (f.ContactEmail is { Length: > 0 } email) await channel.SendAsync(email, "Kết quả xử lý phản ánh", msg, ct);
        }
        return new { f.Status };
    }
}
