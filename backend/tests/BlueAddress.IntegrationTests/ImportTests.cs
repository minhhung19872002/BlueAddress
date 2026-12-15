using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;

namespace BlueAddress.IntegrationTests;

/// <summary>DM-06 nhập dữ liệu ban đầu (CSV, ghép cột tự động, kiểm tra, tệp lỗi, hoàn tác lô) và DM-03 đối soát tên đường.</summary>
[Collection("api")]
public class ImportTests(ApiFactory f)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        var body = await r.Content.ReadAsStringAsync();
        r.IsSuccessStatusCode.Should().BeTrue(body);
        return JsonDocument.Parse(body).RootElement;
    }

    [Fact]
    public async Task DM06_Csv_import_validates_commits_writes_error_file_and_undoes()
    {
        var admin = await f.LoginAsync("admin");
        var st = await Json(await admin.PostAsJsonAsync("/api/v1/streets", new
        {
            code = "T-IMP", name = "Lý Thường Kiệt", type = "Duong", oddSide = "Left", numberingMethod = "Sequential",
            geometry = new { type = "LineString", coordinates = new[] { new[] { 106.4030, 10.5390 }, new[] { 106.4075, 10.5390 } } },
        }, ApiFactory.Json));
        // Semicolon CSV like Excel (vi-VN) exports; CCCD lost its leading zero; lat/lng swapped on one row.
        var csv = string.Join("\r\n",
            "STT;Khu phố;Tên đường;Số nhà;Họ tên chủ hộ;CCCD;SĐT;Kinh độ;Vĩ độ",
            "1;Khu phố 1;Đường Lý Thường Kiệt;21;Trần Văn Một;72200005555;0912 345 678;106,4040;10,5391",
            "2;KP1;ly thuong kiet;23;Lê Thị Hai;;;10.5391;106.4045",
            "3;Khu phố 1;Lý Thường Kiệt;25;Phạm Văn Ba;123;;;",
            "4;Khu phố 1;Đường Không Có;7;Võ Văn Bốn;;;;",
            "5;Khu phố 99;Lý Thường Kiệt;27;Ngô Văn Năm;;;;");
        using var form = new MultipartFormDataContent { { new ByteArrayContent(Encoding.UTF8.GetBytes(csv)), "file", "ho-so.csv" } };
        var up = await Json(await admin.PostAsync("/api/v1/imports", form));
        up.GetProperty("total").GetInt32().Should().Be(5);
        var mapping = up.GetProperty("mapping");
        mapping.GetProperty("street").GetString().Should().Be("Tên đường");
        mapping.GetProperty("ownerName").GetString().Should().Be("Họ tên chủ hộ");
        mapping.GetProperty("ownerIdNumber").GetString().Should().Be("CCCD");
        mapping.GetProperty("lng").GetString().Should().Be("Kinh độ");
        var id = up.GetProperty("id").GetGuid();

        var v = await Json(await admin.PostAsJsonAsync($"/api/v1/imports/{id}/validate", new { mapping = JsonSerializer.Deserialize<Dictionary<string, string>>(mapping.GetRawText()), options = new { skipDuplicates = true, allowUnknownStreet = true } }));
        v.GetProperty("error").GetInt32().Should().Be(2);   // bad CCCD, unknown hamlet
        v.GetProperty("warning").GetInt32().Should().Be(3); // CCCD 11 digits, swapped coords, unknown street
        v.GetProperty("unknownStreets").GetInt32().Should().Be(1);

        var c = await Json(await admin.PostAsync($"/api/v1/imports/{id}/commit", null));
        c.GetProperty("imported").GetInt32().Should().Be(3);
        c.GetProperty("hasErrorFile").GetBoolean().Should().BeTrue();
        (await admin.GetAsync($"/api/v1/imports/{id}/errors.xlsx")).StatusCode.Should().Be(HttpStatusCode.OK);

        var list = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/houses?importBatchId={id}&pageSize=10");
        list.GetProperty("total").GetInt32().Should().Be(3);
        var first = list.GetProperty("items").EnumerateArray().First(h => h.GetProperty("currentNumber").GetString() == "21");
        var pii = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/houses/{first.GetProperty("id").GetGuid()}/pii");
        pii.GetProperty("ownerIdNumber").GetString().Should().Be("072200005555");
        pii.GetProperty("ownerPhone").GetString().Should().Be("0912345678");

        // DM-03: the unknown street shows up for reconciliation; assigning it links the house and stores an alias.
        var un = await admin.GetFromJsonAsync<JsonElement>("/api/v1/imports/unmatched-streets");
        var row = un.EnumerateArray().First(u => u.GetProperty("names")[0].GetString() == "Đường Không Có");
        (await admin.PostAsJsonAsync("/api/v1/imports/reconcile-streets", new { names = new[] { "Đường Không Có" }, streetId = st.GetProperty("id").GetGuid() })).EnsureSuccessStatusCode();
        var after = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/houses?importBatchId={id}&streetId={st.GetProperty("id").GetGuid()}&pageSize=10");
        after.GetProperty("total").GetInt32().Should().Be(3);
        row.GetProperty("count").GetInt32().Should().Be(1);

        // Undo needs a reason, then removes every house of the batch.
        (await admin.PostAsJsonAsync($"/api/v1/imports/{id}/undo", new { reason = "" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var u = await Json(await admin.PostAsJsonAsync($"/api/v1/imports/{id}/undo", new { reason = "Nhập nhầm tệp", force = true }));
        u.GetProperty("removed").GetInt32().Should().Be(3);
        (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/houses?importBatchId={id}")).GetProperty("total").GetInt32().Should().Be(0);
    }

    [Fact]
    public async Task DM06_Surveyor_cannot_import()
    {
        var c = await f.LoginAsync("khaosat01");
        using var form = new MultipartFormDataContent { { new ByteArrayContent("a,b\n1,2"u8.ToArray()), "file", "x.csv" } };
        (await c.PostAsync("/api/v1/imports", form)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
