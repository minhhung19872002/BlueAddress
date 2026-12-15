using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BlueAddress.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace BlueAddress.IntegrationTests;

/// <summary>BC-01 dashboard, BC-02 + 6 báo cáo theo tiêu chí, bản đồ (BD-03, BD-05, chỉ đường, xuất lớp), TB-02 nhắc hạn.</summary>
[Collection("api")]
public class ReportTests(ApiFactory f)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        var body = await r.Content.ReadAsStringAsync();
        r.IsSuccessStatusCode.Should().BeTrue(body);
        return JsonDocument.Parse(body).RootElement;
    }

    private async Task<(Guid kp1, Guid street, Guid house)> SeedAsync(HttpClient cad, string code)
    {
        var units = await cad.GetFromJsonAsync<JsonElement>("/api/v1/admin-units");
        var kp1 = units.EnumerateArray().First(u => u.GetProperty("code").GetString() == "TANAN-KP1").GetProperty("id").GetGuid();
        var st = (await Json(await cad.PostAsJsonAsync("/api/v1/streets", new
        {
            code, name = "Đường " + code, type = "Duong", oddSide = "Left", numberingMethod = "Sequential",
            geometry = new { type = "LineString", coordinates = new[] { new[] { 106.4405, 10.5615 }, new[] { 106.4435, 10.5615 } } },
        }, ApiFactory.Json))).GetProperty("id").GetGuid();
        var h = (await Json(await cad.PostAsJsonAsync("/api/v1/houses", new { hamletId = kp1, streetId = st, currentNumber = "1", ownerName = "Hộ báo cáo", lng = 106.4410, lat = 10.5616, householdCount = 2 }, ApiFactory.Json)))
            .GetProperty("id").GetGuid();
        await cad.PostAsJsonAsync("/api/v1/houses", new { hamletId = kp1, streetId = st, ownerName = "Hộ chưa số", lng = 106.4412, lat = 10.5617 }, ApiFactory.Json);
        return (kp1, st, h);
    }

    [Fact]
    public async Task BC01_dashboard_and_reports_with_excel_pdf_export()
    {
        var cad = await f.LoginAsync("diachinh");
        var (kp1, st, _) = await SeedAsync(cad, "BC" + Random.Shared.Next(1000, 9999));

        var d = await Json(await cad.GetAsync("/api/v1/reports/dashboard"));
        d.GetProperty("houses").GetInt32().Should().BeGreaterThanOrEqualTo(2);
        d.GetProperty("hamlets").EnumerateArray().Should().Contain(h => h.GetProperty("id").GetString() == kp1.ToString());
        d.GetProperty("topStreets").GetArrayLength().Should().BeGreaterThan(0);

        foreach (var key in ReportService.Keys)
        {
            var t = await Json(await cad.GetAsync($"/api/v1/reports/{key}?hamletId={kp1}"));
            t.GetProperty("columns").GetArrayLength().Should().BeGreaterThan(1, key);
            var xlsx = await cad.GetAsync($"/api/v1/reports/{key}/export?format=xlsx&hamletId={kp1}");
            xlsx.StatusCode.Should().Be(HttpStatusCode.OK, key);
            (await xlsx.Content.ReadAsByteArrayAsync())[..2].Should().Equal((byte)'P', (byte)'K');
            var pdf = await cad.GetAsync($"/api/v1/reports/{key}/export?format=pdf&hamletId={kp1}");
            pdf.StatusCode.Should().Be(HttpStatusCode.OK, key);
            (await pdf.Content.ReadAsByteArrayAsync())[..4].Should().Equal("%PDF"u8.ToArray());
        }

        // Report 3 lists the new street with 1 numbered + 1 unnumbered house.
        var streets = await Json(await cad.GetAsync($"/api/v1/reports/streets?streetId={st}"));
        var row = streets.GetProperty("rows")[0];
        row[2].GetInt32().Should().Be(2);
        row[3].GetInt32().Should().Be(1);
        row[4].GetInt32().Should().Be(1);

        // BC-02: both houses were created at the ward (not imported).
        var dep = await Json(await cad.GetAsync($"/api/v1/reports/deployment?hamletId={kp1}"));
        dep.GetProperty("sections")[0].GetProperty("rows").GetArrayLength().Should().BeGreaterThan(0);

        (await cad.GetAsync("/api/v1/reports/unknown")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var surveyor = await f.LoginAsync("khaosat01");
        (await surveyor.GetAsync("/api/v1/reports/houses")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task BD03_nearby_route_fallback_zones_and_layer_export()
    {
        var cad = await f.LoginAsync("diachinh");
        var (_, _, house) = await SeedAsync(cad, "BD" + Random.Shared.Next(1000, 9999));

        var near = await Json(await cad.GetAsync("/api/v1/map/nearby?lng=106.4410&lat=10.5616&radius=100"));
        near.EnumerateArray().Should().Contain(x => x.GetProperty("id").GetString() == house.ToString());
        var dists = near.EnumerateArray().Select(x => x.GetProperty("distanceM").GetDouble()).ToList();
        dists.Should().BeInAscendingOrder();
        dists.Should().OnlyContain(x => x <= 100);

        // No OSRM in tests → straight-line fallback, still a usable answer with Vietnamese instructions.
        var route = await Json(await cad.GetAsync("/api/v1/map/route?toLng=106.4410&toLat=10.5616"));
        route.GetProperty("distanceM").GetDouble().Should().BeGreaterThan(0);
        route.GetProperty("steps")[0].GetProperty("instruction").GetString().Should().NotBeNullOrEmpty();
        route.GetProperty("googleMapsUrl").GetString().Should().StartWith("https://www.google.com/maps/dir/");

        (await cad.GetAsync("/api/v1/map/zones")).StatusCode.Should().Be(HttpStatusCode.OK);
        var ch = await Json(await cad.GetAsync("/api/v1/map/choropleth"));
        ch.GetArrayLength().Should().BeGreaterThan(0);

        foreach (var layer in new[] { "houses", "streets", "boundaries", "zones" })
        {
            var gj = await Json(await cad.GetAsync($"/api/v1/map/export?layer={layer}"));
            gj.GetProperty("type").GetString().Should().Be("FeatureCollection");
            var kml = await cad.GetAsync($"/api/v1/map/export?layer={layer}&format=kml");
            (await kml.Content.ReadAsStringAsync()).Should().Contain("<kml");
        }
        (await cad.GetAsync("/api/v1/map/export?layer=xyz")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task TB02_deadline_job_notifies_once_per_day()
    {
        var cad = await f.LoginAsync("diachinh");
        var me = await cad.GetFromJsonAsync<JsonElement>("/api/v1/me");
        var uid = me.GetProperty("id").GetGuid();
        var rem = await Json(await cad.PostAsJsonAsync("/api/v1/reminders", new { userId = uid, content = "Rà soát hồ sơ TB02", dueAt = DateTime.UtcNow.AddHours(-1) }, ApiFactory.Json));
        var link = $"/notifications?reminder={rem.GetProperty("id").GetGuid()}";

        async Task<int> Run()
        {
            using var scope = f.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<DeadlineReminderJob>().RunAsync();
        }
        (await Run()).Should().BeGreaterThan(0);
        await Run(); // second run within 23 h: no duplicate

        var list = await cad.GetFromJsonAsync<JsonElement>("/api/v1/notifications?pageSize=100");
        list.GetProperty("items").EnumerateArray().Count(n => n.GetProperty("link").GetString() == link && n.GetProperty("type").GetString() == "overdue").Should().Be(1);
    }
}
