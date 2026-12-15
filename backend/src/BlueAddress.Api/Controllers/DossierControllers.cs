using BlueAddress.Api.Infrastructure;
using BlueAddress.Application.Common;
using BlueAddress.Domain;
using BlueAddress.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BlueAddress.Api.Controllers;

public class AttachmentForm
{
    public IFormFile? File { get; set; }
    public string? DocType { get; set; }
}

public class SignedUploadForm
{
    public IFormFile? File { get; set; }
}

/// <summary>HC-01..03 hồ sơ hành chính, giấy chứng nhận số nhà, ký số.</summary>
[ApiController, Route("api/v1/dossiers")]
public class DossiersController(DossierService svc) : ControllerBase
{
    private static readonly string[] Any = [Perms.DossierReceive, Perms.DossierAssign, Perms.DossierProcess, Perms.DossierApprove, Perms.DossierSign, Perms.DossierReopen];
    private static string Stamp => DateTime.UtcNow.AddHours(7).ToString("yyyyMMdd-HHmm");

    [HttpGet, HasPermission(Perms.DossierReceive, Perms.DossierAssign, Perms.DossierProcess, Perms.DossierApprove, Perms.DossierSign, Perms.DossierReopen)]
    public Task<object> List([FromQuery] DossierQuery listQuery, CancellationToken ct) => svc.ListAsync(listQuery, ct);

    [HttpGet("handlers"), HasPermission(Perms.DossierReceive, Perms.DossierAssign, Perms.DossierProcess, Perms.DossierApprove)]
    public Task<object> Handlers([FromQuery] string perm = Perms.DossierProcess, CancellationToken ct = default)
        => svc.HandlersAsync(perm is Perms.DossierProcess or Perms.DossierApprove or Perms.DossierAssign or Perms.SurveyTaskExecute ? perm : Perms.DossierProcess, ct);

    [HttpGet("{id:guid}"), HasPermission(Perms.DossierReceive, Perms.DossierAssign, Perms.DossierProcess, Perms.DossierApprove, Perms.DossierSign, Perms.DossierReopen)]
    public Task<object> Get(Guid id, CancellationToken ct) => svc.GetAsync(id, ct);

    [HttpPost, HasPermission(Perms.DossierReceive)]
    public Task<object> Create(DossierInput input, CancellationToken ct) => svc.CreateAsync(input, ct);

    [HttpPost("{id:guid}/advance"), HasPermission(Perms.DossierAssign, Perms.DossierProcess, Perms.DossierApprove)]
    public Task<object> Advance(Guid id, AdvanceInput input, CancellationToken ct) => svc.AdvanceAsync(id, input, ct);

    [HttpPost("{id:guid}/assign"), HasPermission(Perms.DossierAssign)]
    public Task<object> Assign(Guid id, AssignBody body, CancellationToken ct) => svc.AssignAsync(id, body, ct);

    [HttpPost("{id:guid}/reject"), HasPermission(Perms.DossierProcess, Perms.DossierApprove)]
    public Task<object> Reject(Guid id, ReasonBody body, CancellationToken ct) => svc.RejectAsync(id, body, ct);

    [HttpPost("{id:guid}/reopen"), HasPermission(Perms.DossierReopen)]
    public Task<object> Reopen(Guid id, ReasonBody body, CancellationToken ct) => svc.ReopenAsync(id, body, ct);

    [HttpPost("{id:guid}/link-house"), HasPermission(Perms.DossierProcess, Perms.DossierReceive)]
    public Task<object> LinkHouse(Guid id, LinkHouseBody body, CancellationToken ct) => svc.LinkHouseAsync(id, body, ct);

    [HttpPost("{id:guid}/notes"), HasPermission(Perms.DossierReceive, Perms.DossierAssign, Perms.DossierProcess, Perms.DossierApprove)]
    public Task<object> Note(Guid id, NoteBody body, CancellationToken ct) => svc.AddNoteAsync(id, body, ct);

    [HttpPost("{id:guid}/survey-task"), HasPermission(Perms.DossierProcess)]
    public Task<object> SurveyTask(Guid id, SurveyTaskBody body, CancellationToken ct) => svc.CreateSurveyTaskAsync(id, body, ct);

    [HttpPost("{id:guid}/attachments"), HasPermission(Perms.DossierProcess, Perms.DossierReceive), RequestSizeLimit(25 * 1024 * 1024)]
    public async Task<object> Attach(Guid id, [FromForm] AttachmentForm form, CancellationToken ct)
    {
        if (form.File is null || form.File.Length == 0) throw new BusinessException("VALIDATION", "Chọn tệp đính kèm");
        await using var s = form.File.OpenReadStream();
        return await svc.AddAttachmentAsync(id, s, form.File.FileName, form.DocType, form.File.Length, ct);
    }

    [HttpGet("{id:guid}/attachments/{attId:guid}"), HasPermission(Perms.DossierReceive, Perms.DossierAssign, Perms.DossierProcess, Perms.DossierApprove, Perms.DossierSign, Perms.DossierReopen)]
    public async Task<IActionResult> Attachment(Guid id, Guid attId, CancellationToken ct)
    {
        var (data, name) = await svc.GetAttachmentAsync(id, attId, ct);
        return File(data, name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? "application/pdf" : "application/octet-stream", name);
    }

    [HttpDelete("{id:guid}/attachments/{attId:guid}"), HasPermission(Perms.DossierProcess, Perms.DossierReceive)]
    public async Task<IActionResult> DeleteAttachment(Guid id, Guid attId, CancellationToken ct)
    {
        await svc.DeleteAttachmentAsync(id, attId, ct);
        return NoContent();
    }

