using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using BlueAddress.Application.Common;
using BlueAddress.Domain;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PdfSharp.Pdf.IO;
using PdfSharp.Pdf.Signatures;

namespace BlueAddress.Infrastructure.Signing;

/// <summary>
/// Ký số giấy chứng nhận (HC, chấm điểm III.16). Ba cách:
/// (a) tải lên PDF đã ký bằng USB token (kiểm tra bằng <see cref="PdfSignatureVerifier"/>);
/// (b) <see cref="RemoteSignatureProvider"/>: khung tích hợp ký số từ xa (VNPT SmartCA / Viettel MySign);
/// (c) <see cref="DemoSignatureProvider"/>: chứng thư tự tạo cho môi trường trình diễn.
/// The visible signature frame is drawn by the certificate template (QuestPDF); the cryptographic signature is an invisible PAdES-style field.
/// </summary>
public static class PdfSigner
{
    public static async Task<byte[]> SignAsync(byte[] pdf, IDigitalSigner signer, string reason, string location)
    {
        using var input = new MemoryStream(pdf);
        using var doc = PdfReader.Open(input, PdfDocumentOpenMode.Modify);
        DigitalSignatureHandler.ForDocument(doc, signer, new DigitalSignatureOptions
        {
            Reason = reason, Location = location, AppName = "BlueAddress", PageIndex = 0,
            Rectangle = new PdfSharp.Drawing.XRect(0, 0, 0, 0),
        });
        using var output = new MemoryStream();
        await doc.SaveAsync(output);
        return output.ToArray();
    }
}

/// <summary>(c) Demo: self-signed certificate created on first use and stored in object storage (system/demo-signing.pfx).</summary>
public class DemoSignatureProvider(IFileStorage storage, IConfiguration cfg) : IDigitalSignatureProvider
{
    private const string Key = "system/demo-signing.pfx";
    private static X509Certificate2? _cert;
    private static readonly SemaphoreSlim Gate = new(1, 1);
    public string Name => "demo";

    private string Password => cfg["Signing:DemoPfxPassword"] is { Length: > 0 } p ? p : "blueaddress-demo";

    private async Task<X509Certificate2> CertAsync(CancellationToken ct)
    {
        if (_cert is not null) return _cert;
        await Gate.WaitAsync(ct);
        try
        {
            if (_cert is not null) return _cert;
            byte[] pfx;
            try
            {
                await using var s = await storage.GetAsync(Key, ct);
                using var ms = new MemoryStream();
                await s.CopyToAsync(ms, ct);
                pfx = ms.ToArray();
            }
            catch (Exception)
            {
                using var rsa = RSA.Create(2048);
                var req = new CertificateRequest(new X500DistinguishedName("CN=BlueAddress Demo Signer, O=BlueAddress (chung thu tu tao - chi dung trinh dien), C=VN"),
                    rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation, true));
                using var self = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
                pfx = self.Export(X509ContentType.Pfx, Password);
                await storage.PutAsync(Key, new MemoryStream(pfx), "application/x-pkcs12", ct);
            }
            _cert = X509CertificateLoader.LoadPkcs12(pfx, Password, X509KeyStorageFlags.Exportable | X509KeyStorageFlags.EphemeralKeySet);
            return _cert;
        }
        finally
        {
            Gate.Release();
        }
    }

    public async Task<SignResult> SignAsync(byte[] pdf, string signerName, string reason, CancellationToken ct = default)
    {
        var cert = await CertAsync(ct);
        var signed = await PdfSigner.SignAsync(pdf, new PdfSharpDefaultSigner(cert, PdfMessageDigestType.SHA256, null), reason, "Viet Nam");
        return new SignResult(signed, signerName, DateTime.UtcNow, "Ký số giả lập (demo)");
    }
}

/// <summary>
/// (b) Remote signing framework (VNPT SmartCA / Viettel MySign). Config: Signing:Remote:Url, Signing:Remote:ApiKey, Signing:Remote:Provider, Signing:Remote:UserId.
/// Protocol (adapter point): POST {Url}/sign-hash {userId, hashAlgorithm, hash(base64)} → {cms(base64)} — a detached CMS/PKCS#7 over the PDF byte range.
/// Real SmartCA / MySign flows need OTP / app confirmation; adapt <see cref="RemoteSigner"/> to the vendor SDK when the contract is available.
/// </summary>
public class RemoteSignatureProvider(IHttpClientFactory http, IConfiguration cfg, ILogger<RemoteSignatureProvider> log) : IDigitalSignatureProvider
{
    public string Name => "remote";

    public async Task<SignResult> SignAsync(byte[] pdf, string signerName, string reason, CancellationToken ct = default)
    {
        var url = cfg["Signing:Remote:Url"];
        if (string.IsNullOrWhiteSpace(url))
            throw new BusinessException("SIGN_REMOTE_NOT_CONFIGURED", "Chưa cấu hình dịch vụ ký số từ xa (Signing:Remote:Url). Dùng ký giả lập hoặc tải lên bản đã ký bằng USB token.", 409);
        var signer = new RemoteSigner(http.CreateClient("remote-sign"), url, cfg["Signing:Remote:ApiKey"] ?? "", cfg["Signing:Remote:UserId"] ?? "", log);
        var signed = await PdfSigner.SignAsync(pdf, signer, reason, "Viet Nam");
        return new SignResult(signed, signerName, DateTime.UtcNow, cfg["Signing:Remote:Provider"] ?? "Ký số từ xa");
    }
}

public sealed class RemoteSigner(HttpClient http, string url, string apiKey, string userId, ILogger log) : IDigitalSigner
{
    public string CertificateName => $"Remote signer {userId}";

