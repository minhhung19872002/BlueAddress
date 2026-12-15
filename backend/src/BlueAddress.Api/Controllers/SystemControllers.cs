using System.Text.Json.Nodes;
using BlueAddress.Api.Infrastructure;
using BlueAddress.Application.Common;
using BlueAddress.Application.Settings;
using BlueAddress.Domain;
using BlueAddress.Infrastructure.Export;
using BlueAddress.Infrastructure.Persistence;
using BlueAddress.Infrastructure.Security;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BlueAddress.Api.Controllers;

public record UserUpsert(string Username, string FullName, string? Email, string? Phone, Guid? DepartmentId, AccountLevel AccountLevel,
    Guid? AdminUnitId, List<Guid> RoleIds, string? Password);
public record UserRow(string Username, string FullName, string? Email, string? Phone, AccountLevel AccountLevel, string? Unit, string? Dep, bool IsLocked, List<string> Roles);
public record LockRequest(bool Locked, string? Reason);
public record ResetPasswordRequest(string NewPassword);

/// <summary>QT-03 Quản lý người dùng.</summary>
[ApiController, Route("api/v1/users")]
public class UsersController(AppDbContext db, ICurrentUser me) : ControllerBase
{
    public class UserQuery : PageQuery
    {
        public AccountLevel? Level { get; set; }
        public Guid? AdminUnitId { get; set; }
        public Guid? DepartmentId { get; set; }
        public Guid? RoleId { get; set; }
        public bool? Locked { get; set; }
    }

