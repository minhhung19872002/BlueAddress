using ClosedXML.Excel;

namespace BlueAddress.Infrastructure.Export;

public record ExcelColumn<T>(string Key, string Header, Func<T, object?> Value, double Width = 18);

/// <summary>ClosedXML exporter: header row, filters, frozen header, dd/MM/yyyy dates (SPEC §3.1).</summary>
public static class ExcelExport
{
    public static byte[] Build<T>(string sheet, string title, IEnumerable<ExcelColumn<T>> columns, IEnumerable<T> rows, string? subtitle = null)
    {
        var cols = columns.ToList();
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(sheet.Length > 31 ? sheet[..31] : sheet);
        ws.Cell(1, 1).Value = title;
        ws.Range(1, 1, 1, Math.Max(1, cols.Count)).Merge().Style.Font.SetBold().Font.SetFontSize(14).Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        var r = 2;
        if (subtitle is not null)
        {
            ws.Cell(2, 1).Value = subtitle;
            ws.Range(2, 1, 2, Math.Max(1, cols.Count)).Merge().Style.Font.SetItalic().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            r = 3;
        }
        var headerRow = r + 1;
        ws.Cell(headerRow, 1).Value = "STT";
        for (var c = 0; c < cols.Count; c++) ws.Cell(headerRow, c + 2).Value = cols[c].Header;
        var hdr = ws.Range(headerRow, 1, headerRow, cols.Count + 1);
        hdr.Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#DCE6F1")).Border.SetOutsideBorder(XLBorderStyleValues.Thin).Border.SetInsideBorder(XLBorderStyleValues.Thin)
            .Alignment.SetWrapText(true).Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        var row = headerRow + 1; var stt = 1;
        foreach (var item in rows)
        {
            ws.Cell(row, 1).Value = stt++;
            for (var c = 0; c < cols.Count; c++)
            {
                var v = cols[c].Value(item);
                var cell = ws.Cell(row, c + 2);
                switch (v)
                {
                    case null: break;
                    case DateTime d: cell.Value = d.Kind == DateTimeKind.Utc ? d.AddHours(7) : d; cell.Style.DateFormat.Format = "dd/MM/yyyy HH:mm"; break;
                    case DateOnly d: cell.Value = d.ToDateTime(TimeOnly.MinValue); cell.Style.DateFormat.Format = "dd/MM/yyyy"; break;
                    case int or long or double or decimal or float: cell.Value = Convert.ToDouble(v); cell.Style.NumberFormat.Format = v is double or float or decimal ? "#,##0.##" : "#,##0"; break;
                    case bool b: cell.Value = b ? "Có" : "Không"; break;
                    default: cell.Value = v.ToString(); break;
                }
            }
            row++;
        }
        if (row > headerRow + 1)
        {
            var data = ws.Range(headerRow, 1, row - 1, cols.Count + 1);
            data.Style.Border.SetOutsideBorder(XLBorderStyleValues.Thin).Border.SetInsideBorder(XLBorderStyleValues.Hair);
            data.SetAutoFilter();
        }
        ws.Column(1).Width = 6;
        for (var c = 0; c < cols.Count; c++) ws.Column(c + 2).Width = cols[c].Width;
        ws.SheetView.FreezeRows(headerRow);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    /// <summary>Selects columns by key list (HS-09 "chọn cột"). Empty → all.</summary>
    public static IEnumerable<ExcelColumn<T>> Pick<T>(IEnumerable<ExcelColumn<T>> all, string? keys)
    {
        if (string.IsNullOrWhiteSpace(keys)) return all;
        var set = keys.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var list = all.ToList();
        return set.Select(k => list.FirstOrDefault(c => c.Key.Equals(k, StringComparison.OrdinalIgnoreCase))).Where(c => c is not null)!;
    }
}
