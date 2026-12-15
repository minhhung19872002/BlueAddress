using QRCoder;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace BlueAddress.Infrastructure.Export;

public record QrLabel(string HouseCode, string Number, string Street, string Hamlet, string Url);

/// <summary>HS-08: QR PNG, QR label sheets (default 50×30 mm, many per A4) and plate design with QR.</summary>
public static class QrPrint
{
    public static byte[] Png(string text, int pixelsPerModule = 10)
    {
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        return new PngByteQRCode(data).GetGraphic(pixelsPerModule);
    }

    /// <summary>Label sheet on A4: logo, house number, street, QR, house code.</summary>
    public static byte[] Labels(IReadOnlyList<QrLabel> labels, string unitName, byte[]? logo, float widthMm = 50, float heightMm = 30)
    {
        const float pageW = 210, pageH = 297, margin = 8, gap = 2;
        var cols = Math.Max(1, (int)((pageW - 2 * margin + gap) / (widthMm + gap)));
        var rows = Math.Max(1, (int)((pageH - 2 * margin + gap) / (heightMm + gap)));
        var perPage = cols * rows;
        return Document.Create(doc =>
        {
            foreach (var chunk in labels.Chunk(perPage))
                doc.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(margin, Unit.Millimetre);
                    page.DefaultTextStyle(t => t.FontFamily("Lato").FontSize(7));
                    page.Content().Table(t =>
                    {
                        t.ColumnsDefinition(c => { for (var i = 0; i < cols; i++) c.ConstantColumn(widthMm + gap, Unit.Millimetre); });
                        foreach (var l in chunk)
                            t.Cell().PaddingRight(gap, Unit.Millimetre).PaddingBottom(gap, Unit.Millimetre).Height(heightMm, Unit.Millimetre)
                                .Border(0.6f).BorderColor(Colors.Grey.Darken1).Padding(1.5f, Unit.Millimetre).Row(r =>
                                {
                                    r.RelativeItem().Column(col =>
                                    {
                                        col.Item().Row(x =>
                                        {
                                            if (logo is not null) x.ConstantItem(5, Unit.Millimetre).Height(5, Unit.Millimetre).Image(logo).FitArea();
                                            x.RelativeItem().PaddingLeft(1).AlignMiddle().Text(unitName).FontSize(5.5f).SemiBold();
                                        });
                                        col.Item().PaddingTop(1).Text(string.IsNullOrEmpty(l.Number) ? "Chưa có số" : $"Số {l.Number}").FontSize(heightMm >= 30 ? 13 : 10).Bold().FontColor("#0b5cab");
                                        col.Item().Text(l.Street).FontSize(7.5f).SemiBold();
                                        col.Item().Text(l.Hamlet).FontSize(6);
                                        col.Item().Text(l.HouseCode).FontSize(6).FontColor(Colors.Grey.Darken2);
                                    });
                                    r.ConstantItem(heightMm - 4, Unit.Millimetre).AlignMiddle().Image(Png(l.Url, 6)).FitArea();
                                });
                    });
                });
        }).GeneratePdf();
    }

    /// <summary>
    /// Plate design with QR for the plate manufacturer. Reference size per TT 08/2024/TT-BXD (configurable; default 300×200 mm for
    /// frontage houses, blue background, white text). TODO confirm exact dimensions in docs/CAU_HOI_NGHIEP_VU.md.
    /// </summary>
    public static byte[] PlateDesigns(IReadOnlyList<QrLabel> plates, float widthMm = 300, float heightMm = 200)
    {
        return Document.Create(doc =>
        {
            foreach (var p in plates)
                doc.Page(page =>
                {
                    page.Size(widthMm + 20, heightMm + 30, Unit.Millimetre);
                    page.Margin(10, Unit.Millimetre);
                    page.DefaultTextStyle(t => t.FontFamily("Lato"));
                    page.Content().Column(col =>
                    {
                        col.Item().Height(heightMm, Unit.Millimetre).Width(widthMm, Unit.Millimetre).Background("#0b4f9c").Border(3).BorderColor(Colors.White)
                            .Padding(8, Unit.Millimetre).Row(r =>
                            {
                                r.RelativeItem().AlignMiddle().Column(c =>
                                {
                                    c.Item().AlignCenter().Text(string.IsNullOrEmpty(p.Number) ? "—" : p.Number).FontSize(heightMm * 0.45f).Bold().FontColor(Colors.White);
                                    c.Item().AlignCenter().Text(p.Street.ToUpperInvariant()).FontSize(heightMm * 0.09f).Bold().FontColor(Colors.White);
                                    c.Item().AlignCenter().Text(p.Hamlet).FontSize(heightMm * 0.055f).FontColor(Colors.White);
                                });
                                r.ConstantItem(heightMm * 0.42f, Unit.Millimetre).AlignBottom().Background(Colors.White).Padding(2, Unit.Millimetre).Image(Png(p.Url, 8)).FitArea();
                            });
                        col.Item().PaddingTop(3, Unit.Millimetre).Text($"Mã định danh: {p.HouseCode} — Kích thước biển {widthMm:0}×{heightMm:0} mm — QR: {p.Url}").FontSize(8);
                    });
                });
        }).GeneratePdf();
    }
}