    /// <summary>HC-01 phiếu tiếp nhận có mã tra cứu.</summary>
    [HttpGet("{id:guid}/receipt.pdf"), HasPermission(Perms.DossierReceive, Perms.DossierProcess)]
    public async Task<IActionResult> Receipt(Guid id, CancellationToken ct) => File(await svc.ReceiptAsync(id, ct), "application/pdf", $"phieu-tiep-nhan-{Stamp}.pdf");

    [HttpPost("{id:guid}/certificate"), HasPermission(Perms.DossierProcess, Perms.DossierApprove, Perms.DossierSign)]
    public Task<object> GenerateCertificate(Guid id, CancellationToken ct) => svc.GenerateCertificateAsync(id, ct);

    [HttpGet("{id:guid}/certificate.pdf"), HasPermission(Perms.DossierReceive, Perms.DossierAssign, Perms.DossierProcess, Perms.DossierApprove, Perms.DossierSign, Perms.DossierReopen)]
    public async Task<IActionResult> Certificate(Guid id, [FromQuery] bool signed = false, CancellationToken ct = default)
        => File(await svc.CertificateAsync(id, signed, ct), "application/pdf", $"giay-chung-nhan-so-nha{(signed ? "-da-ky" : "")}-{Stamp}.pdf");

    /// <summary>Ký số phía máy chủ: provider = demo | remote (mặc định theo cấu hình SignatureProvider).</summary>
    [HttpPost("{id:guid}/sign"), HasPermission(Perms.DossierSign)]
    public Task<object> Sign(Guid id, [FromQuery] string? provider, CancellationToken ct) => svc.SignAsync(id, provider, ct);

    /// <summary>Tải lên bản PDF đã ký bằng USB token; chữ ký được kiểm tra trước khi lưu.</summary>
    [HttpPost("{id:guid}/signed-upload"), HasPermission(Perms.DossierSign), RequestSizeLimit(25 * 1024 * 1024)]
    public async Task<SignatureVerification> UploadSigned(Guid id, [FromForm] SignedUploadForm form, CancellationToken ct)
    {
        if (form.File is null || form.File.Length == 0) throw new BusinessException("VALIDATION", "Chọn tệp PDF đã ký");
        await using var s = form.File.OpenReadStream();
        return await svc.UploadSignedAsync(id, s, ct);
    }

    [HttpGet("{id:guid}/signature"), HasPermission(Perms.DossierReceive, Perms.DossierAssign, Perms.DossierProcess, Perms.DossierApprove, Perms.DossierSign, Perms.DossierReopen)]
    public Task<SignatureVerification> Verify(Guid id, CancellationToken ct) => svc.VerifyAsync(id, ct);
}

[ApiController, Route("api/v1/feedback"), HasPermission(Perms.FeedbackHandle)]
public class FeedbackController(FeedbackService svc) : ControllerBase
{
    [HttpGet]
    public Task<object> List([FromQuery] FeedbackQuery listQuery, CancellationToken ct) => svc.ListAsync(listQuery, ct);

    [HttpGet("{id:guid}")]
    public Task<object> Get(Guid id, CancellationToken ct) => svc.GetAsync(id, ct);

    [HttpGet("{id:guid}/photo")]
    public async Task<IActionResult> Photo(Guid id, CancellationToken ct) => File(await svc.PhotoAsync(id, ct), "image/jpeg");

    [HttpPost("{id:guid}/handle")]
    public Task<object> Handle(Guid id, FeedbackHandleBody body, CancellationToken ct) => svc.HandleAsync(id, body, ct);
}

public class FeedbackSubmitForm : FeedbackForm
{
    public IFormFile? Photo { get; set; }
}

/// <summary>
/// Cổng công khai (không đăng nhập). CK-01 /q/{token} chỉ trả DTO <see cref="PublicHouse"/>; tra cứu địa chỉ; gửi phản ánh có CAPTCHA + rate limit;
/// tra cứu kết quả theo mã. Header X-Robots-Tag: noindex.
/// </summary>
[ApiController, Route("api/v1/public"), AllowAnonymous, EnableRateLimiting("public")]
public class PublicController(PublicPortalService svc) : ControllerBase
{
    private void NoIndex() => Response.Headers["X-Robots-Tag"] = "noindex, nofollow";

    [HttpGet("q/{token}")]
    public Task<PublicHouse> ByQr(string token, CancellationToken ct)
    {
        NoIndex();
        return svc.ByQrAsync(token, ct);
    }

    [HttpGet("search")]
    public Task<List<PublicHouse>> Search([FromQuery] string q, CancellationToken ct)
    {
        NoIndex();
        return svc.SearchAsync(q, ct);
    }

    [HttpGet("captcha")]
    public CaptchaChallenge Captcha()
    {
        Response.Headers.CacheControl = "no-store";
        return svc.NewCaptcha();
    }

    [HttpPost("feedback"), EnableRateLimiting("public-submit"), RequestSizeLimit(12 * 1024 * 1024)]
    public async Task<object> Feedback([FromForm] FeedbackSubmitForm form, CancellationToken ct)
    {
        await using var photo = form.Photo is { Length: > 0 } p ? p.OpenReadStream() : null;
        return await svc.SubmitFeedbackAsync(form, photo, ct);
    }

    [HttpGet("track/{code}")]
    public Task<TrackResult> Track(string code, CancellationToken ct)
    {
        NoIndex();
        return svc.TrackAsync(code, ct);
    }
}
