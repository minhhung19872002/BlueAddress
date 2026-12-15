using NetTopologySuite.Geometries;

namespace BlueAddress.Domain;

// SPEC §4.1 — admin units, organization, users

/// <summary>DM-01: Province / Commune (Xã/Phường) / Hamlet (Ấp/Thôn/Khu phố).</summary>
public class AdminUnit : AuditableEntity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public AdminLevel Level { get; set; }
    public Guid? ParentId { get; set; }
    public AdminUnit? Parent { get; set; }
    public MultiPolygon? Boundary { get; set; }
    public int? Population { get; set; }
    public int? HouseholdCount { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>QT-04: department tree.</summary>
public class Department : AuditableEntity
{
    public string Name { get; set; } = "";
    public Guid? AdminUnitId { get; set; }
    public Guid? ParentId { get; set; }
}

public class User : AuditableEntity
{
    public string Username { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string FullName { get; set; } = "";
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public Guid? DepartmentId { get; set; }
    public Department? Department { get; set; }
    public AccountLevel AccountLevel { get; set; }
    /// <summary>Commune for Commune-level, Hamlet for Hamlet-level accounts.</summary>
    public Guid? AdminUnitId { get; set; }
    public AdminUnit? AdminUnit { get; set; }
    public bool IsLocked { get; set; }
    public string? LockReason { get; set; }
    public int FailedLoginCount { get; set; }
    public DateTime? LockoutEnd { get; set; }
    public bool MustChangePassword { get; set; }
    public DateTime? LastLoginAt { get; set; }
    public string? AvatarUrl { get; set; }
    /// <summary>Last 3 password hashes (QT-01: không trùng 3 mật khẩu gần nhất).</summary>
    public List<string> PasswordHistory { get; set; } = [];
    public List<UserRole> UserRoles { get; set; } = [];
}

public class Role : AuditableEntity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    /// <summary>Seeded default roles cannot be deleted (QT-05).</summary>
    public bool IsSystem { get; set; }
    public List<RolePermission> RolePermissions { get; set; } = [];
}

public class Permission
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Group { get; set; } = "";
    public int SortOrder { get; set; }
}

public class RolePermission
{
    public Guid RoleId { get; set; }
    public Role? Role { get; set; }
    public string PermissionCode { get; set; } = "";
}

public class UserRole
{
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public Guid RoleId { get; set; }
    public Role? Role { get; set; }
}

/// <summary>QT-01: refresh token, only SHA-256 hash stored; rotation + reuse detection by FamilyId.</summary>
public class RefreshToken : Entity
{
    public Guid UserId { get; set; }
    public string TokenHash { get; set; } = "";
    public Guid FamilyId { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? CreatedByIp { get; set; }
    public DateTime? RevokedAt { get; set; }
    public string? RevokedReason { get; set; }
    public Guid? ReplacedByTokenId { get; set; }
    public string? DeviceInfo { get; set; }
}
