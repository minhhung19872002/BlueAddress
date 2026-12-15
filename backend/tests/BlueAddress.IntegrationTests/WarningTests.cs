using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;

namespace BlueAddress.IntegrationTests;

/// <summary>§9 kiểm tra quy tắc: trùng số, sai chẵn/lẻ; tự đóng cảnh báo khi đã sửa; bỏ qua cần lý do.</summary>
[Collection("api")]
public class WarningTests(ApiFactory f)
{
    [Fact]
    public async Task S9_Rule_check_flags_duplicate_and_parity_then_auto_resolves()
    {
        var admin = await f.LoginAsync("admin");
        var units = await admin.GetFromJsonAsync<JsonElement>("/api/v1/admin-units");
        var kp1 = units.EnumerateArray().First(u => u.GetProperty("code").GetString() == "TANAN-KP1").GetProperty("id").GetGuid();
        var st = (await (await admin.PostAsJsonAsync("/api/v1/streets", new
        {
            code = "T-RULE", name = "Đường Quy Tắc", type = "Duong", oddSide = "Left", numberingMethod = "Sequential",
            geometry = new { type = "LineString", coordinates = new[] { new[] { 106.4030, 10.5380 }, new[] { 106.4075, 10.5380 } } },
        }, ApiFactory.Json)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        async Task<Guid> House(string n, double lat) => (await (await admin.PostAsJsonAsync("/api/v1/houses", new { hamletId = kp1, streetId = st, currentNumber = n, ownerName = "Chủ " + n, lng = 106.4040, lat }, ApiFactory.Json)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var a = await House("31", 10.5381);
        var b = await House("31", 10.5381);   // duplicate
        var c = await House("40", 10.5381);   // even number on the odd (left/north) side

        (await admin.PostAsync("/api/v1/warnings/run", null)).EnsureSuccessStatusCode();
        var w = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/warnings?streetId={st}");
        var items = w.GetProperty("items").EnumerateArray().ToList();
        items.Should().Contain(i => i.GetProperty("type").GetString() == "Duplicate" && i.GetProperty("houseId").GetGuid() == b);
        items.Should().Contain(i => i.GetProperty("type").GetString() == "WrongParity" && i.GetProperty("houseId").GetGuid() == c);

        // Ignoring requires a reason.
        var dupId = items.First(i => i.GetProperty("type").GetString() == "Duplicate").GetProperty("id").GetGuid();
        (await admin.PostAsJsonAsync("/api/v1/warnings/handle", new { ids = new[] { dupId }, status = "Ignored" }, ApiFactory.Json)).IsSuccessStatusCode.Should().BeFalse();

        // Fixing the record closes the warning on the next run.
        (await admin.PostAsJsonAsync("/api/v1/houses/delete", new { ids = new[] { b }, reason = "Hồ sơ trùng" }, ApiFactory.Json)).EnsureSuccessStatusCode();
        (await admin.PostAsync("/api/v1/warnings/run", null)).EnsureSuccessStatusCode();
        var after = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/warnings?streetId={st}");
        after.GetProperty("items").EnumerateArray().Should().NotContain(i => i.GetProperty("type").GetString() == "Duplicate");
        a.Should().NotBeEmpty();
    }
}
