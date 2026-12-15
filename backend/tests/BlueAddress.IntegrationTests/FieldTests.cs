using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;

namespace BlueAddress.IntegrationTests;

/// <summary>KS-01..05 khảo sát, TC-01..03 thi công, BS-01..04 biển số.</summary>
[Collection("api")]
public class FieldTests(ApiFactory f)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        var body = await r.Content.ReadAsStringAsync();
        r.IsSuccessStatusCode.Should().BeTrue(body);
        return body.Length == 0 ? default : JsonDocument.Parse(body).RootElement;
    }

    private static readonly double[][] Box = [[106.4300, 10.5500], [106.4340, 10.5500], [106.4340, 10.5530], [106.4300, 10.5530], [106.4300, 10.5500]];

    private async Task<(Guid kp1, Guid street)> SetupAsync(HttpClient admin, string code)
    {
        var units = await admin.GetFromJsonAsync<JsonElement>("/api/v1/admin-units");
        var kp1 = units.EnumerateArray().First(u => u.GetProperty("code").GetString() == "TANAN-KP1").GetProperty("id").GetGuid();
        var st = (await Json(await admin.PostAsJsonAsync("/api/v1/streets", new
        {
            code, name = "Đường " + code, type = "Duong", oddSide = "Left", numberingMethod = "Sequential",
            geometry = new { type = "LineString", coordinates = new[] { new[] { 106.4305, 10.5515 }, new[] { 106.4335, 10.5515 } } },
        }, ApiFactory.Json))).GetProperty("id").GetGuid();
        return (kp1, st);
    }

    private static async Task<JsonElement> Task(HttpClient c, Guid id) => await c.GetFromJsonAsync<JsonElement>($"/api/v1/tasks/{id}");

    [Fact]
    public async Task KS01_05_Survey_campaign_task_acceptance_and_stats()
    {
        var admin = await f.LoginAsync("admin");
        var cad = await f.LoginAsync("diachinh");
        var surveyor = await f.LoginAsync("khaosat01");
        var checker = await f.LoginAsync("kiemtra");
        var (kp1, st) = await SetupAsync(admin, "T-KS");

        // KS-01: campaign, zone polygon, streets inside the polygon, daily plan
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        var cid = (await Json(await cad.PostAsJsonAsync("/api/v1/campaigns", new { type = "Survey", name = "Đợt khảo sát thử", startDate = today.AddDays(-3), endDate = today.AddDays(10), plannedHouseCount = 10 }, ApiFactory.Json))).GetProperty("id").GetGuid();
        var inPoly = await Json(await cad.PostAsJsonAsync("/api/v1/campaigns/streets-in-polygon", Box));
        inPoly.EnumerateArray().Select(s => s.GetProperty("id").GetGuid()).Should().Contain(st);
        var zid = (await Json(await cad.PostAsJsonAsync($"/api/v1/campaigns/{cid}/zones", new { name = "Vùng A", polygon = Box, streetIds = new[] { st } }))).GetProperty("id").GetGuid();
        (await cad.PutAsJsonAsync($"/api/v1/campaigns/{cid}/daily-plans", new[] { new { date = today, plannedCount = 4 } })).EnsureSuccessStatusCode();
        var camp = await cad.GetFromJsonAsync<JsonElement>($"/api/v1/campaigns/{cid}");
        camp.GetProperty("zones")[0].GetProperty("streets")[0].GetProperty("id").GetGuid().Should().Be(st);

        // KS-02: assign to the surveyor (an installer cannot take survey tasks)
        var assignees = await cad.GetFromJsonAsync<JsonElement>("/api/v1/campaigns/assignees?type=Survey");
        var surveyorId = assignees.EnumerateArray().First(u => u.GetProperty("username").GetString() == "khaosat01").GetProperty("id").GetGuid();
        var installerId = (await cad.GetFromJsonAsync<JsonElement>("/api/v1/campaigns/assignees?type=Install")).EnumerateArray().First(u => u.GetProperty("username").GetString() == "thicong01").GetProperty("id").GetGuid();
        (await cad.PostAsJsonAsync("/api/v1/tasks", new { campaignId = cid, zoneId = zid, assigneeUserId = installerId, quotaHouses = 2 })).IsSuccessStatusCode.Should().BeFalse();
        var tid = (await Json(await cad.PostAsJsonAsync("/api/v1/tasks", new { campaignId = cid, zoneId = zid, assigneeUserId = surveyorId, quotaHouses = 2, dueDate = today.AddDays(5) }, ApiFactory.Json))).GetProperty("id").GetGuid();
        var mine = await surveyor.GetFromJsonAsync<JsonElement>("/api/v1/tasks?mine=true");
        mine.EnumerateArray().Should().Contain(t => t.GetProperty("id").GetGuid() == tid);

        // KS-03 / DD-04: start → survey houses with taskId → submit
        (await surveyor.PostAsync($"/api/v1/tasks/{tid}/start", null)).EnsureSuccessStatusCode();
        (await surveyor.PostAsync($"/api/v1/tasks/{tid}/start", null)).EnsureSuccessStatusCode(); // idempotent
        async Task<Guid> House(string n, double lng, double acc) => (await Json(await surveyor.PostAsJsonAsync("/api/v1/houses",
            new { hamletId = kp1, streetId = st, currentNumber = n, ownerName = "Hộ khảo sát", lng, lat = 10.5516, locationAccuracyM = acc, taskId = tid, source = "Survey" }, ApiFactory.Json))).GetProperty("id").GetGuid();
        var h1 = await House("1", 106.4310, 5);
        var h2 = await House("3", 106.4360, 40); // outside the zone, poor GPS
        (await surveyor.PostAsJsonAsync($"/api/v1/tasks/{tid}/submit", new { reason = "Xong vùng A" })).EnsureSuccessStatusCode();
        var t = await Task(checker, tid);
        t.GetProperty("task").GetProperty("status").GetString().Should().Be("Submitted");
        t.GetProperty("task").GetProperty("done").GetInt32().Should().Be(2);
        var hh2 = t.GetProperty("houses").EnumerateArray().First(h => h.GetProperty("houseId").GetGuid() == h2);
        var issues = hh2.GetProperty("issues").EnumerateArray().Select(i => i.GetString()).ToList();
        issues.Should().Contain(i => i!.StartsWith("Thiếu ảnh"));
        issues.Should().Contain(i => i!.StartsWith("GPS sai số"));
        issues.Should().Contain("Vị trí ngoài phân vùng");
        t.GetProperty("events").EnumerateArray().Select(e => e.GetProperty("eventType").GetString()).Should().ContainInOrder("Assigned", "Started", "Submitted");

        // KS-04: resurvey needs a reason; flags the house; task → Redo
        (await checker.PostAsJsonAsync($"/api/v1/tasks/{tid}/review", new { items = new[] { new { houseId = h2, result = "Resurvey" } } }, ApiFactory.Json)).IsSuccessStatusCode.Should().BeFalse();
        var rv = await Json(await checker.PostAsJsonAsync($"/api/v1/tasks/{tid}/review", new
        {
            items = new object[] { new { houseId = h1, result = "Passed" }, new { houseId = h2, result = "Resurvey", note = "Chụp lại ảnh mặt tiền, đo lại vị trí" } },
        }, ApiFactory.Json));
        (rv.GetProperty("passed").GetInt32(), rv.GetProperty("redo").GetInt32()).Should().Be((1, 1));
        (await Task(surveyor, tid)).GetProperty("task").GetProperty("status").GetString().Should().Be("Redo");
        (await checker.PostAsync($"/api/v1/tasks/{tid}/complete", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        var house2 = await surveyor.GetFromJsonAsync<JsonElement>($"/api/v1/houses/{h2}");
        house2.GetProperty("needsResurvey").GetBoolean().Should().BeTrue();

        // HS-10: the surveyor fixes the flagged house → flag cleared, back to pending acceptance
        (await surveyor.PutAsJsonAsync($"/api/v1/houses/{h2}", new { lng = 106.4320, lat = 10.5516, locationAccuracyM = 4.0, version = house2.GetProperty("version").GetUInt32() })).EnsureSuccessStatusCode();
        (await surveyor.GetFromJsonAsync<JsonElement>($"/api/v1/houses/{h2}")).GetProperty("needsResurvey").GetBoolean().Should().BeFalse();
        (await Task(checker, tid)).GetProperty("houses").EnumerateArray().First(h => h.GetProperty("houseId").GetGuid() == h2).GetProperty("result").GetString().Should().Be("Pending");
        (await surveyor.PostAsJsonAsync($"/api/v1/tasks/{tid}/issue", new { reason = "Một hộ vắng nhà" })).EnsureSuccessStatusCode();
        (await surveyor.PostAsJsonAsync($"/api/v1/tasks/{tid}/submit", new { })).EnsureSuccessStatusCode();
        await Json(await checker.PostAsJsonAsync($"/api/v1/tasks/{tid}/review", new { items = new[] { new { houseId = h2, result = "Passed" } } }, ApiFactory.Json));
        (await checker.PostAsync($"/api/v1/tasks/{tid}/complete", null)).EnsureSuccessStatusCode();
        (await Task(surveyor, tid)).GetProperty("task").GetProperty("status").GetString().Should().Be("Completed");

        // KS-05: stats (personal / system) with plan + MA7, and the three Excel templates
        var stats = await surveyor.GetFromJsonAsync<JsonElement>($"/api/v1/field-stats?type=Survey&campaignId={cid}&mine=true");
        stats.GetProperty("total").GetInt32().Should().Be(2);
        stats.GetProperty("passed").GetInt32().Should().Be(2);
        var day = stats.GetProperty("days").EnumerateArray().Last();
        (day.GetProperty("actual").GetInt32(), day.GetProperty("ma7").GetDouble()).Should().Be((2, Math.Round(2 / 7.0, 2)));
        var sys = await cad.GetFromJsonAsync<JsonElement>($"/api/v1/field-stats?type=Survey&campaignId={cid}");
        sys.GetProperty("planned").GetInt32().Should().Be(4);
        sys.GetProperty("byUser")[0].GetProperty("actual").GetInt32().Should().Be(2);
        foreach (var tpl in new[] { "summary", "hamlet", "detail" })
        {
            var x = await cad.GetAsync($"/api/v1/field-stats/export.xlsx?type=Survey&campaignId={cid}&template={tpl}");
            x.EnsureSuccessStatusCode();
            (await x.Content.ReadAsByteArrayAsync()).Take(2).Should().Equal((byte)'P', (byte)'K');
        }
    }

    [Fact]
    public async Task BS01_04_Plate_lifecycle_and_TC_install_task()
    {
        var admin = await f.LoginAsync("admin");
        var cad = await f.LoginAsync("diachinh");
        var installer = await f.LoginAsync("thicong01");
        var checker = await f.LoginAsync("kiemtra");
        var (kp1, st) = await SetupAsync(admin, "T-BS");
        var hid = (await Json(await cad.PostAsJsonAsync("/api/v1/houses", new { hamletId = kp1, streetId = st, currentNumber = "11", ownerName = "Hộ gắn biển", lng = 106.4312, lat = 10.5516 }, ApiFactory.Json))).GetProperty("id").GetGuid();

        // BS-01
        var p1 = (await Json(await cad.PostAsJsonAsync("/api/v1/plates", new { houseId = hid, issueType = "New" }, ApiFactory.Json))).GetProperty("id").GetGuid();
        (await cad.PostAsJsonAsync("/api/v1/plates", new { houseId = hid, issueType = "New" }, ApiFactory.Json)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        var re = await Json(await cad.PostAsJsonAsync("/api/v1/plates", new { houseId = hid, issueType = "Reissue", note = "Biển cũ hỏng" }, ApiFactory.Json));
        var p2 = re.GetProperty("id").GetGuid();
        re.GetProperty("plateNumber").GetString().Should().Be("11/T-BS");
        (await cad.GetFromJsonAsync<JsonElement>($"/api/v1/plates/{p1}")).GetProperty("plate").GetProperty("status").GetString().Should().Be("Revoked");

        // TC-01..02: install campaign → task picks up plates waiting in the zone
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        var cid = (await Json(await cad.PostAsJsonAsync("/api/v1/campaigns", new { type = "Install", name = "Đợt gắn biển thử", startDate = today, endDate = today.AddDays(7) }, ApiFactory.Json))).GetProperty("id").GetGuid();
        var zid = (await Json(await cad.PostAsJsonAsync($"/api/v1/campaigns/{cid}/zones", new { name = "Tuyến T-BS", streetIds = new[] { st } }))).GetProperty("id").GetGuid();
        var installerId = (await cad.GetFromJsonAsync<JsonElement>("/api/v1/campaigns/assignees?type=Install")).EnumerateArray().First(u => u.GetProperty("username").GetString() == "thicong01").GetProperty("id").GetGuid();
        var created = await Json(await cad.PostAsJsonAsync("/api/v1/tasks", new { campaignId = cid, zoneId = zid, assigneeUserId = installerId, quotaHouses = 0 }, ApiFactory.Json));
        created.GetProperty("houses").GetInt32().Should().Be(1);
        var tid = created.GetProperty("id").GetGuid();

        // BS-02 / DD-08: not installed needs a reason; installed with photo, idempotent by clientId
        MultipartFormDataContent Form(bool installed, string? reason, Guid? clientId, bool photo = false)
        {
            var m = new MultipartFormDataContent { { new StringContent(installed ? "true" : "false"), "installed" }, { new StringContent(tid.ToString()), "taskId" },
                { new StringContent("106.4312"), "lng" }, { new StringContent("10.5516"), "lat" } };
            if (reason is not null) m.Add(new StringContent(reason), "reason");
            if (clientId is { } c) m.Add(new StringContent(c.ToString()), "clientId");
            if (photo) m.Add(new ByteArrayContent(TestImages.Jpeg()) { Headers = { ContentType = new("image/jpeg") } }, "file", "bien.jpg");
            return m;
        }
        (await installer.PostAsync($"/api/v1/plates/{p2}/install", Form(false, null, null))).IsSuccessStatusCode.Should().BeFalse();
        (await installer.PostAsync($"/api/v1/plates/{p2}/install", Form(false, "Chủ nhà vắng", null))).EnsureSuccessStatusCode();
        var cidEvent = Guid.CreateVersion7();
        (await installer.PostAsync($"/api/v1/plates/{p2}/install", Form(true, null, cidEvent, photo: true))).EnsureSuccessStatusCode();
        (await installer.PostAsync($"/api/v1/plates/{p2}/install", Form(true, null, cidEvent, photo: true))).EnsureSuccessStatusCode();
        var plate = await cad.GetFromJsonAsync<JsonElement>($"/api/v1/plates/{p2}");
        plate.GetProperty("plate").GetProperty("status").GetString().Should().Be("Installed");
        plate.GetProperty("photos").GetArrayLength().Should().Be(1);
        plate.GetProperty("events").EnumerateArray().Select(e => e.GetProperty("to").GetString()).Should().Equal("Issued", "NotInstalled", "Installed");
        (await Task(installer, tid)).GetProperty("task").GetProperty("done").GetInt32().Should().Be(1);

        // TC-03: redo → plate back to Issued; then pass and complete
        (await installer.PostAsJsonAsync($"/api/v1/tasks/{tid}/submit", new { })).EnsureSuccessStatusCode();
        await Json(await checker.PostAsJsonAsync($"/api/v1/tasks/{tid}/review", new { items = new[] { new { houseId = hid, result = "Resurvey", note = "Biển gắn lệch" } } }, ApiFactory.Json));
        (await cad.GetFromJsonAsync<JsonElement>($"/api/v1/plates/{p2}")).GetProperty("plate").GetProperty("status").GetString().Should().Be("Issued");
        (await installer.PostAsync($"/api/v1/plates/{p2}/install", Form(true, null, Guid.CreateVersion7()))).EnsureSuccessStatusCode();
        await Json(await checker.PostAsJsonAsync($"/api/v1/tasks/{tid}/review", new { items = new[] { new { houseId = hid, result = "Passed" } } }, ApiFactory.Json));
        (await checker.PostAsync($"/api/v1/tasks/{tid}/complete", null)).EnsureSuccessStatusCode();
        var stats = await cad.GetFromJsonAsync<JsonElement>($"/api/v1/field-stats?type=Install&campaignId={cid}");
        stats.GetProperty("total").GetInt32().Should().Be(2); // installed twice (before and after the redo)

        // BS-03: revoke needs a reason
        (await cad.PostAsJsonAsync($"/api/v1/plates/{p2}/revoke", new { reason = "" })).IsSuccessStatusCode.Should().BeFalse();
        (await cad.PostAsJsonAsync($"/api/v1/plates/{p2}/revoke", new { reason = "Nhà giải tỏa", cancel = true })).EnsureSuccessStatusCode();
        (await installer.PostAsync($"/api/v1/plates/{p2}/install", Form(true, null, Guid.CreateVersion7()))).StatusCode.Should().Be(HttpStatusCode.Conflict);
        var list = await cad.GetFromJsonAsync<JsonElement>($"/api/v1/plates?search=11/T-BS");
        list.GetProperty("total").GetInt32().Should().Be(2);
        (await cad.GetAsync("/api/v1/plates/export.xlsx?status=Revoked")).EnsureSuccessStatusCode();
    }
}
