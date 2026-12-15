using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;

namespace BlueAddress.IntegrationTests;

/// <summary>Giai đoạn 9: QT-10 giám sát, §18 API tích hợp LGSP, §17.5 sao lưu / phục hồi.</summary>
[Collection("api")]
public class OpsTests(ApiFactory f)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        var body = await r.Content.ReadAsStringAsync();
        r.IsSuccessStatusCode.Should().BeTrue(body);
        return body.Length == 0 ? default : JsonDocument.Parse(body).RootElement;
    }

    [Fact]
    public async Task QT10_status_reports_dependencies_and_telemetry()
    {
        var admin = await f.LoginAsync("admin");
        var status = await Json(await admin.GetAsync("/api/v1/system/status"));
        var checks = status.GetProperty("checks").EnumerateArray().ToDictionary(c => c.GetProperty("key").GetString()!, c => c.GetProperty("status").GetString());
        checks["postgres"].Should().Be("Healthy");
        checks["postgis"].Should().Be("Healthy");
        checks["minio"].Should().Be("Healthy");
        checks["osrm"].Should().Be("Degraded"); // unreachable in tests → straight-line fallback
        checks.Should().ContainKeys("hangfire", "backup", "disk");
        status.GetProperty("database").GetProperty("dbSizeBytes").GetInt64().Should().BeGreaterThan(0);

        var anon = f.CreateClient();
        (await anon.PostAsJsonAsync("/api/v1/telemetry", new[] { new { kind = "error", message = "TypeError: x is undefined", url = "/map" }, new { kind = "mapload", message = (string?)null, url = "/map" } }))
            .IsSuccessStatusCode.Should().BeTrue();
        var tel = await Json(await admin.GetAsync("/api/v1/system/telemetry?days=1"));
        tel.GetProperty("daily")[0].GetProperty("errors").GetInt32().Should().BeGreaterThan(0);
        tel.GetProperty("top").EnumerateArray().Select(t => t.GetProperty("message").GetString()).Should().Contain("TypeError: x is undefined");

        (await (await f.LoginAsync("khaosat01")).GetAsync("/api/v1/system/status")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await anon.GetAsync("/health/ready")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task S18_integration_api_key_oauth_scopes_and_no_pii()
    {
        var admin = await f.LoginAsync("admin");
        var cad = await f.LoginAsync("diachinh");
        // A house with PII to make sure nothing leaks.
        var units = await cad.GetFromJsonAsync<JsonElement>("/api/v1/admin-units");
        var kp1 = units.EnumerateArray().First(u => u.GetProperty("code").GetString() == "TANAN-KP1").GetProperty("id").GetGuid();
        var code = "IT" + Random.Shared.Next(10000, 99999);
        var st = (await Json(await cad.PostAsJsonAsync("/api/v1/streets", new
        {
            code, name = "Đường Tích Hợp " + code, type = "Duong", oddSide = "Left", numberingMethod = "Sequential",
            geometry = new { type = "LineString", coordinates = new[] { new[] { 106.4105, 10.5315 }, new[] { 106.4135, 10.5315 } } },
        }, ApiFactory.Json))).GetProperty("id").GetGuid();
        var house = await Json(await cad.PostAsJsonAsync("/api/v1/houses", new
        {
            hamletId = kp1, streetId = st, currentNumber = "15", ownerName = "Nguyễn Bí Mật", ownerPhone = "0912000111", ownerIdNumber = "072099000111", notes = "Nội bộ", lng = 106.4110, lat = 10.5316,
        }, ApiFactory.Json));
        var houseCode = (await Json(await cad.GetAsync($"/api/v1/houses/{house.GetProperty("id").GetGuid()}"))).GetProperty("houseCode").GetString()!;

        // Admin creates an addresses-only client; the secret is shown once.
        var created = await Json(await admin.PostAsJsonAsync("/api/v1/api-clients", new { name = "LGSP Tây Ninh (thử)", scopes = new[] { "addresses.read" } }));
        var apiKey = created.GetProperty("apiKey").GetString()!;
        var clientId = created.GetProperty("clientId").GetString()!;
        var secret = created.GetProperty("clientSecret").GetString()!;
        (await admin.GetStringAsync("/api/v1/api-clients")).Should().NotContain(secret);

        var anon = f.CreateClient();
        (await anon.GetAsync("/api/integration/v1/addresses")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var user = await f.LoginAsync("admin"); // a user JWT is not an integration credential
        (await user.GetAsync("/api/integration/v1/addresses")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var lgsp = f.CreateClient();
        lgsp.DefaultRequestHeaders.Add("X-Api-Key", apiKey);
        var one = await lgsp.GetStringAsync($"/api/integration/v1/addresses/{houseCode}");
        one.Should().Contain("\"houseNumber\":\"15\"").And.Contain("TANAN-KP1").And.Contain("EPSG:4326");
        foreach (var leak in new[] { "Bí Mật", "0912000111", "072099000111", "Nội bộ", "owner", "phone", "idNumber" }) one.Should().NotContain(leak);
        var page = await Json(await lgsp.GetAsync("/api/integration/v1/addresses?communeCode=TANAN&pageSize=5"));
        page.GetProperty("total").GetInt32().Should().BeGreaterThan(0);
        page.GetProperty("items").GetArrayLength().Should().BeLessThanOrEqualTo(5);
        var lookup = await Json(await lgsp.PostAsJsonAsync("/api/integration/v1/address-lookup", new { address = "15 Đường Tích Hợp " + code }));
        lookup.EnumerateArray().Select(a => a.GetProperty("addressId").GetString()).Should().Contain(houseCode);
        (await lgsp.GetAsync("/api/integration/v1/streets")).StatusCode.Should().Be(HttpStatusCode.Forbidden); // scope missing

        // OAuth2 client credentials.
        var tok = await Json(await anon.PostAsync("/api/integration/v1/oauth/token", new FormUrlEncodedContent(new Dictionary<string, string>
            { ["grant_type"] = "client_credentials", ["client_id"] = clientId, ["client_secret"] = secret })));
        var bearer = f.CreateClient();
        bearer.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tok.GetProperty("access_token").GetString());
        (await bearer.GetAsync($"/api/integration/v1/addresses/{houseCode}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await bearer.GetAsync("/api/v1/houses")).StatusCode.Should().Be(HttpStatusCode.Unauthorized); // not a user token
        (await anon.PostAsync("/api/integration/v1/oauth/token", new FormUrlEncodedContent(new Dictionary<string, string>
            { ["grant_type"] = "client_credentials", ["client_id"] = clientId, ["client_secret"] = "wrong" }))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Disabling the client revokes both credentials immediately; calls are logged.
        var id = created.GetProperty("id").GetGuid();
        (await admin.PutAsJsonAsync($"/api/v1/api-clients/{id}", new { name = "LGSP Tây Ninh (thử)", scopes = new[] { "addresses.read" }, isActive = false })).IsSuccessStatusCode.Should().BeTrue();
        (await lgsp.GetAsync($"/api/integration/v1/addresses/{houseCode}")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await bearer.GetAsync($"/api/integration/v1/addresses/{houseCode}")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var calls = await Json(await admin.GetAsync($"/api/v1/api-clients/calls?clientId={id}"));
        calls.GetProperty("items").EnumerateArray().Select(c => c.GetProperty("status").GetInt32()).Should().Contain([200, 403]);
    }

    [Fact]
    public async Task S17_5_backup_two_step_restore_and_restore_test()
    {
        var admin = await f.LoginAsync("admin");
        (await (await f.LoginAsync("diachinh")).PostAsync("/api/v1/backups", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var b = await Json(await admin.PostAsync("/api/v1/backups", null));
        b.GetProperty("status").GetString().Should().Be("Succeeded", b.GetProperty("message").GetString());
        b.GetProperty("hasDb").GetBoolean().Should().BeTrue();
        var id = b.GetProperty("id").GetGuid();
        var dump = await admin.GetByteArrayAsync($"/api/v1/backups/{id}/download?part=db");
        dump[..5].Should().Equal("PGDMP"u8.ToArray());

        // Change data after the backup; restore must bring the old value back.
        var dept = "Phòng tạo sau sao lưu " + Random.Shared.Next(1000, 9999);
        await Json(await admin.PostAsJsonAsync("/api/v1/departments", new { name = dept }));
        (await admin.GetStringAsync("/api/v1/departments")).Should().Contain(dept);
        var prep = await Json(await admin.PostAsync($"/api/v1/backups/{id}/restore/prepare", null));
        var token = prep.GetProperty("token").GetString();
        (await admin.PostAsJsonAsync($"/api/v1/backups/{id}/restore", new { token, confirmText = "sai tên" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        prep = await Json(await admin.PostAsync($"/api/v1/backups/{id}/restore/prepare", null));
        var restored = await Json(await admin.PostAsJsonAsync($"/api/v1/backups/{id}/restore", new { token = prep.GetProperty("token").GetString(), confirmText = prep.GetProperty("confirmText").GetString() }));
        restored.GetProperty("message").GetString().Should().StartWith("Đã phục hồi");
        // Token is single use.
        (await admin.PostAsJsonAsync($"/api/v1/backups/{id}/restore", new { token = prep.GetProperty("token").GetString(), confirmText = prep.GetProperty("confirmText").GetString() }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        admin = await f.LoginAsync("admin");
        (await admin.GetStringAsync("/api/v1/departments")).Should().NotContain(dept);
        var list = await Json(await admin.GetAsync("/api/v1/backups"));
        var kinds = list.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("kind").GetString()).ToList();
        kinds.Should().Contain(["Manual", "PreRestore"]); // backup_jobs survives the restore

        (await admin.PostAsync("/api/v1/backups/restore-test", null)).IsSuccessStatusCode.Should().BeTrue();
        list = await Json(await admin.GetAsync("/api/v1/backups"));
        list.GetProperty("items").EnumerateArray().First(x => x.GetProperty("lastRestoreTestResult").ValueKind == JsonValueKind.String)
            .GetProperty("lastRestoreTestResult").GetString().Should().StartWith("Thành công");
    }
}
