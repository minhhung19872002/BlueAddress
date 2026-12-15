using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;

namespace BlueAddress.IntegrationTests;

/// <summary>QT-01 Đăng nhập, xác thực.</summary>
[Collection("api")]
public class AuthTests(ApiFactory f)
{
    [Fact]
    public async Task QT01_Login_returns_tokens_and_me_works()
    {
        var c = await f.LoginAsync("diachinh");
        var me = await c.GetFromJsonAsync<JsonElement>("/api/v1/me");
        me.GetProperty("username").GetString().Should().Be("diachinh");
        me.GetProperty("permissions").EnumerateArray().Select(x => x.GetString()).Should().Contain("house.create");
    }

    [Fact]
    public async Task QT01_Wrong_password_does_not_reveal_username_existence()
    {
        var c = f.CreateClient();
        var a = await c.PostAsJsonAsync("/api/v1/auth/login", new { username = "khongtontai", password = "x" });
        var b = await c.PostAsJsonAsync("/api/v1/auth/login", new { username = "kiemtra", password = "SaiMatKhau1" });
        a.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        b.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await a.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString()
            .Should().Be((await b.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
    }

    [Fact]
    public async Task QT01_Refresh_rotation_and_reuse_detection_revokes_family()
    {
        var c = f.CreateClient();
        var login = await (await c.PostAsJsonAsync("/api/v1/auth/login?client=mobile", new { username = "khaosat02", password = ApiFactory.Password })).Content.ReadFromJsonAsync<JsonElement>();
        var rt1 = login.GetProperty("refreshToken").GetString();
        var r2 = await c.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = rt1 });
        r2.StatusCode.Should().Be(HttpStatusCode.OK);
        var rt2 = (await r2.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("refreshToken").GetString();
        rt2.Should().NotBe(rt1);

        // Reuse of rt1 → 401 and whole family revoked, so rt2 no longer works either.
        (await c.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = rt1 })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await c.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = rt2 })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task QT01_Five_wrong_passwords_lock_account_temporarily()
    {
        var admin = await f.LoginAsync("admin");
        var created = await admin.PostAsJsonAsync("/api/v1/users", new { username = "lockme", fullName = "Lock Me", accountLevel = "System", roleIds = Array.Empty<Guid>(), password = "Abcdef12" });
        created.EnsureSuccessStatusCode();
        var c = f.CreateClient();
        for (var i = 0; i < 5; i++) await c.PostAsJsonAsync("/api/v1/auth/login", new { username = "lockme", password = "Wrong1234" });
        var res = await c.PostAsJsonAsync("/api/v1/auth/login", new { username = "lockme", password = "Abcdef12" });
        res.StatusCode.Should().Be((HttpStatusCode)429);
    }

    [Fact]
    public async Task QT01_Password_policy_enforced()
    {
        var c = await f.LoginAsync("thicong01");
        var res = await c.PostAsJsonAsync("/api/v1/auth/change-password", new { oldPassword = ApiFactory.Password, newPassword = "abc" });
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var res2 = await c.PostAsJsonAsync("/api/v1/auth/change-password", new { oldPassword = ApiFactory.Password, newPassword = ApiFactory.Password });
        res2.StatusCode.Should().Be(HttpStatusCode.BadRequest); // same as current
    }

    [Fact]
    public async Task QT05_Permission_denied_returns_403()
    {
        var c = await f.LoginAsync("khaosat01");
        (await c.GetAsync("/api/v1/audit-logs")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await c.PutAsJsonAsync("/api/v1/roles/matrix", Array.Empty<object>())).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task QT05_Permission_matrix_export_excel_and_pdf()
    {
        var c = await f.LoginAsync("admin");
        var x = await c.GetAsync("/api/v1/roles/matrix/export?format=xlsx");
        x.StatusCode.Should().Be(HttpStatusCode.OK);
        var p = await c.GetAsync("/api/v1/roles/matrix/export?format=pdf");
        if (p.Content.Headers.ContentType!.MediaType != "application/pdf") throw new Exception(await p.Content.ReadAsStringAsync());
        p.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
    }

    [Fact]
    public async Task QT07_Audit_log_records_change_with_before_after()
    {
        var c = await f.LoginAsync("admin");
        var dep = await (await c.PostAsJsonAsync("/api/v1/departments", new { name = "Phòng thử nghiệm" })).Content.ReadFromJsonAsync<JsonElement>();
        var id = dep.GetProperty("id").GetString();
        (await c.PutAsJsonAsync($"/api/v1/departments/{id}", new { name = "Phòng đã đổi tên" })).EnsureSuccessStatusCode();
        var logs = await c.GetFromJsonAsync<JsonElement>($"/api/v1/audit-logs?entityId={id}");
        var upd = logs.GetProperty("items").EnumerateArray().First(a => a.GetProperty("action").GetString() == "Update");
        upd.GetProperty("beforeJson").GetString().Should().Contain("Phòng thử nghiệm");
        upd.GetProperty("afterJson").GetString().Should().Contain("Phòng đã đổi tên");
        upd.GetProperty("username").GetString().Should().Be("admin");
    }
}
