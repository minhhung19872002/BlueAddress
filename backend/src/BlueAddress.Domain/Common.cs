namespace BlueAddress.Domain;

/// <summary>Base entity with UUIDv7 primary key.</summary>
public abstract class Entity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
}

/// <summary>Soft delete marker (SPEC §3.4).</summary>
public interface ISoftDelete
{
    bool IsDeleted { get; set; }
    DateTime? DeletedAt { get; set; }
    Guid? DeletedBy { get; set; }
}

/// <summary>Entity with standard audit columns and optimistic concurrency via PostgreSQL xmin (SPEC §3.5).</summary>
public abstract class AuditableEntity : Entity, ISoftDelete
{
    public DateTime CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }
    public Guid? DeletedBy { get; set; }
    /// <summary>Mapped to PostgreSQL system column xmin.</summary>
    public uint Version { get; set; }
}

/// <summary>Business error with a machine-readable code (e.g. HS_NUMBER_LOCKED). Mapped to ProblemDetails.</summary>
public class BusinessException(string code, string message, int status = 400) : Exception(message)
{
    public string Code { get; } = code;
    public int Status { get; } = status;
}

public class NotFoundException(string message = "Không tìm thấy dữ liệu") : BusinessException("NOT_FOUND", message, 404);
public class ForbiddenException(string message = "Bạn không có quyền thực hiện thao tác này") : BusinessException("FORBIDDEN", message, 403);
public class ConflictException(string message, object? current = null) : BusinessException("CONCURRENCY_CONFLICT", message, 409)
{
    public object? Current { get; } = current;
}
