using BlueAddress.Application.Settings;
using NetTopologySuite.Geometries;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SkiaSharp;

namespace BlueAddress.Infrastructure.Export;

public record ReceiptData(string DossierNo, string RequestType, string Channel, string ApplicantName, string? ApplicantAddress, string? Content,
    DateTime ReceivedAt, DateTime DueDate, string TrackingCode, string ReceiverName, IReadOnlyList<string> Attachments, string TrackUrl);

public record CertificateData(string CertificateNo, string ApplicantName, string? OwnerName, string Number, string StreetName, string? HamletName, string CommuneName, string ProvinceName,
    string FullAddress, string? OldAddress, string HouseCode, double? Lng, double? Lat, string QrUrl, DateTime IssuedAt, string? SignedBy, DateTime? SignedAt, string? SignatureProvider);

/// <summary>HC-01 phiếu tiếp nhận, giấy chứng nhận số nhà (bố cục theo phụ lục TT 08/2024/TT-BXD, nội dung cấu hình tại QT-08).</summary>
public static class DossierPdf
{
    private static string VnDate(DateTime utc) { var d = utc.AddHours(7); return $"ngày {d:dd} tháng {d:MM} năm {d:yyyy}"; }

    private static void NationalHeader(IContainer c, string left, string? leftSub, string? number)
    {
        c.Row(r =>
        {
            r.RelativeItem(4).AlignCenter().Column(col =>
            {
                col.Item().AlignCenter().Text(left.ToUpperInvariant()).Bold().FontSize(11);
                if (leftSub is not null) col.Item().AlignCenter().Text(leftSub.ToUpperInvariant()).Bold().FontSize(11);
                col.Item().AlignCenter().Width(60).PaddingTop(2).LineHorizontal(0.7f);
                if (number is not null) col.Item().PaddingTop(4).AlignCenter().Text($"Số: {number}").FontSize(11);
            });
            r.RelativeItem(6).AlignCenter().Column(col =>
            {
                col.Item().AlignCenter().Text("CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM").Bold().FontSize(11);
                col.Item().AlignCenter().Text("Độc lập - Tự do - Hạnh phúc").Bold().FontSize(12);
                col.Item().AlignCenter().Width(150).PaddingTop(2).LineHorizontal(0.7f);
            });
        });
    }

    private static void Field(ColumnDescriptor col, string label, string? value, bool bold = false)
    {
        col.Item().PaddingVertical(2).Text(t =>
        {
            t.Span(label + ": ");
            var s = t.Span(string.IsNullOrWhiteSpace(value) ? "……………………………………" : value);
            if (bold) s.Bold();
        });
    }

