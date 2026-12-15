using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;

namespace BlueAddress.IntegrationTests;

/// <summary>HC-01..03 hồ sơ hành chính, giấy chứng nhận + ký số; CK-01 cổng công khai, phản ánh và tra cứu kết quả.</summary>
[Collection("api")]
public class DossierTests(ApiFactory f)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        var body = await r.Content.ReadAsStringAsync();
        r.IsSuccessStatusCode.Should().BeTrue(body);
        return body.Length == 0 ? default : JsonDocument.Parse(body).RootElement;
    }

    private static async Task<Guid> HouseAsync(HttpClient cad, string number, string ownerName = "Trần Thị Bí Mật", string phone = "0912345678", string idNo = "072099001234")
    {
        var units = await cad.GetFromJsonAsync<JsonElement>("/api/v1/admin-units");
        var kp1 = units.EnumerateArray().First(u => u.GetProperty("code").GetString() == "TANAN-KP1").GetProperty("id").GetGuid();
        var code = "HC" + Random.Shared.Next(10000, 99999);
        var st = (await Json(await cad.PostAsJsonAsync("/api/v1/streets", new
        {
            code, name = "Đường Thử " + code, type = "Duong", oddSide = "Left", numberingMethod = "Sequential",
            geometry = new { type = "LineString", coordinates = new[] { new[] { 106.4205, 10.5415 }, new[] { 106.4235, 10.5415 } } },
        }, ApiFactory.Json))).GetProperty("id").GetGuid();
        return (await Json(await cad.PostAsJsonAsync("/api/v1/houses", new
        {
            hamletId = kp1, streetId = st, currentNumber = number, ownerName, ownerPhone = phone, ownerIdNumber = idNo, notes = "Ghi chú nội bộ không công khai", lng = 106.4210, lat = 10.5416,
        }, ApiFactory.Json))).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task HC01_03_full_flow_certificate_and_demo_signature()
    {
        var cad = await f.LoginAsync("diachinh");    // receive, assign, process
        var leader = await f.LoginAsync("lanhdao");  // approve, sign, reopen
        var surveyor = await f.LoginAsync("khaosat01");
        var house = await HouseAsync(cad, "27");
        var me = await cad.GetFromJsonAsync<JsonElement>("/api/v1/me");
        var cadId = me.GetProperty("id").GetGuid();

        // HC-01: number HS-YYYY-nnnnnn + tracking code + receipt.
        var created = await Json(await cad.PostAsJsonAsync("/api/v1/dossiers", new
        {
            requestType = "NewNumber", channel = "Direct", applicantName = "Lê Văn Đề Nghị", applicantPhone = "0987 654 321", applicantIdNumber = "072088009999",
            applicantAddress = "Tổ 3, khu phố 1", content = "Đề nghị cấp số nhà mới",
        }, ApiFactory.Json));
        var id = created.GetProperty("id").GetGuid();
        created.GetProperty("dossierNo").GetString().Should().MatchRegex(@"^HS-\d{4}-\d{6}$");
        var tracking = created.GetProperty("trackingCode").GetString()!;
        var receipt = await cad.GetAsync($"/api/v1/dossiers/{id}/receipt.pdf");
        (await receipt.Content.ReadAsByteArrayAsync())[..4].Should().Equal("%PDF"u8.ToArray());

        // Surveyor has no dossier permission.
        (await surveyor.GetAsync($"/api/v1/dossiers/{id}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Attachment (HC-03).
        using (var form = new MultipartFormDataContent())
        {
            form.Add(new ByteArrayContent("%PDF-1.4 test"u8.ToArray()), "file", "don-de-nghi.pdf");
            form.Add(new StringContent("Đơn đề nghị"), "docType");
            await Json(await cad.PostAsync($"/api/v1/dossiers/{id}/attachments", form));
        }

        // HC-02: Assign requires a handler.
        (await cad.PostAsJsonAsync($"/api/v1/dossiers/{id}/advance", new { note = "x" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await Json(await cad.PostAsJsonAsync($"/api/v1/dossiers/{id}/advance", new { nextAssigneeId = cadId }));
        // Appraise requires a linked house record.
        (await cad.PostAsJsonAsync($"/api/v1/dossiers/{id}/advance", new { note = "Đủ điều kiện" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await Json(await cad.PostAsJsonAsync($"/api/v1/dossiers/{id}/link-house", new { houseId = house }));
        await Json(await cad.PostAsJsonAsync($"/api/v1/dossiers/{id}/advance", new { note = "Đủ điều kiện" }));
        // Survey: create a mobile task, then skip is refused without a reason.
        var surveyorId = (await surveyor.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("id").GetGuid();
        var task = await Json(await cad.PostAsJsonAsync($"/api/v1/dossiers/{id}/survey-task", new { assigneeUserId = surveyorId }));
        var myTasks = await surveyor.GetFromJsonAsync<JsonElement>("/api/v1/tasks?mine=true");
        myTasks.EnumerateArray().Should().Contain(t => t.GetProperty("id").GetString() == task.GetProperty("id").GetString());
        (await cad.PostAsJsonAsync($"/api/v1/dossiers/{id}/advance", new { skip = true })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await Json(await cad.PostAsJsonAsync($"/api/v1/dossiers/{id}/advance", new { skip = true, note = "Đã khảo sát trực tiếp khi thẩm định" }));
        // ApproveNumber: cadastral officer cannot approve; leader can.
        (await cad.PostAsJsonAsync($"/api/v1/dossiers/{id}/advance", new { note = "Duyệt" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await Json(await leader.PostAsJsonAsync($"/api/v1/dossiers/{id}/advance", new { note = "Đồng ý cấp số 27", nextAssigneeId = cadId }));
        await Json(await cad.PostAsJsonAsync($"/api/v1/dossiers/{id}/advance", new { skip = true, note = "Biển cấp theo đợt chung" }));

        // Certificate + demo signature + verification.
        var cert = await Json(await cad.PostAsync($"/api/v1/dossiers/{id}/certificate", null));
        cert.GetProperty("certificateNo").GetString().Should().NotBeNullOrEmpty();
        (await cad.PostAsync($"/api/v1/dossiers/{id}/sign?provider=demo", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await Json(await leader.PostAsync($"/api/v1/dossiers/{id}/sign?provider=demo", null));
        var v = await Json(await leader.GetAsync($"/api/v1/dossiers/{id}/signature"));
        v.GetProperty("hasSignature").GetBoolean().Should().BeTrue();
        v.GetProperty("isValid").GetBoolean().Should().BeTrue(v.GetProperty("message").GetString());
        (await leader.PostAsync($"/api/v1/dossiers/{id}/sign?provider=remote", null)).StatusCode.Should().Be(HttpStatusCode.Conflict); // remote not configured

        // (a) Upload: a tampered signed PDF is rejected; the genuine one is accepted.
        var signed = await (await leader.GetAsync($"/api/v1/dossiers/{id}/certificate.pdf?signed=true")).Content.ReadAsByteArrayAsync();
        var tampered = (byte[])signed.Clone();
        var idx = Encoding.Latin1.GetString(tampered).IndexOf("Lê", StringComparison.Ordinal);
        var pos = idx > 0 ? idx : 200;
        tampered[pos] ^= 0x01;
        async Task<HttpResponseMessage> Upload(byte[] bytes)
        {
            using var form = new MultipartFormDataContent { { new ByteArrayContent(bytes), "file", "signed.pdf" } };
            return await leader.PostAsync($"/api/v1/dossiers/{id}/signed-upload", form);
        }
        (await Upload(tampered)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var unsigned = await (await leader.GetAsync($"/api/v1/dossiers/{id}/certificate.pdf")).Content.ReadAsByteArrayAsync();
        (await Upload(unsigned)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Json(await Upload(signed))).GetProperty("isValid").GetBoolean().Should().BeTrue();

        // Return → completed; public tracking shows the result without personal data.
        await Json(await cad.PostAsJsonAsync($"/api/v1/dossiers/{id}/advance", new { note = "Đã trả giấy chứng nhận" }));
        var anon = f.CreateClient();
        var track = await anon.GetAsync($"/api/v1/public/track/{tracking}");
        var trackBody = await track.Content.ReadAsStringAsync();
        track.StatusCode.Should().Be(HttpStatusCode.OK, trackBody);
        trackBody.Should().Contain("Completed").And.NotContain("Lê Văn Đề Nghị").And.NotContain("0987").And.NotContain("072088");

        // Reopen needs dossier.reopen and a reason.
        (await cad.PostAsJsonAsync($"/api/v1/dossiers/{id}/reopen", new { reason = "x" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await leader.PostAsJsonAsync($"/api/v1/dossiers/{id}/reopen", new { reason = "" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var re = await Json(await leader.PostAsJsonAsync($"/api/v1/dossiers/{id}/reopen", new { reason = "Người dân đề nghị sửa tên" }));
        re.GetProperty("currentStep").GetString().Should().Be("Appraise");
        var detail = await Json(await cad.GetAsync($"/api/v1/dossiers/{id}"));
        detail.GetProperty("applicantPhone").GetString().Should().NotContain("654"); // PII masked
        detail.GetProperty("steps").GetArrayLength().Should().BeGreaterThanOrEqualTo(8);
    }

    [Fact]
    public async Task HC02_reject_requires_reason_and_list_flags_overdue()
    {
        var cad = await f.LoginAsync("diachinh");
        var d = await Json(await cad.PostAsJsonAsync("/api/v1/dossiers", new { requestType = "Confirm", channel = "Portal", applicantName = "Phạm Từ Chối" }, ApiFactory.Json));
        var id = d.GetProperty("id").GetGuid();
        (await cad.PostAsJsonAsync($"/api/v1/dossiers/{id}/reject", new { reason = "" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Json(await cad.PostAsJsonAsync($"/api/v1/dossiers/{id}/reject", new { reason = "Không thuộc địa bàn" }))).GetProperty("status").GetString().Should().Be("Rejected");
        (await cad.PostAsJsonAsync($"/api/v1/dossiers/{id}/advance", new { note = "x" })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        var d2 = await Json(await cad.PostAsJsonAsync("/api/v1/dossiers", new { requestType = "Reissue", channel = "Direct", applicantName = "Hồ Sơ Trễ" }, ApiFactory.Json));
        await f.ExecSqlAsync($"UPDATE admin_dossiers SET due_date = now() - interval '1 day' WHERE id = '{d2.GetProperty("id").GetGuid()}'");
        var list = await Json(await cad.GetAsync("/api/v1/dossiers?due=overdue&pageSize=100"));
        list.GetProperty("items").EnumerateArray().Should().Contain(x => x.GetProperty("id").GetString() == d2.GetProperty("id").GetString() && x.GetProperty("dueState").GetString() == "overdue");
    }

    [Fact]
    public async Task CK01_public_qr_never_returns_personal_or_internal_fields()
    {
        var cad = await f.LoginAsync("diachinh");
        var house = await HouseAsync(cad, "88", "Nguyễn Riêng Tư", "0909111222", "079123456789");
        var token = (await cad.GetFromJsonAsync<JsonElement>($"/api/v1/houses/{house}")).GetProperty("qrToken").GetString();
        var anon = f.CreateClient();
        var r = await anon.GetAsync($"/api/v1/public/q/{token}");
        var body = await r.Content.ReadAsStringAsync();
        r.StatusCode.Should().Be(HttpStatusCode.OK, body);
        r.Headers.GetValues("X-Robots-Tag").Single().Should().Contain("noindex");
        var json = JsonDocument.Parse(body).RootElement;
        json.GetProperty("number").GetString().Should().Be("88");
        json.GetProperty("street").GetString().Should().StartWith("Đường Thử");
        json.GetProperty("lat").GetDouble().Should().BeApproximately(10.5416, 1e-4);
        var props = json.EnumerateObject().Select(p => p.Name.ToLowerInvariant()).ToList();
        props.Should().BeEquivalentTo("token", "number", "street", "hamlet", "commune", "province", "address", "lng", "lat");
        foreach (var secret in new[] { "Nguyễn Riêng Tư", "0909111222", "079123456789", "Ghi chú nội bộ", "owner", "phone", "idNumber", "notes", "history", "houseCode" })
            body.Should().NotContain(secret);

        // Address search: "88 Đường Thử …" → same public DTO only.
        var street = json.GetProperty("street").GetString()!;
        var s = await anon.GetAsync($"/api/v1/public/search?q={Uri.EscapeDataString("88 " + street.Replace("Đường ", ""))}");
        var sBody = await s.Content.ReadAsStringAsync();
        s.StatusCode.Should().Be(HttpStatusCode.OK);
        sBody.Should().Contain(token!).And.NotContain("Nguyễn Riêng Tư").And.NotContain("0909");

        (await anon.GetAsync("/api/v1/public/q/khong-ton-tai")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Citizen_feedback_with_captcha_tracking_and_handling()
    {
        var anon = f.CreateClient();
        async Task<(string token, int answer)> Captcha()
        {
            var c = await anon.GetFromJsonAsync<JsonElement>("/api/v1/public/captcha");
            var q = c.GetProperty("question").GetString()!.Replace("= ?", "").Trim().Split(' ');
            var ans = q[1] == "+" ? int.Parse(q[0]) + int.Parse(q[2]) : int.Parse(q[0]) - int.Parse(q[2]);
            return (c.GetProperty("token").GetString()!, ans);
        }
        MultipartFormDataContent Form(string token, string answer, string content = "Biển số nhà bị hỏng, không đọc được số")
        {
            var form = new MultipartFormDataContent
            {
                { new StringContent("DamagedPlate"), "type" }, { new StringContent(content), "content" }, { new StringContent("0911 222 333"), "contactPhone" },
                { new StringContent("Hẻm 5 đường Thử"), "addressText" }, { new StringContent(token), "captchaToken" }, { new StringContent(answer), "captchaAnswer" },
            };
            form.Add(new ByteArrayContent(TestImages.Jpeg()), "photo", "anh.jpg");
            return form;
        }

        var (tok, ans) = await Captcha();
        (await anon.PostAsync("/api/v1/public/feedback", Form(tok, (ans + 1).ToString()))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (tok, ans) = await Captcha();
        var ok = await Json(await anon.PostAsync("/api/v1/public/feedback", Form(tok, ans.ToString())));
        var code = ok.GetProperty("trackingCode").GetString()!;
        code.Should().StartWith("PA");
        // Captcha is single use.
        (await anon.PostAsync("/api/v1/public/feedback", Form(tok, ans.ToString()))).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var t1 = await Json(await anon.GetAsync($"/api/v1/public/track/{code}"));
        t1.GetProperty("status").GetString().Should().Be("New");

        var cad = await f.LoginAsync("diachinh");
        var list = await Json(await cad.GetAsync("/api/v1/feedback?status=New&pageSize=100"));
        var item = list.GetProperty("items").EnumerateArray().First(x => x.GetProperty("trackingCode").GetString() == code);
        var fid = item.GetProperty("id").GetGuid();
        var detail = await Json(await cad.GetAsync($"/api/v1/feedback/{fid}"));
        detail.GetProperty("contactPhone").GetString().Should().NotBe("0911222333"); // masked
        (await cad.GetAsync($"/api/v1/feedback/{fid}/photo")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await cad.PostAsJsonAsync($"/api/v1/feedback/{fid}/handle", new { status = "Resolved" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await Json(await cad.PostAsJsonAsync($"/api/v1/feedback/{fid}/handle", new { status = "Resolved", response = "Đã thay biển mới ngày 20/12" }));
        var t2 = await Json(await anon.GetAsync($"/api/v1/public/track/{code}"));
        t2.GetProperty("status").GetString().Should().Be("Resolved");
        t2.GetProperty("result").GetString().Should().Contain("thay biển");

        var surveyor = await f.LoginAsync("khaosat01");
        (await surveyor.GetAsync("/api/v1/feedback")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
