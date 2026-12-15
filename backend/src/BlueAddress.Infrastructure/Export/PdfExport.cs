using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace BlueAddress.Infrastructure.Export;

/// <summary>Generic report PDF (QuestPDF): national header, title, table, signature block.</summary>
public static class PdfExport
{
    public static byte[] Table(string unitName, string title, string? subtitle, IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows,
        bool landscape = false, float[]? relWidths = null, string? footerNote = null)
    {
        var data = rows.ToList();
        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(landscape ? PageSizes.A4.Landscape() : PageSizes.A4);
            page.Margin(1.5f, Unit.Centimetre);
            page.DefaultTextStyle(t => t.FontSize(9).FontFamily("Times New Roman", "Arial", "DejaVu Sans"));
            page.Header().Column(col =>
            {
                col.Item().Row(r =>
                {
                    r.RelativeItem().AlignCenter().Column(c =>
                    {
                        c.Item().AlignCenter().Text(unitName.ToUpperInvariant()).Bold().FontSize(10);
                        c.Item().AlignCenter().Text("BlueAddress").Italic().FontSize(8);
                    });
                    r.RelativeItem().AlignCenter().Column(c =>
                    {
                        c.Item().AlignCenter().Text("CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM").Bold().FontSize(10);
                        c.Item().AlignCenter().Text("Độc lập - Tự do - Hạnh phúc").Bold().FontSize(10);
                    });
                });
                col.Item().PaddingTop(10).AlignCenter().Text(title.ToUpperInvariant()).Bold().FontSize(13);
                if (subtitle is not null) col.Item().AlignCenter().Text(subtitle).Italic();
                col.Item().PaddingBottom(6);
            });
            page.Content().Table(t =>
            {
                t.ColumnsDefinition(c =>
                {
                    c.ConstantColumn(28);
                    for (var i = 0; i < headers.Count; i++)
                        if (relWidths is not null && i < relWidths.Length) c.RelativeColumn(relWidths[i]); else c.RelativeColumn();
                });
                t.Header(h =>
                {
                    h.Cell().Element(HeaderCell).Text("STT").Bold();
                    foreach (var x in headers) h.Cell().Element(HeaderCell).Text(x).Bold();
                });
                var i = 1;
                foreach (var row in data)
                {
                    t.Cell().Element(Cell).AlignCenter().Text((i++).ToString());
                    for (var c = 0; c < headers.Count; c++) t.Cell().Element(Cell).Text(c < row.Count ? row[c] : "");
                }
            });
            page.Footer().Column(c =>
            {
                if (footerNote is not null) c.Item().Text(footerNote).Italic().FontSize(8);
                c.Item().AlignRight().Text(x =>
                {
                    x.Span($"Xuất ngày {DateTime.UtcNow.AddHours(7):dd/MM/yyyy HH:mm} — Trang ");
                    x.CurrentPageNumber(); x.Span("/"); x.TotalPages();
                });
            });
        })).GeneratePdf();

        static IContainer HeaderCell(IContainer c) => c.Border(0.5f).Background(Colors.Grey.Lighten3).Padding(3).AlignCenter().AlignMiddle();
        static IContainer Cell(IContainer c) => c.Border(0.5f).Padding(3);
    }
}
