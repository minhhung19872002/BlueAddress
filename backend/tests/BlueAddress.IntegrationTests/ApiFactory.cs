using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;

namespace BlueAddress.IntegrationTests;

/// <summary>Boots the real API against a real PostGIS container (Testcontainers).</summary>
public class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _pg = new PostgreSqlBuilder("postgis/postgis:16-3.4")
        .WithDatabase("blueaddress").WithUsername("ba").WithPassword("ba").Build();

    public const string Password = "BlueAddress@2026";
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", _pg.GetConnectionString());
        builder.UseSetting("Storage:Provider", "local");
        builder.UseSetting("Storage:LocalRoot", Path.Combine(Path.GetTempPath(), "ba-it-" + Guid.NewGuid().ToString("N")));
        builder.UseSetting("Jobs:Enabled", "false");
        builder.UseSetting("Seed:Demo", "false");
        builder.UseSetting("Jwt:SigningKey", "integration-test-signing-key-0123456789abcdef");
        builder.UseSetting("Security:PiiKey", "integration-test-pii-key-0123456789abcdef");
        builder.UseSetting("RateLimit:LoginPerMinute", "1000");
        builder.UseSetting("RateLimit:SubmitPerHour", "1000");
        builder.UseSetting("Routing:OsrmUrl", "http://127.0.0.1:9/");
        // §17.5: pg_dump / pg_restore run inside the PostGIS test container.
        builder.UseSetting("Backup:Dir", Path.Combine(Path.GetTempPath(), "ba-it-backups-" + Guid.NewGuid().ToString("N")));
        builder.UseSetting("Backup:DockerContainer", _pg.Id);
    }

    public async Task InitializeAsync()
    {
        await _pg.StartAsync();
        _ = Server; // trigger startup (migrate + seed)
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _pg.DisposeAsync();
    }

    public async Task ExecSqlAsync(string sql)
    {
        await using var conn = new Npgsql.NpgsqlConnection(_pg.GetConnectionString());
        await conn.OpenAsync();
        await using var cmd = new Npgsql.NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<HttpClient> LoginAsync(string username, string password = Password)
    {
        var c = CreateClient();
        var res = await c.PostAsJsonAsync("/api/v1/auth/login?client=mobile", new { username, password });
        res.EnsureSuccessStatusCode();
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.GetProperty("accessToken").GetString());
        return c;
    }
}

[CollectionDefinition("api")]
public class ApiCollection : ICollectionFixture<ApiFactory>;
