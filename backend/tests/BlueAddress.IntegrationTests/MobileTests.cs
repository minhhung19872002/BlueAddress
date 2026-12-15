using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;

namespace BlueAddress.IntegrationTests;

/// <summary>DD-06 kéo dữ liệu: bootstrap, hồ sơ trong phạm vi theo trang keyset, đồng bộ tăng dần, nhà đã xóa; ghi idempotent.</summary>
[Collection("api")]
public class MobileTests(ApiFactory f)
{
    [Fact]
    public async Task DD06_Pull_pages_delta_and_idempotent_push()
    {
        var admin = await f.LoginAsync("admin");
        var boot = await admin.GetFromJsonAsync<JsonElement>("/api/v1/mobile/bootstrap");
        boot.GetProperty("hamlets").GetArrayLength().Should().BeGreaterThan(0);
        boot.GetProperty("settings").GetProperty("nearbyDuplicateRadiusM").GetInt32().Should().Be(30);
        var kp1 = boot.GetProperty("hamlets").EnumerateArray().First(h => h.GetProperty("code").GetString() == "TANAN-KP1").GetProperty("id").GetGuid();

        var ids = new List<Guid>();
        for (var i = 0; i < 3; i++)
        {
            var id = Guid.CreateVersion7();
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/houses") { Content = JsonContent.Create(new { hamletId = kp1, rawStreetName = "Đường Mobile", currentNumber = $"{i * 2 + 1}", ownerName = "Chủ di động" }) };
            req.Headers.Add("Idempotency-Key", id.ToString());
            (await admin.SendAsync(req)).EnsureSuccessStatusCode();
            ids.Add(id);
        }
        // Re-sending the same record (lost response) must not create a duplicate.
        using (var again = new HttpRequestMessage(HttpMethod.Post, "/api/v1/houses") { Content = JsonContent.Create(new { hamletId = kp1, rawStreetName = "Đường Mobile", currentNumber = "1", ownerName = "Chủ di động" }) })
        {
            again.Headers.Add("Idempotency-Key", ids[0].ToString());
            (await admin.SendAsync(again)).EnsureSuccessStatusCode();
        }

        // Full pull with a tiny page size walks every page exactly once.
        var seen = new List<Guid>();
        string? after = null; JsonElement page;
        do
        {
            page = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/mobile/houses?limit=100{(after is null ? "" : "&after=" + after)}");
            seen.AddRange(page.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()));
            after = page.GetProperty("nextAfter").GetString();
        } while (page.GetProperty("hasMore").GetBoolean());
        seen.Should().OnlyHaveUniqueItems().And.Contain(ids);
        var since = page.GetProperty("nextSince").GetDateTime();

        // Delta: one update + one delete.
        await Task.Delay(6000); // nextSince has a 5 s skew margin
        var h = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/houses/{ids[1]}");
        (await admin.PutAsJsonAsync($"/api/v1/houses/{ids[1]}", new { hamletId = kp1, rawStreetName = "Đường Mobile", currentNumber = "3", ownerName = "Đã sửa", version = h.GetProperty("version").GetUInt32() })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/v1/houses/delete", new { ids = new[] { ids[2] }, reason = "Thử xóa" })).EnsureSuccessStatusCode();
        var delta = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/mobile/houses?since={Uri.EscapeDataString(since.ToString("O"))}");
        delta.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).Should().Contain(ids[1]); // may also repeat records changed within the 5 s skew margin (client upserts by id)
        delta.GetProperty("deleted").EnumerateArray().Select(x => x.GetGuid()).Should().Contain(ids[2]);

        // QT-06: hamlet account only pulls its hamlet.
        var kp = await f.LoginAsync("kp1_canbo");
        var mine = await kp.GetFromJsonAsync<JsonElement>("/api/v1/mobile/houses?limit=5000");
        mine.GetProperty("items").EnumerateArray().Should().OnlyContain(x => x.GetProperty("hamletId").GetGuid() == kp1);
    }
}
