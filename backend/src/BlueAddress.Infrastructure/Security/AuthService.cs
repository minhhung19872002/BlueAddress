using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using BlueAddress.Application.Common;
using BlueAddress.Application.Settings;
using BlueAddress.Domain;
using BlueAddress.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace BlueAddress.Infrastructure.Security;

public class JwtOptions
{
    public string Issuer { get; set; } = "BlueAddress";
    public string Audience { get; set; } = "BlueAddress";
    public string SigningKey { get; set; } = "";
    public int AccessMinutes { get; set; } = 15;
    public int RefreshDays { get; set; } = 7;
}

public record TokenPair(string AccessToken, DateTime AccessExpiresAt, string RefreshToken, DateTime RefreshExpiresAt, bool MustChangePassword);

public static class ClaimNames
{
    public const string Perm = "perm", Level = "lvl", Commune = "commune", Hamlet = "hamlet", Name = "name", Username = "preferred_username";
}

/// <summary>QT-01: login, refresh token rotation + reuse detection, logout, password policy.</summary>
public partial class AuthService(AppDbContext db, JwtOptions opt, ISettingsService settings, ILogger<AuthService> log)
{
    private static readonly PasswordHasher<User> Hasher = new();
    private static readonly string DummyHash = Hasher.HashPassword(null!, "dummy-password-for-timing");
    public const string GenericLoginError = "Tên đăng nhập hoặc mật khẩu không đúng";

    public static string HashPassword(string password) => Hasher.HashPassword(null!, password);
    public static bool VerifyPassword(string hash, string password) =>
        !string.IsNullOrEmpty(hash) && Hasher.VerifyHashedPassword(null!, hash, password) != PasswordVerificationResult.Failed;

    /// <summary>Min 8 chars, upper, lower, digit.</summary>
    public static string? ValidatePolicy(string pw)
    {
        if (pw.Length < 8) return "Mật khẩu phải có tối thiểu 8 ký tự";
        if (!pw.Any(char.IsUpper)) return "Mật khẩu phải có chữ hoa";
        if (!pw.Any(char.IsLower)) return "Mật khẩu phải có chữ thường";
        if (!pw.Any(char.IsDigit)) return "Mật khẩu phải có chữ số";
        return null;
    }

    public async Task<TokenPair> LoginAsync(string username, string password, string? ip, string? device, CancellationToken ct = default)
    {
        db.EnterSystemScope();
        var s = await settings.GetAsync(ct);
        var user = await db.Users.FirstOrDefaultAsync(u => u.Username == username.Trim().ToLower(), ct);
        if (user is null)
        {
            // Same cost path to avoid user enumeration timing.
            VerifyPassword(DummyHash, password);
            await Audit(null, username, ip, device, "LoginFailed", "Đăng nhập thất bại", ct);
            throw new BusinessException("AUTH_INVALID", GenericLoginError, 401);
        }
        if (user.IsLocked) throw new BusinessException("AUTH_LOCKED", "Tài khoản đã bị khóa. Vui lòng liên hệ quản trị viên.", 403);
        if (user.LockoutEnd is { } le && le > DateTime.UtcNow)
            throw new BusinessException("AUTH_LOCKOUT", $"Đăng nhập sai quá nhiều lần. Vui lòng thử lại sau {Math.Ceiling((le - DateTime.UtcNow).TotalMinutes)} phút.", 429);

        if (!VerifyPassword(user.PasswordHash, password))
        {
            user.FailedLoginCount++;
            if (user.FailedLoginCount >= s.MaxFailedLogins)
            {
                user.LockoutEnd = DateTime.UtcNow.AddMinutes(s.LockoutMinutes);
                user.FailedLoginCount = 0;
                await Audit(user.Id, user.Username, ip, device, "Lockout", $"Khóa tạm {s.LockoutMinutes} phút do đăng nhập sai {s.MaxFailedLogins} lần", ct);
            }
            await db.SaveChangesAsync(ct);
            await Audit(user.Id, user.Username, ip, device, "LoginFailed", "Sai mật khẩu", ct);
            throw new BusinessException("AUTH_INVALID", GenericLoginError, 401);
        }

        user.FailedLoginCount = 0; user.LockoutEnd = null; user.LastLoginAt = DateTime.UtcNow;
        var pair = await IssueAsync(user, Guid.CreateVersion7(), ip, device, ct);
        await Audit(user.Id, user.Username, ip, device, "Login", "Đăng nhập thành công", ct);
        return pair;
    }

