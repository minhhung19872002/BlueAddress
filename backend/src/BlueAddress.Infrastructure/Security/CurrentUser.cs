using System.Security.Claims;
using BlueAddress.Application.Common;
using BlueAddress.Domain;
using Microsoft.AspNetCore.Http;

namespace BlueAddress.Infrastructure.Security;

/// <summary>ICurrentUser from JWT claims. Without HttpContext (Hangfire jobs, seeding) it represents the system process.</summary>
public class CurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private ClaimsPrincipal? P => accessor.HttpContext?.User;
    private string? C(string type) => P?.FindFirst(type)?.Value;

    public Guid? UserId => Guid.TryParse(C("sub") ?? C(ClaimTypes.NameIdentifier), out var g) ? g : null;
    public string? Username => C(ClaimNames.Username) ?? (accessor.HttpContext is null ? "system" : null);
    public string? FullName => C(ClaimNames.Name);
    public bool IsAuthenticated => P?.Identity?.IsAuthenticated == true && UserId is not null;
    public AccountLevel? Level => Enum.TryParse<AccountLevel>(C(ClaimNames.Level), out var l) ? l : null;
    public Guid? CommuneId => Guid.TryParse(C(ClaimNames.Commune), out var g) ? g : null;
    public Guid? HamletId => Guid.TryParse(C(ClaimNames.Hamlet), out var g) ? g : null;

    private IReadOnlySet<string>? _perms;
    public IReadOnlySet<string> Permissions => _perms ??= P?.FindAll(ClaimNames.Perm).Select(c => c.Value).ToHashSet() ?? [];
    public bool Has(string permission) => Permissions.Contains(permission);

    public string? Ip
    {
        get
        {
            var ctx = accessor.HttpContext;
            if (ctx is null) return null;
            return ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        }
    }

    public string? UserAgent => accessor.HttpContext?.Request.Headers.UserAgent.ToString();

    public bool ScopeUnresolved => Level switch
    {
        AccountLevel.System => false,
        AccountLevel.Commune => CommuneId is null,
        AccountLevel.Hamlet => CommuneId is null || HamletId is null,
        _ => true,
    };
}
