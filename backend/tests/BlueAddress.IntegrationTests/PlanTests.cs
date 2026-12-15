using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;

namespace BlueAddress.IntegrationTests;

/// <summary>PA-01 lập phương án, PA-02 sinh số, PA-03 kiểm tra, PA-04 trình/duyệt (số chính thức, lịch sử, biển số).</summary>
[Collection("api")]
public class PlanTests(ApiFactory f)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        var body = await r.Content.ReadAsStringAsync();
        r.IsSuccessStatusCode.Should().BeTrue(body);
        return body.Length == 0 ? default : JsonDocument.Parse(body).RootElement;
    }

    [Fact]
    public async Task PA01_04_Full_plan_flow()
    {
        var admin = await f.LoginAsync("admin");
        var cad = await f.LoginAsync("diachinh");
        var leader = await f.LoginAsync("lanhdao");
        var units = await admin.GetFromJsonAsync<JsonElement>("/api/v1/admin-units");
        var kp1 = units.EnumerateArray().First(u => u.GetProperty("code").GetString() == "TANAN-KP1").GetProperty("id").GetGuid();
        var st = (await Json(await admin.PostAsJsonAsync("/api/v1/streets", new
        {
            code = "T-PLAN", name = "Đường Phương Án", type = "Duong", oddSide = "Left", numberingMethod = "Sequential",
            geometry = new { type = "LineString", coordinates = new[] { new[] { 106.4030, 10.5370 }, new[] { 106.4075, 10.5370 } } },
        }, ApiFactory.Json))).GetProperty("id").GetGuid();
        // North of the west→east line = left = odd; south = even. Old numbers deliberately messy.
        async Task<Guid> House(string? n, double lng, double lat, bool plate = true) =>
            (await Json(await cad.PostAsJsonAsync("/api/v1/houses", new { hamletId = kp1, streetId = st, currentNumber = n, ownerName = "Chủ hộ", lng, lat, needsPlate = plate }, ApiFactory.Json))).GetProperty("id").GetGuid();
        var l1 = await House("7", 106.4035, 10.5371);
        var l2 = await House(null, 106.4045, 10.5371);
        var l3 = await House("3", 106.4055, 10.5371);
        var r1 = await House("10", 106.4040, 10.5369);
        var r2 = await House(null, 106.4050, 10.5369, plate: false);

        // PA-01
        (await cad.PostAsJsonAsync("/api/v1/plans", new { name = "Sai phạm vi", streetId = st, scope = "Segment", fromChainageM = 100, toChainageM = 50 }, ApiFactory.Json)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var id = (await Json(await cad.PostAsJsonAsync("/api/v1/plans", new { name = "Đánh số lại Đường Phương Án", streetId = st, method = "Sequential", splitOddEven = true }, ApiFactory.Json))).GetProperty("id").GetGuid();

        // PA-02: all houses in scope → generate
        (await Json(await cad.PostAsJsonAsync($"/api/v1/plans/{id}/houses", new { allInScope = true }))).GetProperty("added").GetInt32().Should().Be(5);
        var v = await Json(await cad.PostAsync($"/api/v1/plans/{id}/generate", null));
        v.GetProperty("canSubmit").GetBoolean().Should().BeTrue(v.GetRawText());
        var plan = await cad.GetFromJsonAsync<JsonElement>($"/api/v1/plans/{id}");
        string Num(Guid h) => plan.GetProperty("items").EnumerateArray().First(i => i.GetProperty("houseId").GetGuid() == h).GetProperty("proposedNumber").GetString()!;
        (Num(l1), Num(l2), Num(l3), Num(r1), Num(r2)).Should().Be(("1", "3", "5", "2", "4"));
        plan.GetProperty("items").EnumerateArray().First(i => i.GetProperty("houseId").GetGuid() == l2).GetProperty("diff").GetString().Should().Be("Cấp mới");

        // Manual override to an even number on the odd side → PA-03 blocks submit.
        var itemL3 = plan.GetProperty("items").EnumerateArray().First(i => i.GetProperty("houseId").GetGuid() == l3).GetProperty("id").GetGuid();
        (await cad.PutAsJsonAsync($"/api/v1/plans/{id}/items/{itemL3}", new { proposedNumber = "6" })).EnsureSuccessStatusCode();
        var v2 = await Json(await cad.PostAsync($"/api/v1/plans/{id}/validate", null));
        v2.GetProperty("canSubmit").GetBoolean().Should().BeFalse();
        v2.GetProperty("byCode").GetProperty("WRONG_PARITY").GetInt32().Should().Be(1);
        (await cad.PostAsync($"/api/v1/plans/{id}/submit", null)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await cad.PutAsJsonAsync($"/api/v1/plans/{id}/items/{itemL3}", new { resetOverride = true })).EnsureSuccessStatusCode();
        await Json(await cad.PostAsync($"/api/v1/plans/{id}/generate", null));

        // PA-04: submit; reject needs reason; surveyor cannot approve; leader approves.
        (await cad.PostAsync($"/api/v1/plans/{id}/submit", null)).EnsureSuccessStatusCode();
        (await cad.PostAsync($"/api/v1/plans/{id}/generate", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await leader.PostAsJsonAsync($"/api/v1/plans/{id}/reject", new { reason = "" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await (await f.LoginAsync("khaosat01")).PostAsJsonAsync($"/api/v1/plans/{id}/approve", new { })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var ap = await Json(await leader.PostAsJsonAsync($"/api/v1/plans/{id}/approve", new { decisionNo = "123/QĐ-UBND" }));
        ap.GetProperty("created").GetInt32().Should().Be(2);
        ap.GetProperty("changed").GetInt32().Should().Be(3);
        ap.GetProperty("plates").GetInt32().Should().Be(4); // r2 does not need a plate

        var h = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/houses/{l3}");
        h.GetProperty("currentNumber").GetString().Should().Be("5");
        h.GetProperty("numberStatus").GetString().Should().Be("HasNumber");
        h.GetProperty("newAddress").GetString().Should().StartWith("5 Đường Phương Án");
        var hist = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/houses/{l3}/history");
        hist.GetRawText().Should().Contain("123/QĐ-UBND");
    }
}