    public static byte[] Receipt(ReceiptData d, AppSettings s, byte[] qrPng) => Document.Create(doc => doc.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(2, Unit.Centimetre);
        page.DefaultTextStyle(t => t.FontSize(12).FontFamily("Lato"));
        page.Content().Column(col =>
        {
            col.Item().Element(c => NationalHeader(c, s.UnitName, null, d.DossierNo));
            col.Item().PaddingTop(16).AlignCenter().Text("PHIẾU TIẾP NHẬN HỒ SƠ VÀ HẸN TRẢ KẾT QUẢ").Bold().FontSize(14);
            col.Item().PaddingTop(12).Row(r =>
            {
                r.RelativeItem().Column(c =>
                {
                    Field(c, "Mã hồ sơ", d.DossierNo, true);
                    Field(c, "Loại thủ tục", d.RequestType);
                    Field(c, "Kênh tiếp nhận", d.Channel);
                    Field(c, "Người nộp hồ sơ", d.ApplicantName, true);
                    Field(c, "Địa chỉ liên hệ", d.ApplicantAddress);
                    Field(c, "Nội dung đề nghị", d.Content);
                });
                r.ConstantItem(110).Column(c =>
                {
                    c.Item().Image(qrPng);
                    c.Item().AlignCenter().Text("Quét để tra cứu").FontSize(8).Italic();
                });
            });
            if (d.Attachments.Count > 0)
            {
                col.Item().PaddingTop(6).Text("Thành phần hồ sơ đã nhận:").Bold();
                foreach (var a in d.Attachments) col.Item().PaddingLeft(12).Text("- " + a);
            }
            col.Item().PaddingTop(8).Background(Colors.Grey.Lighten4).Padding(8).Column(c =>
            {
                Field(c, "Ngày tiếp nhận", d.ReceivedAt.AddHours(7).ToString("HH:mm 'ngày' dd/MM/yyyy"));
                Field(c, "Ngày hẹn trả kết quả", d.DueDate.AddHours(7).ToString("'ngày' dd/MM/yyyy"), true);
                Field(c, "Mã tra cứu", d.TrackingCode, true);
                c.Item().Text($"Tra cứu tình trạng hồ sơ tại: {d.TrackUrl}").FontSize(10).Italic();
            });
            col.Item().PaddingTop(24).Row(r =>
            {
                r.RelativeItem().AlignCenter().Column(c =>
                {
                    c.Item().AlignCenter().Text("NGƯỜI NỘP HỒ SƠ").Bold();
                    c.Item().AlignCenter().Text("(Ký, ghi rõ họ tên)").Italic().FontSize(10);
                    c.Item().PaddingTop(50).AlignCenter().Text(d.ApplicantName);
                });
                r.RelativeItem().AlignCenter().Column(c =>
                {
                    c.Item().AlignCenter().Text("NGƯỜI TIẾP NHẬN").Bold();
                    c.Item().AlignCenter().Text("(Ký, ghi rõ họ tên)").Italic().FontSize(10);
                    c.Item().PaddingTop(50).AlignCenter().Text(d.ReceiverName);
                });
            });
        });
    })).GeneratePdf();

    public static byte[] Certificate(CertificateData d, AppSettings s, byte[] qrPng, byte[]? mapPng) => Document.Create(doc => doc.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(1.6f, Unit.Centimetre);
        page.DefaultTextStyle(t => t.FontSize(12).FontFamily("Lato"));
        page.Content().Border(1.5f).BorderColor("#0b3d91").Padding(4).Border(0.5f).BorderColor("#0b3d91").Padding(18).Column(col =>
        {
            var issuer = s.CertIssuer.Split('\n');
            col.Item().Element(c => NationalHeader(c, issuer[0], issuer.Length > 1 ? issuer[1] : null, $"{d.CertificateNo}/{s.CertNumberSuffix}"));
            col.Item().PaddingTop(18).AlignCenter().Text(s.CertTitle.ToUpperInvariant()).Bold().FontSize(18).FontColor("#0b3d91");
            col.Item().PaddingTop(10).Column(c =>
            {
                foreach (var line in s.CertLegalBasis.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                    c.Item().PaddingBottom(2).Text(line.Trim()).Italic().FontSize(11);
            });
            col.Item().PaddingTop(6).AlignCenter().Text("CHỨNG NHẬN").Bold().FontSize(13);
            col.Item().PaddingTop(6).Column(c =>
            {
                Field(c, "Người đề nghị", d.ApplicantName, true);
                if (!string.IsNullOrWhiteSpace(d.OwnerName) && d.OwnerName != d.ApplicantName) Field(c, "Chủ hộ / chủ sở hữu", d.OwnerName);
                c.Item().PaddingTop(4).Text(t =>
                {
                    t.Span("Được cấp số nhà: ");
                    t.Span($"Số {d.Number}").Bold().FontSize(16).FontColor("#c00000");
                });
                Field(c, "Tuyến đường", d.StreetName, true);
                Field(c, "Khu phố", d.HamletName);
                Field(c, "Xã/phường", d.CommuneName);
                Field(c, "Tỉnh/thành phố", d.ProvinceName);
                Field(c, "Địa chỉ đầy đủ", d.FullAddress, true);
                if (!string.IsNullOrWhiteSpace(d.OldAddress)) Field(c, "Địa chỉ cũ (nếu có)", d.OldAddress);
                Field(c, "Mã hồ sơ số nhà", d.HouseCode);
            });
            col.Item().PaddingTop(8).Row(r =>
            {
                r.RelativeItem().Column(c =>
                {
                    c.Item().Text("Sơ đồ vị trí").Bold().FontSize(10);
                    if (mapPng is not null)
                    {
                        c.Item().Border(0.5f).BorderColor(Colors.Grey.Medium).Height(170).Image(mapPng).FitArea();
                        if (d.Lat is { } la && d.Lng is { } lo)
                            c.Item().Text(FormattableString.Invariant($"Tọa độ WGS84: {la:0.000000}, {lo:0.000000} · mũi tên chỉ hướng Bắc · thước 50 m")).FontSize(8).Italic();
                    }
                    else c.Item().Border(0.5f).BorderColor(Colors.Grey.Medium).Height(170).AlignMiddle().AlignCenter().Text("Chưa xác định vị trí trên bản đồ").Italic().FontColor(Colors.Grey.Darken1);
                });
                r.ConstantItem(14);
                r.ConstantItem(120).Column(c =>
                {
                    c.Item().Text("Mã QR tra cứu").Bold().FontSize(10);
                    c.Item().Image(qrPng);
                    c.Item().Text(d.QrUrl).FontSize(6.5f);
                });
            });
            col.Item().PaddingTop(10).Row(r =>
            {
                r.RelativeItem();
                r.RelativeItem().AlignCenter().Column(c =>
                {
                    c.Item().AlignCenter().Text($"{s.ProvinceName.Replace("Tỉnh ", "").Replace("Thành phố ", "")}, {VnDate(d.IssuedAt)}").Italic().FontSize(11);
                    foreach (var line in s.CertSignerTitle.Split('\n')) c.Item().AlignCenter().Text(line).Bold();
                    if (d.SignedAt is { } at)
                        c.Item().PaddingTop(6).Border(1).BorderColor("#c00000").Padding(5).Column(sig =>
                        {
                            sig.Item().Text("Đã ký số").Bold().FontColor("#c00000").FontSize(10);
                            sig.Item().Text($"Người ký: {d.SignedBy}").FontSize(9);
                            sig.Item().Text($"Thời gian: {at.AddHours(7):HH:mm:ss dd/MM/yyyy}").FontSize(9);
                            sig.Item().Text($"Hình thức: {d.SignatureProvider}").FontSize(8).Italic();
                        });
                    else c.Item().PaddingTop(56);
                    c.Item().PaddingTop(4).AlignCenter().Text(d.SignedBy ?? s.CertSignerName).Bold();
                });
            });
        });
    })).GeneratePdf();

    /// <summary>
    /// Location sketch drawn from the database (no tile server dependency): streets within ~250 m, neighbouring houses, the house highlighted.
    /// </summary>
    public static byte[] LocationMap(double lng, double lat, IEnumerable<LineString> streets, IEnumerable<Point> neighbours, LineString? ownStreet, int w = 1000, int h = 520)
    {
        const double halfWidthM = 220;
        var mPerDegLat = 111_320.0;
        var mPerDegLng = 111_320.0 * Math.Cos(lat * Math.PI / 180);
        var scale = w / (2 * halfWidthM); // px per metre
        SKPoint P(double x, double y) => new((float)(w / 2 + (x - lng) * mPerDegLng * scale), (float)(h / 2 - (y - lat) * mPerDegLat * scale));

        using var bmp = new SKBitmap(w, h);
        using var cv = new SKCanvas(bmp);
        cv.Clear(new SKColor(0xF4, 0xF1, 0xEA));
        void Line(LineString ls, SKColor color, float width)
        {
            using var path = new SKPath();
            for (var i = 0; i < ls.NumPoints; i++)
            {
                var p = P(ls.GetCoordinateN(i).X, ls.GetCoordinateN(i).Y);
                if (i == 0) path.MoveTo(p); else path.LineTo(p);
            }
            using var casing = new SKPaint { Color = new SKColor(0xC8, 0xC0, 0xB0), StrokeWidth = width + 3, Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
            using var paint = new SKPaint { Color = color, StrokeWidth = width, Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
            cv.DrawPath(path, casing);
            cv.DrawPath(path, paint);
        }
        foreach (var s in streets) Line(s, SKColors.White, 9);
        if (ownStreet is not null) Line(ownStreet, new SKColor(0xFF, 0xE0, 0x8A), 12);
        using (var dot = new SKPaint { Color = new SKColor(0x8C, 0x8C, 0x8C), IsAntialias = true })
            foreach (var n in neighbours) cv.DrawCircle(P(n.X, n.Y), 4, dot);
        var c = P(lng, lat);
        using (var halo = new SKPaint { Color = new SKColor(0xC0, 0x00, 0x00, 0x40), IsAntialias = true }) cv.DrawCircle(c, 22, halo);
        using (var fill = new SKPaint { Color = new SKColor(0xC0, 0x00, 0x00), IsAntialias = true }) cv.DrawCircle(c, 9, fill);
        using (var ring = new SKPaint { Color = SKColors.White, StrokeWidth = 3, Style = SKPaintStyle.Stroke, IsAntialias = true }) cv.DrawCircle(c, 9, ring);
        // North arrow + 50 m scale bar.
        using (var ink = new SKPaint { Color = new SKColor(0x33, 0x33, 0x33), StrokeWidth = 3, IsAntialias = true, Style = SKPaintStyle.StrokeAndFill })
        {
            using var arrow = new SKPath();
            arrow.MoveTo(w - 30, 18); arrow.LineTo(w - 40, 44); arrow.LineTo(w - 30, 38); arrow.LineTo(w - 20, 44); arrow.Close();
            cv.DrawPath(arrow, ink);
            var bar = (float)(50 * scale);
            cv.DrawLine(16, h - 18, 16 + bar, h - 18, ink);
            cv.DrawLine(16, h - 24, 16, h - 12, ink);
            cv.DrawLine(16 + bar, h - 24, 16 + bar, h - 12, ink);
        }
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 90);
        return data.ToArray();
    }
}
