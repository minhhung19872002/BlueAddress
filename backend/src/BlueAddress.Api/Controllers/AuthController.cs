using BlueAddress.Api.Infrastructure;
using BlueAddress.Application.Common;
using BlueAddress.Domain;
using BlueAddress.Infrastructure.Persistence;
using BlueAddress.Infrastructure.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace BlueAddress.Api.Controllers;

public record LoginRequest(string Username, string Password, string? Device);
public record RefreshRequest(string? RefreshToken, string? Device);
public record LoginResponse(string AccessToken, DateTime AccessExpiresAt, string? RefreshToken, DateTime RefreshExpiresAt, bool MustChangePassword);
public record ChangePasswordRequest(string OldPassword, string NewPassword);

/// <summary>QT-01 Đăng nhập, xác thực. Web: refresh token in HttpOnly cookie. Mobile (client=mobile): refresh token in body.</summary>
[ApiController, Route("api/v1/auth")]
public class AuthController(AuthService auth, ICurrentUser me, IWebHostEnvironment env) : ControllerBase
{
    public const string Cookie = "ba_rt";

    /// <summary>Đăng nhập bằng tên đăng nhập và mật khẩu.</summary>
    [HttpPost("login"), AllowAnonymous, EnableRateLimiting("login")]
    public async Task<LoginResponse> Login(LoginRequest req, [FromQuery] string? client, CancellationToken ct)
    {
        var pair = await auth.LoginAsync(req.Username ?? "", req.Password ?? "", me.Ip, req.Device ?? Request.Headers.UserAgent, ct);
        return Respond(pair, client);
    }

    /// <summary>Cấp lại access token bằng refresh token (rotation, phát hiện tái sử dụng).</summary>
    [HttpPost("refresh"), AllowAnonymous, EnableRateLimiting("login")]
    public async Task<LoginResponse> Refresh([FromBody] RefreshRequest? req, [FromQuery] string? client, CancellationToken ct)
    {
        var token = req?.RefreshToken;
        if (string.IsNullOrEmpty(token))
        {
            // Cookie-based refresh requires a custom header (CSRF defence in addition to SameSite=Strict).
            if (!Request.Headers.ContainsKey("X-BA-Client")) throw new BusinessException("CSRF", "Yêu cầu không hợp lệ", 403);
            token = Request.Cookies[Cookie];
        }
        if (string.IsNullOrEmpty(token)) throw new BusinessException("AUTH_REFRESH_INVALID", "Phiên đăng nhập không hợp lệ", 401);
        var pair = await auth.RefreshAsync(token, me.Ip, req?.Device ?? Request.Headers.UserAgent, ct);
        return Respond(pair, client ?? (req?.RefreshToken is null ? null : "mobile"));
    }

    /// <summary>Đăng xuất: thu hồi refresh token trên máy chủ.</summary>
    [HttpPost("logout"), AllowAnonymous]
    public async Task<IActionResult> Logout([FromBody] RefreshRequest? req, CancellationToken ct)
    {
        await auth.LogoutAsync(req?.RefreshToken ?? Request.Cookies[Cookie], ct);
        Response.Cookies.Delete(Cookie, CookieOpts(DateTime.UnixEpoch));
        return NoContent();
    }

    /// <summary>Đăng xuất khỏi tất cả thiết bị.</summary>
    [HttpPost("logout-all"), Authorize]
    public async Task<object> LogoutAll(CancellationToken ct)
    {
        var n = await auth.LogoutAllAsync(me.RequireUserId(), ct);
        Response.Cookies.Delete(Cookie, CookieOpts(DateTime.UnixEpoch));
        return new { revoked = n };
    }

