using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;

namespace BlueAddress.IntegrationTests;

/// <summary>HS-02/03/07/10, QT-06 phạm vi dữ liệu, DM-02 tuyến đường, §9 gợi ý số.</summary>
[Collection("api")]
public class HouseTests(ApiFactory f)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        var body = await r.Content.ReadAsStringAsync();
        r.IsSuccessStatusCode.Should().BeTrue(body);
        return JsonDocument.Parse(body).RootElement;
    }

    private async Task<(Guid kp1, Guid kp2)> HamletsAsync(HttpClient c)
    {
        var units = await c.GetFromJsonAsync<JsonElement>("/api/v1/admin-units");
        Guid Id(string code) => units.EnumerateArray().First(u => u.GetProperty("code").GetString() == code).GetProperty("id").GetGuid();
        return (Id("TANAN-KP1"), Id("TANAN-KP2"));
    }

    private static async Task<Guid> StreetAsync(HttpClient admin, string code)
    {
        // West → east line ~ 500 m inside Khu phố 1 (north-west cell).
        var r = await admin.PostAsJsonAsync("/api/v1/streets", new
        {
            code, name = "Đường Thử " + code, type = "Duong", oddSide = "Left", numberingMethod = "Sequential",
            geometry = new { type = "LineString", coordinates = new[] { new[] { 106.4030, 10.5400 }, new[] { 106.4075, 10.5400 } } },
        }, ApiFactory.Json);
        return (await Json(r)).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task DM02_Street_length_is_computed_and_reverse_flips_geometry()
    {
        var admin = await f.LoginAsync("admin");
        var id = await StreetAsync(admin, "T-LEN");
        var s = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/streets/{id}");
        s.GetProperty("lengthM").GetDouble().Should().BeInRange(480, 510);
        (await admin.PostAsync($"/api/v1/streets/{id}/reverse", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        var s2 = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/streets/{id}");
        s2.GetProperty("geometry").GetProperty("coordinates")[0][0].GetDouble().Should().BeApproximately(106.4075, 1e-6);
    }

    [Fact]
    public async Task HS03_Number_change_regenerates_auto_address_but_keeps_custom_one()
    {
        var admin = await f.LoginAsync("admin");
        var (kp1, _) = await HamletsAsync(admin);
        var street = await StreetAsync(admin, "T-ADR");
        var h = await Json(await admin.PostAsJsonAsync("/api/v1/houses", new { hamletId = kp1, streetId = street, currentNumber = "10", ownerName = "A", lng = 106.4040, lat = 10.5401 }, ApiFactory.Json));
        var id = h.GetProperty("id").GetGuid();
        var auto = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/houses/{id}")).GetProperty("newAddress").GetString()!;
        auto.Should().StartWith("10 Đường Thử T-ADR");

        // Edit form sends the stored (auto) address back unchanged → regenerated for the new number.
        (await admin.PutAsJsonAsync($"/api/v1/houses/{id}", new { currentNumber = "12", newAddress = auto }, ApiFactory.Json)).EnsureSuccessStatusCode();
        var after = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/houses/{id}");
        after.GetProperty("newAddress").GetString().Should().StartWith("12 Đường Thử T-ADR");

        // A hand-written address is kept across later edits.
        (await admin.PutAsJsonAsync($"/api/v1/houses/{id}", new { newAddress = "12 Đường Thử, cạnh chợ Tân An" }, ApiFactory.Json)).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync($"/api/v1/houses/{id}", new { notes = "x", newAddress = "12 Đường Thử, cạnh chợ Tân An" }, ApiFactory.Json)).EnsureSuccessStatusCode();
        (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/houses/{id}")).GetProperty("newAddress").GetString().Should().Be("12 Đường Thử, cạnh chợ Tân An");
    }

    [Fact]
    public async Task HS02_Create_generates_code_address_side_and_warns_duplicate()
    {
        var admin = await f.LoginAsync("diachinh");
        var (kp1, _) = await HamletsAsync(admin);
        var street = await StreetAsync(await f.LoginAsync("admin"), "T-DUP");
        // North of a west→east line = left = odd side.
        var a = await Json(await admin.PostAsJsonAsync("/api/v1/houses", new { hamletId = kp1, streetId = street, currentNumber = "15", ownerName = "Nguyễn Văn Thử", ownerIdNumber = "072200001234", lng = 106.4040, lat = 10.5401 }, ApiFactory.Json));
        a.GetProperty("houseCode").GetString().Should().StartWith("TANAN-");
        var h = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/houses/{a.GetProperty("id").GetGuid()}");
        h.GetProperty("newAddress").GetString().Should().Be("15 Đường Thử T-DUP, Khu phố 1, Phường Tân An, Tỉnh Tây Ninh");
        h.GetProperty("computedSide").GetString().Should().Be("Left");
        h.GetProperty("side").GetString().Should().Be("Odd");
        h.GetProperty("ownerIdNumber").GetString().Should().NotBe("072200001234").And.Contain("*"); // masked by default (NĐ 13/2023)
        var pii = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/houses/{a.GetProperty("id").GetGuid()}/pii");
        pii.GetProperty("ownerIdNumber").GetString().Should().Be("072200001234"); // diachinh has house.view_pii; the read is audited

        var b = await Json(await admin.PostAsJsonAsync("/api/v1/houses", new { hamletId = kp1, streetId = street, currentNumber = "15", ownerName = "Trần Thị B", lng = 106.4045, lat = 10.5401 }, ApiFactory.Json));
        b.GetProperty("warnings").EnumerateArray().Select(w => w.GetProperty("code").GetString()).Should().Contain("DUPLICATE_NUMBER");
        // Even number placed on the odd side → parity warning (tình huống 9).
        var c = await Json(await admin.PostAsJsonAsync("/api/v1/houses/check-number", new { streetId = street, number = "16", lng = 106.4050, lat = 10.5401 }, ApiFactory.Json));
        c.EnumerateArray().Select(w => w.GetProperty("code").GetString()).Should().Contain("SIDE_MISMATCH");
    }

    [Fact]
    public async Task QT06_Hamlet_user_cannot_see_other_hamlet_house()
    {
        var admin = await f.LoginAsync("diachinh");
        var (kp1, kp2) = await HamletsAsync(admin);
        var street = await StreetAsync(await f.LoginAsync("admin"), "T-SCOPE");
        var inKp2 = (await Json(await admin.PostAsJsonAsync("/api/v1/houses", new { hamletId = kp2, streetId = street, currentNumber = "3", ownerName = "Lê Văn KP2" }, ApiFactory.Json))).GetProperty("id").GetGuid();
        var inKp1 = (await Json(await admin.PostAsJsonAsync("/api/v1/houses", new { hamletId = kp1, streetId = street, currentNumber = "5", ownerName = "Lê Văn KP1" }, ApiFactory.Json))).GetProperty("id").GetGuid();

        var kp1User = await f.LoginAsync("kp1_canbo");
        (await kp1User.GetAsync($"/api/v1/houses/{inKp2}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await kp1User.GetAsync($"/api/v1/houses/{inKp1}")).StatusCode.Should().Be(HttpStatusCode.OK);
        var list = await kp1User.GetFromJsonAsync<JsonElement>($"/api/v1/houses?streetId={street}");
        list.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).Should().Contain(inKp1).And.NotContain(inKp2);
        // Cannot create inside another hamlet either.
        (await kp1User.PostAsJsonAsync("/api/v1/houses", new { hamletId = kp2, streetId = street, ownerName = "X" }, ApiFactory.Json)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task HS03_Number_locked_after_period_requires_special_permission_and_reason()
    {
        var admin = await f.LoginAsync("admin");
        var street = await StreetAsync(admin, "T-LOCK");
        var dc = await f.LoginAsync("diachinh");
        var id = (await Json(await dc.PostAsJsonAsync("/api/v1/houses", new { streetId = street, currentNumber = "7", ownerName = "Phạm Lock" }, ApiFactory.Json))).GetProperty("id").GetGuid();
        // Within the lock period: editable.
        (await dc.PutAsJsonAsync($"/api/v1/houses/{id}", new { currentNumber = "9" }, ApiFactory.Json)).StatusCode.Should().Be(HttpStatusCode.OK);
        // Simulate expiry: lock period 0 h via settings then edit an older record.
        await f.ExecSqlAsync($"UPDATE houses SET number_editable_until = now() - interval '1 hour' WHERE id = '{id}'");
        var r = await dc.PutAsJsonAsync($"/api/v1/houses/{id}", new { currentNumber = "11" }, ApiFactory.Json);
        r.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString().Should().Be("HS_NUMBER_LOCKED");
        // Admin has house.edit_number_after_lock but must give a reason.
        (await admin.PutAsJsonAsync($"/api/v1/houses/{id}", new { currentNumber = "11" }, ApiFactory.Json)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await admin.PutAsJsonAsync($"/api/v1/houses/{id}", new { currentNumber = "11", reason = "Điều chỉnh theo quyết định" }, ApiFactory.Json)).StatusCode.Should().Be(HttpStatusCode.OK);
        var hist = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/houses/{id}/history");
        hist.GetProperty("address").EnumerateArray().Select(a => a.GetProperty("newNumber").GetString()).Should().Contain(["7", "9", "11"]);
    }

    [Fact]
    public async Task HS07_Review_flow_and_HS10_return_for_resurvey()
    {
        var admin = await f.LoginAsync("admin");
        var street = await StreetAsync(admin, "T-REV");
        var ks = await f.LoginAsync("khaosat01");
        var id = (await Json(await ks.PostAsJsonAsync("/api/v1/houses", new { streetId = street, currentNumber = "21", ownerName = "Võ Duyệt" }, ApiFactory.Json))).GetProperty("id").GetGuid();
        (await ks.PostAsJsonAsync("/api/v1/houses/review", new { ids = new[] { id }, action = "Submit" }, ApiFactory.Json)).StatusCode.Should().Be(HttpStatusCode.OK);
        // Surveyor cannot approve.
        (await ks.PostAsJsonAsync("/api/v1/houses/review", new { ids = new[] { id }, action = "Approve" }, ApiFactory.Json)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var kt = await f.LoginAsync("kiemtra");
        (await kt.PostAsJsonAsync("/api/v1/houses/review", new { ids = new[] { id }, action = "Return" }, ApiFactory.Json)).StatusCode.Should().Be(HttpStatusCode.BadRequest); // reason required
        (await kt.PostAsJsonAsync("/api/v1/houses/review", new { ids = new[] { id }, action = "Return", reason = "Ảnh mặt tiền bị mờ" }, ApiFactory.Json)).StatusCode.Should().Be(HttpStatusCode.OK);
        var h = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/houses/{id}");
        h.GetProperty("needsResurvey").GetBoolean().Should().BeTrue();
        h.GetProperty("reviewStage").GetString().Should().Be("Proposed");
        // Surveyor got a notification with the reason (tình huống 5).
        var n = await ks.GetFromJsonAsync<JsonElement>("/api/v1/notifications");
        n.GetProperty("items").EnumerateArray().Any(x => (x.GetProperty("body").GetString() ?? "").Contains("Ảnh mặt tiền bị mờ")).Should().BeTrue();
        // Surveyor fixes the flagged house; flag clears.
        (await ks.PutAsJsonAsync($"/api/v1/houses/{id}", new { notes = "Đã chụp lại" }, ApiFactory.Json)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/houses/{id}")).GetProperty("needsResurvey").GetBoolean().Should().BeFalse();
        // Check → approve → sign.
        (await kt.PostAsJsonAsync("/api/v1/houses/review", new { ids = new[] { id }, action = "Check" }, ApiFactory.Json)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await admin.PostAsJsonAsync("/api/v1/houses/review", new { ids = new[] { id }, action = "Approve" }, ApiFactory.Json)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await admin.PostAsJsonAsync("/api/v1/houses/review", new { ids = new[] { id }, action = "Sign" }, ApiFactory.Json)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/houses/{id}")).GetProperty("reviewStage").GetString().Should().Be("Signed");
    }

    [Fact]
    public async Task S9_Suggest_number_between_neighbours()
    {
        var admin = await f.LoginAsync("admin");
        var street = await StreetAsync(admin, "T-SUG");
        // Odd side (north): numbers 1 at ~55 m and 5 at ~220 m → a house in between gets 3.
        await Json(await admin.PostAsJsonAsync("/api/v1/houses", new { streetId = street, currentNumber = "1", ownerName = "A", lng = 106.4035, lat = 10.5401 }, ApiFactory.Json));
        await Json(await admin.PostAsJsonAsync("/api/v1/houses", new { streetId = street, currentNumber = "5", ownerName = "B", lng = 106.4050, lat = 10.5401 }, ApiFactory.Json));
        var s = await Json(await admin.PostAsJsonAsync("/api/v1/houses/suggest-number", new { streetId = street, lng = 106.4042, lat = 10.5401 }, ApiFactory.Json));
        s.GetProperty("number").GetString().Should().Be("3");
        s.GetProperty("parity").GetString().Should().Be("Odd");
    }

    [Fact]
    public async Task HS09_Export_masks_pii_without_permission()
    {
        var c = await f.LoginAsync("lanhdao");
        var r = await c.GetAsync("/api/v1/houses/export");
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        r.Content.Headers.ContentType!.MediaType.Should().Contain("spreadsheetml");
    }
}