    public async Task<TokenPair> RefreshAsync(string refreshToken, string? ip, string? device, CancellationToken ct = default)
    {
        db.EnterSystemScope();
        var hash = Sha256(refreshToken);
        var token = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct)
                    ?? throw new BusinessException("AUTH_REFRESH_INVALID", "Phiên đăng nhập không hợp lệ", 401);
        if (token.RevokedAt is not null)
        {
            if (token.ReplacedByTokenId is not null)
            {
                // Reuse detection: a rotated token was presented again → revoke the whole family.
                var family = await db.RefreshTokens.Where(t => t.FamilyId == token.FamilyId && t.RevokedAt == null).ToListAsync(ct);
                foreach (var f in family) { f.RevokedAt = DateTime.UtcNow; f.RevokedReason = "Reuse detected"; }
                await db.SaveChangesAsync(ct);
                log.LogWarning("Refresh token reuse detected for user {UserId}, family {FamilyId}", token.UserId, token.FamilyId);
                await Audit(token.UserId, null, ip, device, "SecurityAlert", "Phát hiện tái sử dụng refresh token — đã thu hồi toàn bộ phiên của chuỗi", ct);
            }
            throw new BusinessException("AUTH_REFRESH_REVOKED", "Phiên đăng nhập đã bị thu hồi", 401);
        }
        if (token.ExpiresAt <= DateTime.UtcNow) throw new BusinessException("AUTH_REFRESH_EXPIRED", "Phiên đăng nhập đã hết hạn", 401);

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == token.UserId, ct);
        if (user is null || user.IsLocked) throw new BusinessException("AUTH_REFRESH_INVALID", "Phiên đăng nhập không hợp lệ", 401);

        var pair = await IssueAsync(user, token.FamilyId, ip, device ?? token.DeviceInfo, ct, rotateFrom: token);
        return pair;
    }

    public async Task LogoutAsync(string? refreshToken, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(refreshToken)) return;
        db.EnterSystemScope();
        var hash = Sha256(refreshToken);
        var t = await db.RefreshTokens.FirstOrDefaultAsync(x => x.TokenHash == hash, ct);
        if (t is null || t.RevokedAt is not null) return;
        t.RevokedAt = DateTime.UtcNow; t.RevokedReason = "Logout";
        await db.SaveChangesAsync(ct);
    }

    public async Task<int> LogoutAllAsync(Guid userId, CancellationToken ct = default)
    {
        var list = await db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAt == null).ToListAsync(ct);
        foreach (var t in list) { t.RevokedAt = DateTime.UtcNow; t.RevokedReason = "Logout all"; }
        await db.SaveChangesAsync(ct);
        return list.Count;
    }

    public async Task ChangePasswordAsync(Guid userId, string oldPw, string newPw, CancellationToken ct = default)
    {
        var u = await db.Users.FirstAsync(x => x.Id == userId, ct);
        if (!VerifyPassword(u.PasswordHash, oldPw)) throw new BusinessException("AUTH_OLD_PASSWORD", "Mật khẩu hiện tại không đúng");
        SetPassword(u, newPw);
        u.MustChangePassword = false;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Applies policy + "not one of last 3 passwords".</summary>
    public static void SetPassword(User u, string newPw, bool skipHistory = false)
    {
        var err = ValidatePolicy(newPw);
        if (err is not null) throw new BusinessException("AUTH_PASSWORD_POLICY", err);
        if (!skipHistory && (VerifyPassword(u.PasswordHash, newPw) || u.PasswordHistory.Any(h => VerifyPassword(h, newPw))))
            throw new BusinessException("AUTH_PASSWORD_REUSED", "Mật khẩu mới không được trùng 3 mật khẩu gần nhất");
        if (!string.IsNullOrEmpty(u.PasswordHash)) u.PasswordHistory = [u.PasswordHash, .. u.PasswordHistory.Take(2)];
        u.PasswordHash = HashPassword(newPw);
    }

    private async Task<TokenPair> IssueAsync(User user, Guid familyId, string? ip, string? device, CancellationToken ct, RefreshToken? rotateFrom = null)
    {
        var (level, commune, hamlet) = await ResolveScopeAsync(user, ct);
        var perms = await db.UserRoles.Where(ur => ur.UserId == user.Id)
            .SelectMany(ur => ur.Role!.RolePermissions.Select(rp => rp.PermissionCode)).Distinct().ToListAsync(ct);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(ClaimNames.Username, user.Username),
            new(ClaimNames.Name, user.FullName),
            new(ClaimNames.Level, level.ToString()),
        };
        if (commune is not null) claims.Add(new(ClaimNames.Commune, commune.Value.ToString()));
        if (hamlet is not null) claims.Add(new(ClaimNames.Hamlet, hamlet.Value.ToString()));
        claims.AddRange(perms.Select(p => new Claim(ClaimNames.Perm, p)));

        var now = DateTime.UtcNow;
        var accessExp = now.AddMinutes(opt.AccessMinutes);
        var handler = new JsonWebTokenHandler();
        var access = handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = opt.Issuer, Audience = opt.Audience, Expires = accessExp, IssuedAt = now, NotBefore = now,
            Subject = new ClaimsIdentity(claims),
            SigningCredentials = new SigningCredentials(SigningKey(opt), SecurityAlgorithms.HmacSha256),
        });

        var raw = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var rt = new RefreshToken
        {
            UserId = user.Id, TokenHash = Sha256(raw), FamilyId = familyId, CreatedAt = now, ExpiresAt = now.AddDays(opt.RefreshDays),
            CreatedByIp = ip, DeviceInfo = device is { Length: > 200 } ? device[..200] : device,
        };
        db.RefreshTokens.Add(rt);
        if (rotateFrom is not null)
        {
            rotateFrom.RevokedAt = now; rotateFrom.RevokedReason = "Rotated"; rotateFrom.ReplacedByTokenId = rt.Id;
        }
        await db.SaveChangesAsync(ct);
        return new TokenPair(access, accessExp, raw, rt.ExpiresAt, user.MustChangePassword);
    }

    public async Task<(AccountLevel level, Guid? commune, Guid? hamlet)> ResolveScopeAsync(User user, CancellationToken ct)
    {
        if (user.AccountLevel == AccountLevel.System) return (AccountLevel.System, null, null);
        if (user.AdminUnitId is null) return (user.AccountLevel, null, null);
        var unit = await db.AdminUnits.AsNoTracking().FirstOrDefaultAsync(a => a.Id == user.AdminUnitId, ct);
        if (unit is null) return (user.AccountLevel, null, null);
        return user.AccountLevel == AccountLevel.Hamlet
            ? (AccountLevel.Hamlet, unit.Level == AdminLevel.Hamlet ? unit.ParentId : null, unit.Level == AdminLevel.Hamlet ? unit.Id : null)
            : (AccountLevel.Commune, unit.Level == AdminLevel.Commune ? unit.Id : unit.ParentId, null);
    }

    private async Task Audit(Guid? uid, string? username, string? ip, string? ua, string action, string summary, CancellationToken ct)
    {
        db.AuditLogs.Add(new AuditLog { At = DateTime.UtcNow, UserId = uid, Username = username, Ip = ip, UserAgent = ua is { Length: > 300 } ? ua[..300] : ua,
            EntityType = "User", EntityId = uid?.ToString(), Action = action, Summary = summary });
        await db.SaveChangesAsync(ct);
    }

    public static SymmetricSecurityKey SigningKey(JwtOptions o) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes(string.IsNullOrWhiteSpace(o.SigningKey) ? "dev-only-signing-key-change-me" : o.SigningKey)));

    public static string Sha256(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
}