    /// <summary>Đổi mật khẩu (nhập mật khẩu cũ).</summary>
    [HttpPost("change-password"), Authorize]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest req, CancellationToken ct)
    {
        await auth.ChangePasswordAsync(me.RequireUserId(), req.OldPassword, req.NewPassword, ct);
        return NoContent();
    }

    private LoginResponse Respond(TokenPair pair, string? client)
    {
        if (client == "mobile")
            return new LoginResponse(pair.AccessToken, pair.AccessExpiresAt, pair.RefreshToken, pair.RefreshExpiresAt, pair.MustChangePassword);
        Response.Cookies.Append(Cookie, pair.RefreshToken, CookieOpts(pair.RefreshExpiresAt));
        return new LoginResponse(pair.AccessToken, pair.AccessExpiresAt, null, pair.RefreshExpiresAt, pair.MustChangePassword);
    }

    private CookieOptions CookieOpts(DateTime exp) => new()
    {
        HttpOnly = true,
        Secure = !env.IsDevelopment() || Request.IsHttps,
        SameSite = SameSiteMode.Strict,
        Path = "/api/v1/auth",
        Expires = exp,
    };
}

public record ProfileUpdate(string FullName, string? Email, string? Phone, string? AvatarUrl);

/// <summary>QT-02 Tài khoản cá nhân.</summary>
[ApiController, Route("api/v1/me"), Authorize]
public class MeController(AppDbContext db, ICurrentUser me, AuthService auth) : ControllerBase
{
    /// <summary>Thông tin tài khoản, vai trò, quyền và phạm vi dữ liệu.</summary>
    [HttpGet]
    public async Task<object> Get(CancellationToken ct)
    {
        var id = me.RequireUserId();
        var u = await db.Users.AsNoTracking().Include(x => x.Department).Include(x => x.AdminUnit)
            .Include(x => x.UserRoles).ThenInclude(r => r.Role).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        var (level, commune, hamlet) = await auth.ResolveScopeAsync(u, ct);
        var scopeNames = await db.AdminUnits.AsNoTracking().Where(a => a.Id == commune || a.Id == hamlet).Select(a => a.Name).ToListAsync(ct);
        return new
        {
            u.Id, u.Username, u.FullName, u.Email, u.Phone, u.AvatarUrl, u.MustChangePassword, u.LastLoginAt,
            AccountLevel = u.AccountLevel.ToString(), AccountLevelLabel = EnumLabels.Label(u.AccountLevel),
            Department = u.Department?.Name, AdminUnit = u.AdminUnit?.Name,
            Roles = u.UserRoles.Select(r => r.Role!.Name), Permissions = me.Permissions.OrderBy(x => x),
            Scope = new { Level = level.ToString(), CommuneId = commune, HamletId = hamlet, Description = level == AccountLevel.System ? "Toàn hệ thống" : string.Join(" / ", scopeNames) },
        };
    }

    [HttpPut]
    public async Task<IActionResult> Update(ProfileUpdate req, CancellationToken ct)
    {
        var id = me.RequireUserId();
        var u = await db.Users.FirstAsync(x => x.Id == id, ct);
        if (string.IsNullOrWhiteSpace(req.FullName)) throw new BusinessException("VALIDATION", "Họ tên là bắt buộc");
        u.FullName = req.FullName.Trim(); u.Email = req.Email; u.Phone = req.Phone; u.AvatarUrl = req.AvatarUrl;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>Danh sách phiên đang đăng nhập.</summary>
    [HttpGet("sessions")]
    public async Task<object> Sessions(CancellationToken ct)
    {
        var id = me.RequireUserId();
        var now = DateTime.UtcNow;
        return await db.RefreshTokens.AsNoTracking().Where(t => t.UserId == id && t.RevokedAt == null && t.ExpiresAt > now)
            .OrderByDescending(t => t.CreatedAt).Select(t => new { t.Id, t.CreatedAt, t.ExpiresAt, t.CreatedByIp, t.DeviceInfo }).ToListAsync(ct);
    }

    [HttpDelete("sessions/{sid:guid}")]
    public async Task<IActionResult> Revoke(Guid sid, CancellationToken ct)
    {
        var id = me.RequireUserId();
        var t = await db.RefreshTokens.FirstOrDefaultAsync(x => x.Id == sid && x.UserId == id, ct) ?? throw new NotFoundException();
        t.RevokedAt = DateTime.UtcNow; t.RevokedReason = "Revoked by user";
        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}
