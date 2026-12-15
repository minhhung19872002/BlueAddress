using BlueAddress.Application.Common;
using BlueAddress.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace BlueAddress.Api.Infrastructure;

/// <summary>Policy-based permission check: [HasPermission("house.review.approve")] (QT-05). Multiple codes = any of.</summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = true)]
public class HasPermissionAttribute(params string[] permissions) : AuthorizeAttribute(PermissionPolicyProvider.Prefix + string.Join(",", permissions));

public class PermissionRequirement(string[] permissions) : IAuthorizationRequirement
{
    public string[] Permissions { get; } = permissions;
}

public class PermissionHandler : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement req)
    {
        if (req.Permissions.Any(p => context.User.HasClaim("perm", p))) context.Succeed(req);
        return Task.CompletedTask;
    }
}

public class PermissionPolicyProvider(IOptions<AuthorizationOptions> options) : DefaultAuthorizationPolicyProvider(options)
{
    public const string Prefix = "perm:";
    public override async Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (policyName.StartsWith(Prefix))
            return new AuthorizationPolicyBuilder().RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement(policyName[Prefix.Length..].Split(','))).Build();
        return await base.GetPolicyAsync(policyName);
    }
}

/// <summary>Maps exceptions to RFC 7807 ProblemDetails with a business error code.</summary>
public class ProblemExceptionHandler(ILogger<ProblemExceptionHandler> log, IHostEnvironment env) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext ctx, Exception ex, CancellationToken ct)
    {
        int status; string code; string title; object? current = null;
        switch (ex)
        {
            case ConflictException ce: status = 409; code = ce.Code; title = ce.Message; current = ce.Current; break;
            case BusinessException be: status = be.Status; code = be.Code; title = be.Message; break;
            case DbUpdateConcurrencyException: status = 409; code = "CONCURRENCY_CONFLICT"; title = "Dữ liệu đã được người khác thay đổi. Vui lòng tải lại."; break;
            case FluentValidation.ValidationException ve:
                status = 400; code = "VALIDATION"; title = string.Join("; ", ve.Errors.Select(e => e.ErrorMessage)); break;
            case BadHttpRequestException bre: status = bre.StatusCode; code = "BAD_REQUEST"; title = bre.Message; break;
            default:
                log.LogError(ex, "Unhandled error");
                status = 500; code = "INTERNAL"; title = env.IsDevelopment() || env.IsEnvironment("Testing") ? ex.GetType().Name + ": " + ex.Message : "Đã xảy ra lỗi hệ thống. Vui lòng thử lại."; break;
        }
        var pd = new ProblemDetails { Status = status, Title = title, Type = $"https://blueaddress.vn/errors/{code}" };
        pd.Extensions["code"] = code;
        if (current is not null) pd.Extensions["current"] = current;
        pd.Extensions["traceId"] = ctx.TraceIdentifier;
        ctx.Response.StatusCode = status;
        await ctx.Response.WriteAsJsonAsync(pd, ct);
        return true;
    }
}

public record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

public class PageQuery
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
    public string? Sort { get; set; }
    public string? Order { get; set; }
    public string? Q { get; set; }
    public int Skip => (Math.Max(1, Page) - 1) * Size;
    public int Size => Math.Clamp(PageSize, 1, 500);
    public bool Desc => string.Equals(Order, "desc", StringComparison.OrdinalIgnoreCase) || string.Equals(Order, "descend", StringComparison.OrdinalIgnoreCase);
}

public static class QueryExtensions
{
    public static async Task<PagedResult<T>> ToPagedAsync<T>(this IQueryable<T> q, PageQuery p, CancellationToken ct)
    {
        var total = await q.CountAsync(ct);
        var items = await q.Skip(p.Skip).Take(p.Size).ToListAsync(ct);
        return new PagedResult<T>(items, total, Math.Max(1, p.Page), p.Size);
    }

    /// <summary>Sort by a whitelisted property name (EF.Property).</summary>
    public static IQueryable<T> SortBy<T>(this IQueryable<T> q, string? field, bool desc, string defaultField, params string[] allowed)
    {
        var f = !string.IsNullOrEmpty(field) && allowed.Contains(field, StringComparer.OrdinalIgnoreCase)
            ? allowed.First(a => a.Equals(field, StringComparison.OrdinalIgnoreCase)) : defaultField;
        return desc ? q.OrderByDescending(e => EF.Property<object>(e!, f)) : q.OrderBy(e => EF.Property<object>(e!, f));
    }
}

public static class HttpExtensions
{
    public static Guid RequireUserId(this ICurrentUser u) => u.UserId ?? throw new BusinessException("UNAUTHORIZED", "Chưa đăng nhập", 401);
}
