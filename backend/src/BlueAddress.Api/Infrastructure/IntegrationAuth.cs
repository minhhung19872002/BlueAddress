using System.Diagnostics;
using System.Security.Claims;
using System.Text.Encodings.Web;
using BlueAddress.Domain;
using BlueAddress.Infrastructure.Security;
using BlueAddress.Infrastructure.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace BlueAddress.Api.Infrastructure;

/// <summary>
/// §18 API tích hợp LGSP: authentication by API key (header X-Api-Key: "{clientId}.{secret}")
/// or OAuth2 client-credentials bearer token issued by /api/integration/v1/oauth/token.
/// </summary>
public class IntegrationAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder,
    IntegrationService integration, JwtOptions jwt) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Integration";
    public const string Audience = "BlueAddress.Integration";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var key = Request.Headers["X-Api-Key"].ToString();
        if (!string.IsNullOrEmpty(key))
        {
            var dot = key.IndexOf('.');
            if (dot <= 0) return AuthenticateResult.Fail("Malformed API key");
            var client = await integration.ValidateAsync(key[..dot], key[(dot + 1)..], Context.RequestAborted);
            if (client is null) return AuthenticateResult.Fail("Invalid API key");
            return Success(client.Id, client.ClientId, client.Scopes);
        }
        var auth = Request.Headers.Authorization.ToString();
        if (auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            var result = await new JsonWebTokenHandler { MapInboundClaims = false }.ValidateTokenAsync(auth[7..].Trim(), Parameters(jwt));
            if (!result.IsValid) return AuthenticateResult.Fail(result.Exception?.Message ?? "Invalid token");
            var principal = new ClaimsPrincipal(result.ClaimsIdentity);
            var cid = principal.FindFirst("client_id")?.Value;
            var id = principal.FindFirst("api_client")?.Value;
            if (cid is null || !Guid.TryParse(id, out var gid)) return AuthenticateResult.Fail("Not an integration token");
            if (!await integration.IsActiveAsync(gid, Context.RequestAborted)) return AuthenticateResult.Fail("Client disabled");
            return Success(gid, cid, (principal.FindFirst("scope")?.Value ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        }
        return AuthenticateResult.NoResult();
    }

    private AuthenticateResult Success(Guid id, string clientId, IEnumerable<string> scopes)
    {
        Context.Items["api_client_id"] = id;
        Context.Items["api_client"] = clientId;
        var claims = new List<Claim> { new("client_id", clientId), new("api_client", id.ToString()) };
        claims.AddRange(scopes.Select(s => new Claim("scope", s)));
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName)), SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = 401;
        Response.Headers.WWWAuthenticate = "Bearer realm=\"BlueAddress integration\", ApiKey header=\"X-Api-Key\"";
        return Response.WriteAsJsonAsync(new ProblemDetails { Status = 401, Title = "Thiếu hoặc sai thông tin xác thực (X-Api-Key hoặc Bearer token)", Type = "https://blueaddress.vn/errors/UNAUTHORIZED" });
    }

    public static TokenValidationParameters Parameters(JwtOptions jwt) => new()
    {
        ValidIssuer = jwt.Issuer, ValidAudience = Audience, IssuerSigningKey = AuthService.SigningKey(jwt),
        ValidateIssuer = true, ValidateAudience = true, ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(30),
    };

    public static (string Token, int ExpiresIn) IssueToken(JwtOptions jwt, ApiClient client, IEnumerable<string> scopes)
    {
        const int seconds = 3600;
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer, Audience = Audience, IssuedAt = DateTime.UtcNow, NotBefore = DateTime.UtcNow, Expires = DateTime.UtcNow.AddSeconds(seconds),
            Claims = new Dictionary<string, object> { ["client_id"] = client.ClientId, ["api_client"] = client.Id.ToString(), ["scope"] = string.Join(' ', scopes), ["jti"] = Guid.NewGuid().ToString("N") },
            SigningCredentials = new SigningCredentials(AuthService.SigningKey(jwt), SecurityAlgorithms.HmacSha256),
        });
        return (token, seconds);
    }
}

/// <summary>Requires an integration scope; 403 problem otherwise.</summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public class RequireScopeAttribute(string scope) : Attribute, IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var user = context.HttpContext.User;
        if (user.Identity?.IsAuthenticated != true) return; // [Authorize] produces the 401
        if (!user.FindAll("scope").Any(c => c.Value == scope))
            context.Result = new ObjectResult(new ProblemDetails { Status = 403, Title = $"Khóa API không có phạm vi {scope}", Type = "https://blueaddress.vn/errors/SCOPE_REQUIRED" }) { StatusCode = 403 };
    }
}

/// <summary>§18 call log for every /api/integration request (client, path, status, duration).</summary>
public class IntegrationCallLogMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext ctx, IServiceScopeFactory scopes)
    {
        if (!ctx.Request.Path.StartsWithSegments("/api/integration")) { await next(ctx); return; }
        var sw = Stopwatch.StartNew();
        try { await next(ctx); }
        finally
        {
            try
            {
                using var scope = scopes.CreateScope();
                var svc = scope.ServiceProvider.GetRequiredService<IntegrationService>();
                var path = ctx.Request.Path + ctx.Request.QueryString;
                await svc.LogCallAsync(new ApiCallLog
                {
                    At = DateTime.UtcNow, ApiClientId = ctx.Items["api_client_id"] as Guid?, ClientId = ctx.Items["api_client"] as string,
                    Method = ctx.Request.Method, Path = path.Length > 500 ? path[..500] : path, Status = ctx.Response.StatusCode,
                    DurationMs = (int)sw.ElapsedMilliseconds, Ip = ctx.Connection.RemoteIpAddress?.ToString(),
                }, CancellationToken.None);
            }
            catch (Exception ex) { ctx.RequestServices.GetRequiredService<ILogger<IntegrationCallLogMiddleware>>().LogWarning(ex, "Integration call log failed"); }
        }
    }
}
