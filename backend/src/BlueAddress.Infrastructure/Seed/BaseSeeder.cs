using BlueAddress.Domain;
using BlueAddress.Infrastructure.Persistence;
using BlueAddress.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace BlueAddress.Infrastructure.Seed;

/// <summary>Idempotent base seed: permissions, default roles, admin units of Phường Tân An, catalogs, demo accounts (SPEC §16).</summary>
public static class BaseSeeder
{
    public const string ProvinceCode = "72";
    public const string CommuneCode = "TANAN";
    public const double CenterLat = 10.5355, CenterLng = 106.4135;
    public const string DemoPassword = "BlueAddress@2026";

    public static async Task SeedAsync(AppDbContext db, CancellationToken ct = default)
    {
        db.EnterSystemScope();

        // Permissions
        var existing = await db.Permissions.Select(p => p.Code).ToListAsync(ct);
        var i = 0;
        foreach (var (code, name, group) in Perms.All)
        {
            i++;
            if (!existing.Contains(code)) db.Permissions.Add(new Permission { Code = code, Name = name, Group = group, SortOrder = i });
        }
        await db.SaveChangesAsync(ct);

        // Roles
        foreach (var (code, (name, perms)) in Perms.DefaultRoles)
        {
            var role = await db.Roles.Include(r => r.RolePermissions).FirstOrDefaultAsync(r => r.Code == code, ct);
            if (role is null)
            {
                role = new Role { Code = code, Name = name, IsSystem = true };
                role.RolePermissions = perms.Select(p => new RolePermission { RoleId = role.Id, PermissionCode = p }).ToList();
                db.Roles.Add(role);
            }
            else if (code == "admin")
            {
                foreach (var p in perms.Where(p => role.RolePermissions.All(rp => rp.PermissionCode != p)))
                    role.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionCode = p });
            }
        }
        await db.SaveChangesAsync(ct);

        // Admin units
        var province = await db.AdminUnits.FirstOrDefaultAsync(a => a.Code == ProvinceCode, ct);
        if (province is null)
        {
            province = new AdminUnit { Code = ProvinceCode, Name = "Tỉnh Tây Ninh", Level = AdminLevel.Province };
            db.AdminUnits.Add(province);
            var commune = new AdminUnit { Code = CommuneCode, Name = "Phường Tân An", Level = AdminLevel.Commune, ParentId = province.Id, Population = 32000, HouseholdCount = 9000 };
            db.AdminUnits.Add(commune);
            var gf = new GeometryFactory(new PrecisionModel(), 4326);
            // 8 khu phố on a 4 × 2 grid around the centre (simulated boundaries), ~600 m × 800 m each.
            const double dLng = 0.0055, dLat = 0.0072;
            var west = CenterLng - 2 * dLng; var south = CenterLat - dLat;
            var polys = new List<Polygon>();
            for (var k = 0; k < 8; k++)
            {
                var col = k % 4; var row = k / 4;
                var x0 = west + col * dLng; var y0 = south + (1 - row) * dLat;
                var poly = gf.CreatePolygon([new(x0, y0), new(x0 + dLng, y0), new(x0 + dLng, y0 + dLat), new(x0, y0 + dLat), new(x0, y0)]);
                polys.Add(poly);
                db.AdminUnits.Add(new AdminUnit
                {
                    Code = $"{CommuneCode}-KP{k + 1}", Name = $"Khu phố {k + 1}", Level = AdminLevel.Hamlet, ParentId = commune.Id, SortOrder = k + 1,
                    Boundary = gf.CreateMultiPolygon([poly]), Population = 3500 + k * 150, HouseholdCount = 1000 + k * 40,
                });
            }
            commune.Boundary = gf.CreateMultiPolygon([gf.CreatePolygon([new(west, south), new(west + 4 * dLng, south), new(west + 4 * dLng, south + 2 * dLat), new(west, south + 2 * dLat), new(west, south)])]);
            await db.SaveChangesAsync(ct);
        }

        // Catalogs (DM-04, DM-05)
        if (!await db.BuildingTypes.AnyAsync(ct))
        {
            string[] bt = ["Nhà ở riêng lẻ", "Nhà chung cư", "Nhà xưởng", "Trụ sở cơ quan", "Trường học", "Cơ sở tôn giáo", "Chợ", "Cửa hàng", "Cơ sở y tế", "Đất trống"];
            db.BuildingTypes.AddRange(bt.Select((n, k) => new BuildingType { Code = $"BT{k + 1:00}", Name = n, SortOrder = k + 1 }));
            string[] us = ["Đang ở", "Cho thuê", "Kinh doanh", "Bỏ trống", "Đang xây dựng"];
            db.UsageStatuses.AddRange(us.Select((n, k) => new UsageStatus { Code = $"US{k + 1:00}", Name = n, SortOrder = k + 1 }));
            (string code, string name, string color, StatusGroup g, bool final)[] st =
            [
                ("HN_NO", "Chưa có số", "#8c8c8c", StatusGroup.HouseNumber, false),
                ("HN_PLAN_NEW", "Dự kiến cấp mới", "#faad14", StatusGroup.HouseNumber, false),
                ("HN_PLAN_CHANGE", "Dự kiến cấp đổi", "#fa8c16", StatusGroup.HouseNumber, false),
                ("HN_HAS", "Đã có số", "#52c41a", StatusGroup.HouseNumber, true),
                ("SV_PENDING", "Chờ khảo sát", "#bfbfbf", StatusGroup.Survey, false),
                ("SV_DONE", "Đã khảo sát", "#1677ff", StatusGroup.Survey, false),
                ("SV_RESURVEY", "Cần khảo sát lại", "#f5222d", StatusGroup.Survey, false),
                ("PL_ISSUED", "Đã cấp biển", "#13c2c2", StatusGroup.Plate, false),
                ("PL_INSTALLED", "Đã gắn biển", "#389e0d", StatusGroup.Plate, true),
                ("DS_PROCESSING", "Đang xử lý", "#1677ff", StatusGroup.Dossier, false),
                ("DS_DONE", "Đã trả kết quả", "#52c41a", StatusGroup.Dossier, true),
            ];
            db.RecordStatuses.AddRange(st.Select((s, k) => new RecordStatus { Code = s.code, Name = s.name, ColorHex = s.color, Group = s.g, IsFinal = s.final, SortOrder = k + 1 }));
            await db.SaveChangesAsync(ct);
        }

        // Departments + demo users
        if (!await db.Users.AnyAsync(ct))
        {
            var commune = await db.AdminUnits.FirstAsync(a => a.Code == CommuneCode, ct);
            var kp1 = await db.AdminUnits.FirstAsync(a => a.Code == CommuneCode + "-KP1", ct);
            var dLeader = new Department { Name = "Lãnh đạo UBND phường", AdminUnitId = commune.Id };
            var dCad = new Department { Name = "Phòng Kinh tế, Hạ tầng và Đô thị", AdminUnitId = commune.Id };
            var dField = new Department { Name = "Tổ khảo sát, thi công", AdminUnitId = commune.Id, ParentId = dCad.Id };
            var dKp = new Department { Name = "Ban điều hành Khu phố 1", AdminUnitId = kp1.Id };
            db.Departments.AddRange(dLeader, dCad, dField, dKp);
            var roles = await db.Roles.ToDictionaryAsync(r => r.Code, ct);
            (string u, string name, string role, AccountLevel lvl, Guid? unit, Guid dep)[] users =
            [
                ("admin", "Quản trị hệ thống", "admin", AccountLevel.System, null, dCad.Id),
                ("lanhdao", "Nguyễn Văn Lãnh", "leader", AccountLevel.Commune, commune.Id, dLeader.Id),
                ("diachinh", "Trần Thị Địa", "cadastral", AccountLevel.Commune, commune.Id, dCad.Id),
                ("kiemtra", "Lê Văn Kiểm", "checker", AccountLevel.Commune, commune.Id, dCad.Id),
                ("khaosat01", "Phạm Văn Khảo", "surveyor", AccountLevel.Commune, commune.Id, dField.Id),
                ("khaosat02", "Hoàng Thị Sát", "surveyor", AccountLevel.Commune, commune.Id, dField.Id),
                ("thicong01", "Võ Văn Công", "installer", AccountLevel.Commune, commune.Id, dField.Id),
                ("kp1_canbo", "Đặng Văn Phố", "surveyor", AccountLevel.Hamlet, kp1.Id, dKp.Id),
            ];
            var hash = AuthService.HashPassword(DemoPassword);
            foreach (var x in users)
            {
                var user = new User { Username = x.u, FullName = x.name, AccountLevel = x.lvl, AdminUnitId = x.unit, DepartmentId = x.dep, PasswordHash = hash,
                    Email = $"{x.u}@tanan.demo", Phone = "0900000" + (100 + Array.IndexOf(users, x)) };
                user.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = roles[x.role].Id });
                db.Users.Add(user);
            }
            await db.SaveChangesAsync(ct);
        }
    }
}
