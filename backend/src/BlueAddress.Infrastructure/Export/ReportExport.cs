using System.Globalization;
using BlueAddress.Infrastructure.Services;
using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace BlueAddress.Infrastructure.Export;

/// <summary>Excel (one sheet per table) and PDF (biểu mẫu có quốc hiệu) for the generic <see cref="ReportTable"/>.</summary>
public static class ReportExport
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    public static string Text(object? v, string kind) => v switch
    {
        null => "",
        DateTime d => (d.Kind == DateTimeKind.Utc ? d.AddHours(7) : d).ToString(kind == "date" ? "dd/MM/yyyy" : "dd/MM/yyyy HH:mm"),
        DateOnly d => d.ToString("dd/MM/yyyy"),
        double x when kind == "pct" => x.ToString("0.#", Vi) + "%",
        double x => x.ToString("#,##0.#", Vi),
        int or long => Convert.ToInt64(v).ToString("#,##0", Vi),
        bool b => b ? "Có" : "Không",
        _ => v.ToString() ?? "",
    };

    private static IEnumerable<ReportTable> All(ReportTable t) => new[] { t }.Concat(t.Sections ?? []);

    public static byte[] Excel(ReportTable t, string unitName)
    {
        using var wb = new XLWorkbook();
        var names = new HashSet<string>();
        foreach (var tb in All(t))
        {
            var name = new string(tb.Title.Where(ch => !"[]:*?/\\".Contains(ch)).ToArray());
            if (name.Length > 31) name = name[..31];
            while (!names.Add(name)) name = name[..Math.Min(name.Length, 28)] + names.Count;
            var ws = wb.Worksheets.Add(name);
            var n = tb.Columns.Count;
            ws.Cell(1, 1).Value = unitName.ToUpperInvariant();
            ws.Range(1, 1, 1, n).Merge().Style.Font.SetBold();
            ws.Cell(2, 1).Value = tb.Title.ToUpperInvariant();
            ws.Range(2, 1, 2, n).Merge().Style.Font.SetBold().Font.SetFontSize(14).Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            var sub = tb == t ? t.Subtitle : null;
            ws.Cell(3, 1).Value = (string.IsNullOrEmpty(sub) ? "" : sub + " · ") + $"Xuất ngày {DateTime.UtcNow.AddHours(7):dd/MM/yyyy HH:mm}";
            ws.Range(3, 1, 3, n).Merge().Style.Font.SetItalic().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            const int header = 5;
            for (var c = 0; c < n; c++) ws.Cell(header, c + 1).Value = tb.Columns[c].Title;
            ws.Range(header, 1, header, n).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#DCE6F1")).Alignment.SetWrapText(true)
                .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center).Border.SetOutsideBorder(XLBorderStyleValues.Thin).Border.SetInsideBorder(XLBorderStyleValues.Thin);
            var r = header + 1;
            foreach (var row in tb.Rows)
            {
                for (var c = 0; c < n; c++)
                {
                    var v = c < row.Length ? row[c] : null;
                    var cell = ws.Cell(r, c + 1);
                    var kind = tb.Columns[c].Kind;
                    switch (v)
                    {
                        case null: break;
                        case DateTime d: cell.Value = d.Kind == DateTimeKind.Utc ? d.AddHours(7) : d; cell.Style.DateFormat.Format = kind == "date" ? "dd/MM/yyyy" : "dd/MM/yyyy HH:mm"; break;
                        case DateOnly d: cell.Value = d.ToDateTime(TimeOnly.MinValue); cell.Style.DateFormat.Format = "dd/MM/yyyy"; break;
                        case int or long or double or decimal or float:
                            var x = Convert.ToDouble(v);
                            if (kind == "pct") { cell.Value = x / 100; cell.Style.NumberFormat.Format = "0.0%"; }
                            else { cell.Value = x; cell.Style.NumberFormat.Format = v is double ? "#,##0.#" : "#,##0"; }
                            break;
                        default: cell.Value = v.ToString(); break;
                    }
                }
                if (row.Length > 0 && row[0] is "Tổng cộng") ws.Range(r, 1, r, n).Style.Font.SetBold();
                r++;
            }
            if (r > header + 1) ws.Range(header, 1, r - 1, n).Style.Border.SetOutsideBorder(XLBorderStyleValues.Thin).Border.SetInsideBorder(XLBorderStyleValues.Hair);
            for (var c = 0; c < n; c++) ws.Column(c + 1).Width = tb.Columns[c].Width;
            ws.SheetView.FreezeRows(header);
        }
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public static byte[] Pdf(ReportTable t, string unitName)
    {
        var landscape = t.Columns.Count > 7 || (t.Sections ?? []).Any(s => s.Columns.Count > 7);
        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(landscape ? PageSizes.A4.Landscape() : PageSizes.A4);
            page.Margin(1.5f, Unit.Centimetre);
            page.DefaultTextStyle(s => s.FontSize(8.5f).FontFamily("Lato"));
            page.Header().Column(col =>
            {
                col.Item().Row(r =>
                {
                    r.RelativeItem().AlignCenter().Text(unitName.ToUpperInvariant()).Bold().FontSize(10);
                    r.RelativeItem().AlignCenter().Column(c =>
                    {
                        c.Item().AlignCenter().Text("CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM").Bold().FontSize(10);
                        c.Item().AlignCenter().Text("Độc lập - Tự do - Hạnh phúc").Bold().FontSize(10);
                    });
                });
                col.Item().PaddingTop(10).AlignCenter().Text(t.Title.ToUpperInvariant()).Bold().FontSize(13);
                if (!string.IsNullOrEmpty(t.Subtitle)) col.Item().AlignCenter().Text(t.Subtitle).Italic();
                col.Item().PaddingBottom(6);
            });
            page.Content().Column(col =>
            {
                foreach (var tb in All(t))
                {
                    if (tb != t) col.Item().PaddingTop(12).PaddingBottom(4).Text(tb.Title).Bold().FontSize(11);
                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(c =>
                        {
                            c.ConstantColumn(24);
                            foreach (var x in tb.Columns) c.RelativeColumn((float)Math.Max(6, x.Width));
                        });
                        table.Header(h =>
                        {
                            h.Cell().Element(Head).Text("STT").Bold();
                            foreach (var x in tb.Columns) h.Cell().Element(Head).Text(x.Title).Bold();
                        });
                        var i = 1;
                        foreach (var row in tb.Rows)
                        {
                            var total = row.Length > 0 && row[0] is "Tổng cộng";
                            table.Cell().Element(Body).AlignCenter().Text(total ? "" : (i++).ToString());
                            for (var c = 0; c < tb.Columns.Count; c++)
                            {
                                var kind = tb.Columns[c].Kind;
                                var txt = Text(c < row.Length ? row[c] : null, kind);
                                var cell = table.Cell().Element(Body);
                                var span = (kind is "num" or "pct" ? cell.AlignRight() : cell).Text(txt);
                                if (total) span.Bold();
                            }
                        }
                    });
                }
                col.Item().PaddingTop(24).Row(r =>
                {
                    r.RelativeItem();
                    r.RelativeItem().AlignCenter().Column(c =>
                    {
                        c.Item().AlignCenter().Text($"Ngày {DateTime.UtcNow.AddHours(7):dd} tháng {DateTime.UtcNow.AddHours(7):MM} năm {DateTime.UtcNow.AddHours(7):yyyy}").Italic();
                        c.Item().AlignCenter().Text("NGƯỜI LẬP BIỂU").Bold();
                    });
                });
            });
            page.Footer().AlignRight().Text(x =>
            {
                x.Span($"BlueAddress · xuất {DateTime.UtcNow.AddHours(7):dd/MM/yyyy HH:mm} · Trang ");
                x.CurrentPageNumber();
                x.Span("/");
                x.TotalPages();
            });
        })).GeneratePdf();

        static IContainer Head(IContainer c) => c.Border(0.5f).Background(Colors.Grey.Lighten3).Padding(3).AlignCenter().AlignMiddle();
        static IContainer Body(IContainer c) => c.Border(0.5f).Padding(2.5f);
    }
}