    public Task<int> GetSignatureSizeAsync() => Task.FromResult(16 * 1024);

    public async Task<byte[]> GetSignatureAsync(Stream stream)
    {
        var hash = await SHA256.HashDataAsync(stream);
        using var req = new HttpRequestMessage(HttpMethod.Post, url.TrimEnd('/') + "/sign-hash")
        {
            Content = JsonContent.Create(new { userId, hashAlgorithm = "SHA256", hash = Convert.ToBase64String(hash) }),
        };
        req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + apiKey);
        using var res = await http.SendAsync(req);
        if (!res.IsSuccessStatusCode)
        {
            log.LogWarning("Remote signing failed: {Status}", res.StatusCode);
            throw new BusinessException("SIGN_REMOTE_FAILED", $"Dịch vụ ký số từ xa trả lỗi {(int)res.StatusCode}", 502);
        }
        var body = await res.Content.ReadFromJsonAsync<RemoteSignResponse>();
        return Convert.FromBase64String(body?.Cms ?? throw new BusinessException("SIGN_REMOTE_FAILED", "Dịch vụ ký số từ xa không trả về chữ ký", 502));
    }

    private sealed record RemoteSignResponse(string? Cms);
}

/// <summary>Kiểm tra chữ ký số PDF: đọc /ByteRange + /Contents, xác minh CMS tách rời trên đúng vùng dữ liệu đã ký, và vùng ký phủ toàn tệp.</summary>
public static partial class PdfSignatureVerifier
{
    [GeneratedRegex(@"/ByteRange\s*\[\s*(\d+)\s+(\d+)\s+(\d+)\s+(\d+)\s*\]")]
    private static partial Regex ByteRangeRx();

    public static SignatureVerification Verify(byte[] pdf)
    {
        var text = Encoding.Latin1.GetString(pdf);
        var matches = ByteRangeRx().Matches(text);
        if (matches.Count == 0) return new(false, false, null, null, "Tệp không có chữ ký số");
        var m = matches[^1];
        long a = long.Parse(m.Groups[1].Value), b = long.Parse(m.Groups[2].Value), c = long.Parse(m.Groups[3].Value), d = long.Parse(m.Groups[4].Value);
        if (a != 0 || b <= 0 || c <= a + b || c + d > pdf.Length)
            return new(true, false, null, null, "Vùng ký (ByteRange) không hợp lệ");
        // /Contents <hex> sits exactly between the two signed ranges.
        var hex = text.Substring((int)b, (int)(c - b)).Trim().TrimStart('<').TrimEnd('>').TrimEnd('0');
        if (hex.Length % 2 == 1) hex += "0";
        byte[] cms;
        try { cms = Convert.FromHexString(hex); }
        catch (FormatException) { return new(true, false, null, null, "Dữ liệu chữ ký không đọc được"); }
        var data = new byte[b + d];
        Buffer.BlockCopy(pdf, 0, data, 0, (int)b);
        Buffer.BlockCopy(pdf, (int)c, data, (int)b, (int)d);
        try
        {
            var signed = new SignedCms(new ContentInfo(data), detached: true);
            signed.Decode(cms);
            signed.CheckSignature(verifySignatureOnly: true);
            var si = signed.SignerInfos[0];
            var cert = si.Certificate;
            DateTime? at = si.SignedAttributes.OfType<CryptographicAttributeObject>().SelectMany(x => x.Values.Cast<AsnEncodedData>())
                .OfType<Pkcs9SigningTime>().Select(x => (DateTime?)x.SigningTime.ToUniversalTime()).FirstOrDefault();
            at ??= TryPdfSigningTime(text);
            var name = cert?.GetNameInfo(X509NameType.SimpleName, false);
            var selfSigned = cert is not null && cert.SubjectName.RawData.AsSpan().SequenceEqual(cert.IssuerName.RawData);
            var covers = c + d == pdf.Length;
            var msg = !covers
                ? "Chữ ký hợp lệ nhưng tệp đã được bổ sung nội dung sau khi ký"
                : selfSigned ? "Chữ ký hợp lệ, tài liệu toàn vẹn (chứng thư tự tạo – chỉ dùng trình diễn)" : $"Chữ ký hợp lệ, tài liệu toàn vẹn (chứng thư do {cert?.GetNameInfo(X509NameType.SimpleName, true)} cấp)";
            return new(true, covers, name, at, msg);
        }
        catch (CryptographicException e)
        {
            return new(true, false, null, null, "Chữ ký không hợp lệ hoặc tài liệu đã bị sửa: " + e.Message);
        }
    }

    [GeneratedRegex(@"/M\s*\(D:(\d{14})(?:([+\-Z])(\d{2})?'?(\d{2})?)?")]
    private static partial Regex SigDateRx();

    private static DateTime? TryPdfSigningTime(string text)
    {
        var m = SigDateRx().Matches(text);
        if (m.Count == 0 || !DateTime.TryParseExact(m[^1].Groups[1].Value, "yyyyMMddHHmmss", null, System.Globalization.DateTimeStyles.None, out var local)) return null;
        // PDF date: D:YYYYMMDDHHmmSS+HH'mm' (local time + offset); no offset = UTC.
        var g = m[^1].Groups;
        var sign = g[2].Value == "-" ? -1 : 1;
        var offset = g[2].Value is "+" or "-" ? new TimeSpan(int.Parse(g[3].Value.PadLeft(2, '0')), g[4].Success ? int.Parse(g[4].Value) : 0, 0) * sign : TimeSpan.Zero;
        return DateTime.SpecifyKind(local - offset, DateTimeKind.Utc);
    }
}