    private IQueryable<User> Filter(UserQuery q)
    {
        var s = db.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q.Q)) { var k = q.Q.Trim().ToLower(); s = s.Where(u => u.Username.Contains(k) || u.FullName.ToLower().Contains(k) || (u.Email ?? "").ToLower().Contains(k)); }
        if (q.Level is not null) s = s.Where(u => u.AccountLevel == q.Level);
        if (q.AdminUnitId is not null) s = s.Where(u => u.AdminUnitId == q.AdminUnitId);
        if (q.DepartmentId is not null) s = s.Where(u => u.DepartmentId == q.DepartmentId);
        if (q.RoleId is not null) s = s.Where(u => u.UserRoles.Any(r => r.RoleId == q.RoleId));
        if (q.Locked is not null) s = s.Where(u => u.IsLocked == q.Locked);
        // Commune-level admins only see users of their commune.
        if (me.Level != AccountLevel.System && me.CommuneId is { } cid)
            s = s.Where(u => u.AdminUnitId == cid || db.AdminUnits.Any(a => a.Id == u.AdminUnitId && a.ParentId == cid));
        return s;
    }

    [HttpGet, HasPermission(Perms.UsersView, Perms.UsersManage, Perms.SurveyTaskAssign, Perms.DossierAssign)]
    public async Task<PagedResult<object>> List([FromQuery] UserQuery qp, CancellationToken ct)
    {
        var s = Filter(qp).SortBy(qp.Sort, qp.Desc, nameof(Domain.User.Username), nameof(Domain.User.Username), nameof(Domain.User.FullName), nameof(Domain.User.LastLoginAt), nameof(Domain.User.CreatedAt));
        var total = await s.CountAsync(ct);
        var items = await s.Skip(qp.Skip).Take(qp.Size).Select(u => new
        {
            u.Id, u.Username, u.FullName, u.Email, u.Phone, AccountLevel = u.AccountLevel.ToString(), u.AdminUnitId, AdminUnit = u.AdminUnit!.Name,
            u.DepartmentId, Department = u.Department!.Name, u.IsLocked, u.LockReason, u.LastLoginAt, u.LockoutEnd, u.MustChangePassword,
            Roles = u.UserRoles.Select(r => new { r.RoleId, r.Role!.Name, r.Role.Code }),
        }).ToListAsync(ct);
        return new PagedResult<object>(items, total, qp.Page, qp.Size);
    }

    [HttpGet("export"), HasPermission(Perms.UsersView)]
    public async Task<IActionResult> Export([FromQuery] UserQuery qp, CancellationToken ct)
    {
        var rows = await Filter(qp).OrderBy(u => u.Username).Select(u => new UserRow(u.Username, u.FullName, u.Email, u.Phone, u.AccountLevel, u.AdminUnit!.Name, u.Department!.Name, u.IsLocked, u.UserRoles.Select(r => r.Role!.Name).ToList())).ToListAsync(ct);
        var bytes = ExcelExport.Build("NguoiDung", "DANH SÁCH NGƯỜI DÙNG", new ExcelColumn<UserRow>[]
        {
            new("username", "Tên đăng nhập", r => r.Username), new("name", "Họ tên", r => r.FullName, 26), new("email", "Email", r => r.Email, 24),
            new("phone", "Điện thoại", r => r.Phone), new("level", "Cấp tài khoản", r => EnumLabels.Label(r.AccountLevel)),
            new("unit", "Đơn vị", r => r.Unit), new("dep", "Phòng ban", r => r.Dep, 28), new("roles", "Vai trò", r => string.Join(", ", r.Roles), 30), new("locked", "Đã khóa", r => r.IsLocked),
        }, rows);
        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "nguoi-dung.xlsx");
    }

    [HttpPost, HasPermission(Perms.UsersManage)]
    public async Task<object> Create(UserUpsert req, CancellationToken ct)
    {
        var username = req.Username.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(req.FullName)) throw new BusinessException("VALIDATION", "Tên đăng nhập và họ tên là bắt buộc");
        if (await db.Users.IgnoreQueryFilters().AnyAsync(u => u.Username == username, ct)) throw new BusinessException("USER_EXISTS", "Tên đăng nhập đã tồn tại");
        ValidateLevel(req);
        var u = new User { Username = username, FullName = req.FullName.Trim(), Email = req.Email, Phone = req.Phone, DepartmentId = req.DepartmentId,
            AccountLevel = req.AccountLevel, AdminUnitId = req.AdminUnitId, MustChangePassword = true };
        AuthService.SetPassword(u, string.IsNullOrEmpty(req.Password) ? "Matkhau@123" : req.Password, skipHistory: true);
        u.UserRoles = req.RoleIds.Distinct().Select(r => new UserRole { UserId = u.Id, RoleId = r }).ToList();
        db.Users.Add(u);
        await db.SaveChangesAsync(ct);
        return new { u.Id };
    }

    [HttpPut("{id:guid}"), HasPermission(Perms.UsersManage)]
    public async Task<IActionResult> Update(Guid id, UserUpsert req, CancellationToken ct)
    {
        var u = await db.Users.Include(x => x.UserRoles).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        ValidateLevel(req);
        u.FullName = req.FullName.Trim(); u.Email = req.Email; u.Phone = req.Phone; u.DepartmentId = req.DepartmentId;
        u.AccountLevel = req.AccountLevel; u.AdminUnitId = req.AdminUnitId;
        db.UserRoles.RemoveRange(u.UserRoles.Where(r => !req.RoleIds.Contains(r.RoleId)));
        foreach (var r in req.RoleIds.Distinct().Where(r => u.UserRoles.All(x => x.RoleId != r))) db.UserRoles.Add(new UserRole { UserId = u.Id, RoleId = r });
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/lock"), HasPermission(Perms.UsersManage)]
    public async Task<IActionResult> Lock(Guid id, LockRequest req, CancellationToken ct)
    {
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        if (u.Id == me.UserId && req.Locked) throw new BusinessException("USER_SELF_LOCK", "Không thể tự khóa tài khoản của mình");
        if (req.Locked && string.IsNullOrWhiteSpace(req.Reason)) throw new BusinessException("VALIDATION", "Phải nhập lý do khóa");
        u.IsLocked = req.Locked; u.LockReason = req.Locked ? req.Reason : null; u.LockoutEnd = null; u.FailedLoginCount = 0;
        if (req.Locked)
            foreach (var t in await db.RefreshTokens.Where(t => t.UserId == id && t.RevokedAt == null).ToListAsync(ct)) { t.RevokedAt = DateTime.UtcNow; t.RevokedReason = "Account locked"; }
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/reset-password"), HasPermission(Perms.UsersManage)]
    public async Task<IActionResult> ResetPassword(Guid id, ResetPasswordRequest req, CancellationToken ct)
    {
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        AuthService.SetPassword(u, req.NewPassword, skipHistory: true);
        u.MustChangePassword = true; u.LockoutEnd = null; u.FailedLoginCount = 0;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpDelete("{id:guid}"), HasPermission(Perms.UsersManage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        if (u.Id == me.UserId) throw new BusinessException("USER_SELF_DELETE", "Không thể xóa tài khoản đang đăng nhập");
        db.Users.Remove(u);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>Nhập danh sách người dùng từ Excel: cột Tên đăng nhập, Họ tên, Email, Điện thoại, Cấp (Hệ thống/Xã/Ấp), Mã đơn vị, Mã vai trò.</summary>
    [HttpPost("import"), HasPermission(Perms.UsersManage)]
    public async Task<object> Import(IFormFile file, CancellationToken ct)
    {
        using var wb = new XLWorkbook(file.OpenReadStream());
        var ws = wb.Worksheets.First();
        var roles = await db.Roles.ToDictionaryAsync(r => r.Code, ct);
        var units = await db.AdminUnits.ToDictionaryAsync(a => a.Code, ct);
        var created = 0; var errors = new List<string>();
        foreach (var row in ws.RowsUsed().Skip(1))
        {
            var username = row.Cell(1).GetString().Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(username)) continue;
            if (await db.Users.IgnoreQueryFilters().AnyAsync(u => u.Username == username, ct)) { errors.Add($"Dòng {row.RowNumber()}: '{username}' đã tồn tại"); continue; }
            var levelText = VnText.Key(row.Cell(5).GetString());
            var level = levelText.StartsWith("he") ? AccountLevel.System : levelText.StartsWith("ap") || levelText.Contains("khu pho") || levelText.StartsWith("thon") ? AccountLevel.Hamlet : AccountLevel.Commune;
            units.TryGetValue(row.Cell(6).GetString().Trim(), out var unit);
            var u = new User { Username = username, FullName = row.Cell(2).GetString().Trim(), Email = row.Cell(3).GetString(), Phone = row.Cell(4).GetString(), AccountLevel = level, AdminUnitId = unit?.Id, MustChangePassword = true };
            AuthService.SetPassword(u, "Matkhau@123", true);
            foreach (var rc in row.Cell(7).GetString().Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                if (roles.TryGetValue(rc, out var r)) u.UserRoles.Add(new UserRole { UserId = u.Id, RoleId = r.Id });
            db.Users.Add(u); created++;
        }
        await db.SaveChangesAsync(ct);
        return new { created, errors, defaultPassword = "Matkhau@123" };
    }

    private static void ValidateLevel(UserUpsert req)
    {
        if (req.AccountLevel != AccountLevel.System && req.AdminUnitId is null)
            throw new BusinessException("USER_SCOPE_REQUIRED", "Tài khoản cấp Xã/Phường hoặc Ấp/Khu phố phải được gán đơn vị hành chính");
    }
}

public record RoleUpsert(string Code, string Name, string? Description);
public record MatrixUpdate(Guid RoleId, string Permission, bool Granted);

/// <summary>QT-05 Vai trò và phân quyền (ma trận quyền).</summary>
[ApiController, Route("api/v1/roles")]
public class RolesController(AppDbContext db, ISettingsService settings) : ControllerBase
{
    [HttpGet, Authorize]
    public async Task<object> List(CancellationToken ct) => await db.Roles.AsNoTracking().OrderBy(r => r.CreatedAt)
        .Select(r => new { r.Id, r.Code, r.Name, r.Description, r.IsSystem, Permissions = r.RolePermissions.Select(p => p.PermissionCode), Users = db.UserRoles.Count(u => u.RoleId == r.Id) }).ToListAsync(ct);

    [HttpGet("permissions"), Authorize]
    public async Task<object> Permissions(CancellationToken ct) => await db.Permissions.AsNoTracking().OrderBy(p => p.SortOrder).ToListAsync(ct);

    [HttpPost, HasPermission(Perms.RolesManage)]
    public async Task<object> Create(RoleUpsert req, CancellationToken ct)
    {
        if (await db.Roles.AnyAsync(r => r.Code == req.Code, ct)) throw new BusinessException("ROLE_EXISTS", "Mã vai trò đã tồn tại");
        var r = new Role { Code = req.Code.Trim(), Name = req.Name.Trim(), Description = req.Description };
        db.Roles.Add(r); await db.SaveChangesAsync(ct);
        return new { r.Id };
    }

    [HttpPut("{id:guid}"), HasPermission(Perms.RolesManage)]
    public async Task<IActionResult> Update(Guid id, RoleUpsert req, CancellationToken ct)
    {
        var r = await db.Roles.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        r.Name = req.Name.Trim(); r.Description = req.Description;
        if (!r.IsSystem) r.Code = req.Code.Trim();
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpDelete("{id:guid}"), HasPermission(Perms.RolesManage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var r = await db.Roles.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        if (r.IsSystem) throw new BusinessException("ROLE_SYSTEM", "Không thể xóa vai trò mặc định của hệ thống");
        if (await db.UserRoles.AnyAsync(u => u.RoleId == id, ct)) throw new BusinessException("ROLE_IN_USE", "Vai trò đang được gán cho người dùng");
        db.Roles.Remove(r); await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>Tích/bỏ tích một ô trong ma trận quyền.</summary>
    [HttpPut("matrix"), HasPermission(Perms.RolesManage)]
    public async Task<IActionResult> SetMatrix(List<MatrixUpdate> changes, CancellationToken ct)
    {
        foreach (var c in changes)
        {
            var exists = await db.RolePermissions.FirstOrDefaultAsync(x => x.RoleId == c.RoleId && x.PermissionCode == c.Permission, ct);
            if (c.Granted && exists is null) db.RolePermissions.Add(new RolePermission { RoleId = c.RoleId, PermissionCode = c.Permission });
            if (!c.Granted && exists is not null) db.RolePermissions.Remove(exists);
        }
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>Xuất ma trận phân quyền ra Excel hoặc PDF (đưa vào hồ sơ dự thầu).</summary>
    [HttpGet("matrix/export"), Authorize]
    public async Task<IActionResult> ExportMatrix([FromQuery] string format = "xlsx", CancellationToken ct = default)
    {
        var roles = await db.Roles.AsNoTracking().Include(r => r.RolePermissions).OrderBy(r => r.CreatedAt).ToListAsync(ct);
        var perms = await db.Permissions.AsNoTracking().OrderBy(p => p.SortOrder).ToListAsync(ct);
        if (format == "pdf")
        {
            var s = await settings.GetAsync(ct);
            var headers = new List<string> { "Nhóm", "Mã quyền", "Tên quyền" }; headers.AddRange(roles.Select(r => r.Name));
            var rows = perms.Select(p => (IReadOnlyList<string>)new List<string> { p.Group, p.Code, p.Name }
                .Concat(roles.Select(r => r.RolePermissions.Any(x => x.PermissionCode == p.Code) ? "X" : "")).ToList());
            var widths = new List<float> { 2.2f, 4f, 4.5f }; widths.AddRange(roles.Select(_ => 1.6f));
            return File(PdfExport.Table(s.UnitName, "Ma trận phân quyền", $"Hệ thống BlueAddress — {perms.Count} quyền × {roles.Count} vai trò", headers, rows, true, widths.ToArray()),
                "application/pdf", "ma-tran-phan-quyen.pdf");
        }
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("MaTranPhanQuyen");
        ws.Cell(1, 1).Value = "MA TRẬN PHÂN QUYỀN — BlueAddress"; ws.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(14);
        string[] h = ["Nhóm", "Mã quyền", "Tên quyền"];
        for (var i = 0; i < h.Length; i++) ws.Cell(3, i + 1).Value = h[i];
        for (var j = 0; j < roles.Count; j++) ws.Cell(3, 4 + j).Value = roles[j].Name;
        var row = 4;
        foreach (var p in perms)
        {
            ws.Cell(row, 1).Value = p.Group; ws.Cell(row, 2).Value = p.Code; ws.Cell(row, 3).Value = p.Name;
            for (var j = 0; j < roles.Count; j++)
                if (roles[j].RolePermissions.Any(x => x.PermissionCode == p.Code)) { ws.Cell(row, 4 + j).Value = "x"; ws.Cell(row, 4 + j).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center); }
            row++;
        }
        var rng = ws.Range(3, 1, row - 1, 3 + roles.Count);
        rng.Style.Border.SetOutsideBorder(XLBorderStyleValues.Thin).Border.SetInsideBorder(XLBorderStyleValues.Thin);
        ws.Range(3, 1, 3, 3 + roles.Count).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#DCE6F1")).Alignment.SetWrapText(true);
        ws.Columns().AdjustToContents(); ws.SheetView.FreezeRows(3);
        using var ms = new MemoryStream(); wb.SaveAs(ms);
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "ma-tran-phan-quyen.xlsx");
    }
}

public record DepartmentUpsert(string Name, Guid? AdminUnitId, Guid? ParentId);

/// <summary>QT-04 Quản lý phòng ban (dạng cây).</summary>
[ApiController, Route("api/v1/departments")]
public class DepartmentsController(AppDbContext db) : ControllerBase
{
    [HttpGet, Authorize]
    public async Task<object> List(CancellationToken ct) => await db.Departments.AsNoTracking().OrderBy(d => d.Name)
        .Select(d => new { d.Id, d.Name, d.AdminUnitId, d.ParentId, Users = db.Users.Count(u => u.DepartmentId == d.Id) }).ToListAsync(ct);

    [HttpPost, HasPermission(Perms.DepartmentsManage)]
    public async Task<object> Create(DepartmentUpsert req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Name)) throw new BusinessException("VALIDATION", "Tên phòng ban là bắt buộc");
        var d = new Department { Name = req.Name.Trim(), AdminUnitId = req.AdminUnitId, ParentId = req.ParentId };
        db.Departments.Add(d); await db.SaveChangesAsync(ct);
        return new { d.Id };
    }

    [HttpPut("{id:guid}"), HasPermission(Perms.DepartmentsManage)]
    public async Task<IActionResult> Update(Guid id, DepartmentUpsert req, CancellationToken ct)
    {
        var d = await db.Departments.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        if (req.ParentId == id) throw new BusinessException("VALIDATION", "Phòng ban cha không hợp lệ");
        d.Name = req.Name.Trim(); d.AdminUnitId = req.AdminUnitId; d.ParentId = req.ParentId;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpDelete("{id:guid}"), HasPermission(Perms.DepartmentsManage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        if (await db.Departments.AnyAsync(d => d.ParentId == id, ct)) throw new BusinessException("DEPT_HAS_CHILDREN", "Phòng ban còn phòng ban con");
        if (await db.Users.AnyAsync(u => u.DepartmentId == id, ct)) throw new BusinessException("DEPT_IN_USE", "Phòng ban còn người dùng");
        var d = await db.Departments.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        db.Departments.Remove(d); await db.SaveChangesAsync(ct);
        return NoContent();
    }
}

/// <summary>QT-07 Nhật ký hệ thống.</summary>
[ApiController, Route("api/v1/audit-logs")]
public class AuditController(AppDbContext db) : ControllerBase
{
    public class AuditQuery : PageQuery
    {
        public Guid? UserId { get; set; }
        public DateTime? From { get; set; }
        public DateTime? To { get; set; }
        public string? EntityType { get; set; }
        public string? EntityId { get; set; }
        public string? Action { get; set; }
    }

    private IQueryable<AuditLog> Filter(AuditQuery q)
    {
        var s = db.AuditLogs.AsNoTracking();
        if (q.UserId is not null) s = s.Where(a => a.UserId == q.UserId);
        if (q.From is not null) s = s.Where(a => a.At >= q.From.Value.ToUniversalTime());
        if (q.To is not null) s = s.Where(a => a.At <= q.To.Value.ToUniversalTime());
        if (!string.IsNullOrEmpty(q.EntityType)) s = s.Where(a => a.EntityType == q.EntityType);
        if (!string.IsNullOrEmpty(q.EntityId)) s = s.Where(a => a.EntityId == q.EntityId);
        if (!string.IsNullOrEmpty(q.Action)) s = s.Where(a => a.Action == q.Action);
        if (!string.IsNullOrWhiteSpace(q.Q))
        {
            var k = "%" + q.Q.Trim() + "%";
            s = s.Where(a => EF.Functions.ILike(a.Username ?? "", k) || EF.Functions.ILike(a.AfterJson ?? "", k) || EF.Functions.ILike(a.BeforeJson ?? "", k) || EF.Functions.ILike(a.Summary ?? "", k) || a.EntityId == q.Q.Trim());
        }
        return s;
    }

    [HttpGet, HasPermission(Perms.AuditView)]
    public async Task<PagedResult<AuditLog>> List([FromQuery] AuditQuery qp, CancellationToken ct)
        => await Filter(qp).OrderByDescending(a => a.At).ToPagedAsync(qp, ct);

    [HttpGet("entity-types"), HasPermission(Perms.AuditView)]
    public async Task<object> EntityTypes(CancellationToken ct) => await db.AuditLogs.Select(a => a.EntityType).Distinct().OrderBy(x => x).ToListAsync(ct);

    [HttpGet("export"), HasPermission(Perms.AuditView)]
    public async Task<IActionResult> Export([FromQuery] AuditQuery qp, CancellationToken ct)
    {
        var rows = await Filter(qp).OrderByDescending(a => a.At).Take(50000).ToListAsync(ct);
        var bytes = ExcelExport.Build("NhatKy", "NHẬT KÝ HỆ THỐNG", new ExcelColumn<AuditLog>[]
        {
            new("at", "Thời điểm", a => a.At), new("user", "Người dùng", a => a.Username), new("ip", "Địa chỉ IP", a => a.Ip),
            new("type", "Đối tượng", a => a.EntityType), new("id", "Mã đối tượng", a => a.EntityId, 38), new("action", "Hành động", a => a.Action),
            new("before", "Giá trị trước", a => a.BeforeJson, 50), new("after", "Giá trị sau", a => a.AfterJson, 50), new("summary", "Ghi chú", a => a.Summary, 30),
        }, rows);
        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "nhat-ky-he-thong.xlsx");
    }
}

/// <summary>QT-08 / QT-09 Cấu hình hệ thống và bản đồ. Public subset for web, mobile and portal.</summary>
[ApiController, Route("api/v1")]
public class ConfigController(ISettingsService settings, IFileStorage storage, IWebHostEnvironment env) : ControllerBase
{
    /// <summary>Cấu hình công khai (tên đơn vị, logo, bản đồ) — mobile cache offline khi khởi động.</summary>
    [HttpGet("config/public"), AllowAnonymous]
    public async Task<object> Public(CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var client = Request.Headers["X-BA-Client"].ToString();
        return new
        {
            s.UnitName, s.ProvinceName, s.AppTitle, s.LogoUrl, s.PortalUrl,
            MapKey = client == "mobile" ? s.MobileMapKey : s.WebMapKey,
            s.StreetBasemap, s.SatelliteBasemap, s.FallbackBasemap, s.PoiEnabled, s.OfficeLocation, s.OfficeName,
            s.GpsAccuracyThresholdM, s.NearbyRadiusM, s.RequiredPhotoTypes, SubSuffixStyle = s.SubSuffixStyle.ToString(), s.NumberLockHours,
            DemoMode = env.IsEnvironment("Demo"),
        };
    }

    [HttpGet("settings"), HasPermission(Perms.SettingsManage)]
    public Task<AppSettings> Get(CancellationToken ct) => settings.GetAsync(ct);

    [HttpPut("settings"), HasPermission(Perms.SettingsManage)]
    public Task<AppSettings> Update(JsonObject patch, CancellationToken ct) => settings.UpdateAsync(patch, ct);

    /// <summary>Tải lên logo đơn vị.</summary>
    [HttpPost("settings/logo"), HasPermission(Perms.SettingsManage)]
    public async Task<object> Logo(IFormFile file, CancellationToken ct)
    {
        if (file.Length > 2_000_000) throw new BusinessException("FILE_TOO_LARGE", "Logo tối đa 2 MB");
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (ext is not (".png" or ".jpg" or ".jpeg" or ".svg" or ".webp")) throw new BusinessException("FILE_TYPE", "Chỉ chấp nhận ảnh PNG/JPG/SVG/WEBP");
        var key = $"branding/logo-{DateTime.UtcNow:yyyyMMddHHmmss}{ext}";
        await storage.PutAsync(key, file.OpenReadStream(), file.ContentType, ct);
        var url = $"/api/v1/files/public/{key}";
        await settings.UpdateAsync(new JsonObject { ["logoUrl"] = url }, ct);
        return new { url };
    }

    /// <summary>Tệp công khai (logo).</summary>
    [HttpGet("files/public/branding/{name}"), AllowAnonymous, ResponseCache(Duration = 3600)]
    public async Task<IActionResult> PublicFile(string name, CancellationToken ct)
    {
        var stream = await storage.GetAsync("branding/" + Path.GetFileName(name), ct);
        var ct2 = Path.GetExtension(name) switch { ".svg" => "image/svg+xml", ".png" => "image/png", ".webp" => "image/webp", _ => "image/jpeg" };
        return File(stream, ct2);
    }

    /// <summary>Nhãn tiếng Việt cho các giá trị liệt kê.</summary>
    [HttpGet("meta/enums"), AllowAnonymous]
    public object Enums() => EnumLabels.All;
}
