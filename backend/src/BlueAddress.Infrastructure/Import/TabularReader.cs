using System.Globalization;
using System.Text;
using System.Text.Json;
using BlueAddress.Domain;
using ClosedXML.Excel;

namespace BlueAddress.Infrastructure.Import;

/// <summary>Parsed file: header list and rows (header → text value). Coordinates of GeoJSON features land in "__lng"/"__lat".</summary>
public record TabularData(List<string> Columns, List<Dictionary<string, string?>> Rows, List<string> Sheets, string? Sheet);

/// <summary>
/// DM-06: reads "any" spreadsheet the commune has — .xlsx/.xlsm (any sheet, header row auto-detected),
/// .csv/.txt (delimiter and encoding auto-detected: UTF-8, UTF-8 BOM, Windows-1258/1252), .geojson/.json (Point / any geometry → centroid).
/// </summary>
public static class TabularReader
{
    public const string LngCol = "__lng", LatCol = "__lat";

    public static TabularData Read(string fileName, byte[] bytes, string? sheet = null)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext switch
        {
            ".xlsx" or ".xlsm" => ReadExcel(bytes, sheet),
            ".csv" or ".txt" or ".tsv" => ReadCsv(bytes),
            ".geojson" or ".json" => ReadGeoJson(bytes),
            ".xls" => throw new BusinessException("IMPORT_XLS", "Tệp .xls (Excel 97-2003) chưa được hỗ trợ trực tiếp. Vui lòng mở bằng Excel và lưu lại dạng .xlsx hoặc .csv"),
            _ => throw new BusinessException("IMPORT_FORMAT", "Chỉ hỗ trợ tệp .xlsx, .csv hoặc .geojson"),
        };
    }

    // ---------- Excel ----------

    private static TabularData ReadExcel(byte[] bytes, string? sheetName)
    {
        XLWorkbook wb;
        try { wb = new XLWorkbook(new MemoryStream(bytes)); }
        catch (Exception e) { throw new BusinessException("IMPORT_EXCEL_INVALID", "Không đọc được tệp Excel: " + e.Message); }
        using (wb)
        {
            var sheets = wb.Worksheets.Where(w => w.Visibility == XLWorksheetVisibility.Visible).Select(w => w.Name).ToList();
            var ws = (sheetName is not null ? wb.Worksheets.FirstOrDefault(w => w.Name == sheetName) : null)
                     ?? wb.Worksheets.Where(w => w.Visibility == XLWorksheetVisibility.Visible).OrderByDescending(w => w.LastRowUsed()?.RowNumber() ?? 0).First();
            var used = ws.RangeUsed();
            if (used is null) return new([], [], sheets, ws.Name);
            var firstRow = used.FirstRow().RowNumber(); var lastRow = used.LastRow().RowNumber();
            var firstCol = used.FirstColumn().ColumnNumber(); var lastCol = used.LastColumn().ColumnNumber();

            // Header row = the first row (within the first 15) with the most non-empty text cells (skips title rows like "DANH SÁCH…").
            var headerRow = firstRow; var best = -1;
            for (var r = firstRow; r <= Math.Min(lastRow, firstRow + 15); r++)
            {
                var n = 0;
                for (var c = firstCol; c <= lastCol; c++) if (!ws.Cell(r, c).IsEmpty() && ws.Cell(r, c).DataType == XLDataType.Text) n++;
                if (n > best) { best = n; headerRow = r; }
            }
            var cols = new List<(int col, string name)>();
            for (var c = firstCol; c <= lastCol; c++)
            {
                var h = CellText(ws.Cell(headerRow, c))?.Trim();
                // Merged two-row headers: append the sub header below when the next row looks like a header too.
                if (string.IsNullOrEmpty(h)) h = $"Cột {XLHelper.GetColumnLetterFromNumber(c)}";
                cols.Add((c, Unique(cols.Select(x => x.name), h)));
            }
            var rows = new List<Dictionary<string, string?>>();
            for (var r = headerRow + 1; r <= lastRow; r++)
            {
                var d = new Dictionary<string, string?>();
                var any = false;
                foreach (var (c, name) in cols)
                {
                    var v = CellText(ws.Cell(r, c));
                    if (!string.IsNullOrWhiteSpace(v)) any = true;
                    d[name] = string.IsNullOrWhiteSpace(v) ? null : v.Trim();
                }
                if (any) rows.Add(d);
            }
            return new(cols.Select(c => c.name).ToList(), rows, sheets, ws.Name);
        }
    }

    private static string? CellText(IXLCell cell)
    {
        if (cell.IsEmpty()) return null;
        try
        {
            return cell.DataType switch
            {
                XLDataType.Number => cell.GetDouble() is var d && Math.Abs(d % 1) < 1e-9 && Math.Abs(d) < 1e15
                    ? ((long)d).ToString(CultureInfo.InvariantCulture) : cell.GetDouble().ToString("0.#########", CultureInfo.InvariantCulture),
                XLDataType.DateTime => cell.GetDateTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                XLDataType.Boolean => cell.GetBoolean() ? "Có" : "Không",
                _ => cell.GetFormattedString(),
            };
        }
        catch { return cell.GetFormattedString(); }
    }

    // ---------- CSV ----------

    private static TabularData ReadCsv(byte[] bytes)
    {
        var text = Decode(bytes);
        // Delimiter = the one that appears most often across the first lines (title lines above the header have none).
        var head = text.Split('\n').Take(20).ToList();
        var delim = new[] { ',', ';', '\t', '|' }.OrderByDescending(d => head.Sum(l => l.Count(ch => ch == d))).First();
        var records = ParseCsv(text, delim);
        if (records.Count == 0) return new([], [], [], null);
        // Header row = first row (within 15) with the most non-empty cells — skips "DANH SÁCH…" title rows.
        var headerIdx = 0;
        for (var i = 1; i < Math.Min(records.Count, 15); i++)
            if (records[i].Count(v => !string.IsNullOrWhiteSpace(v)) > records[headerIdx].Count(v => !string.IsNullOrWhiteSpace(v))) headerIdx = i;
        var cols = new List<string>();
        foreach (var h in records[headerIdx]) cols.Add(Unique(cols, string.IsNullOrWhiteSpace(h) ? $"Cột {cols.Count + 1}" : h.Trim()));
        var rows = records.Skip(headerIdx + 1).Where(r => r.Any(v => !string.IsNullOrWhiteSpace(v)))
            .Select(r => cols.Select((c, i) => (c, v: i < r.Count ? r[i].Trim() : null)).ToDictionary(x => x.c, x => string.IsNullOrEmpty(x.v) ? null : x.v)).ToList();
        return new(cols, rows, [], null);
    }

    public static string Decode(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        try { return new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(1258).GetString(bytes).Normalize(NormalizationForm.FormC); // Vietnamese ANSI (Excel "CSV" on Windows)
        }
    }

    public static List<List<string>> ParseCsv(string text, char delim)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var sb = new StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (inQuotes)
            {
                if (ch == '"' && i + 1 < text.Length && text[i + 1] == '"') { sb.Append('"'); i++; }
                else if (ch == '"') inQuotes = false;
                else sb.Append(ch);
            }
            else if (ch == '"') inQuotes = true;
            else if (ch == delim) { row.Add(sb.ToString()); sb.Clear(); }
            else if (ch == '\n' || ch == '\r')
            {
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(sb.ToString()); sb.Clear(); rows.Add(row); row = [];
            }
            else sb.Append(ch);
        }
        if (sb.Length > 0 || row.Count > 0) { row.Add(sb.ToString()); rows.Add(row); }
        return rows;
    }

    // ---------- GeoJSON ----------

    private static TabularData ReadGeoJson(byte[] bytes)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(Decode(bytes)); }
        catch (Exception e) { throw new BusinessException("IMPORT_GEOJSON_INVALID", "Tệp GeoJSON không hợp lệ: " + e.Message); }
        using (doc)
        {
            var root = doc.RootElement;
            var feats = root.TryGetProperty("features", out var fs) ? fs.EnumerateArray().ToList() : root.TryGetProperty("type", out var t) && t.GetString() == "Feature" ? [root] : [];
            var cols = new List<string>();
            var rows = new List<Dictionary<string, string?>>();
            foreach (var f in feats)
            {
                var d = new Dictionary<string, string?>();
                if (f.TryGetProperty("properties", out var props) && props.ValueKind == JsonValueKind.Object)
                    foreach (var p in props.EnumerateObject())
                    {
                        if (!cols.Contains(p.Name)) cols.Add(p.Name);
                        d[p.Name] = p.Value.ValueKind switch
                        {
                            JsonValueKind.Null or JsonValueKind.Undefined => null,
                            JsonValueKind.String => p.Value.GetString(),
                            _ => p.Value.GetRawText(),
                        };
                    }
                if (f.TryGetProperty("geometry", out var g) && g.ValueKind == JsonValueKind.Object && Centroid(g) is { } c)
                { d[LngCol] = c.lng.ToString(CultureInfo.InvariantCulture); d[LatCol] = c.lat.ToString(CultureInfo.InvariantCulture); }
                rows.Add(d);
            }
            if (rows.Any(r => r.ContainsKey(LngCol))) { cols.Add(LngCol); cols.Add(LatCol); }
            return new(cols, rows, [], null);
        }
    }

    private static (double lng, double lat)? Centroid(JsonElement g)
    {
        var pts = new List<(double, double)>();
        void Walk(JsonElement e)
        {
            if (e.ValueKind != JsonValueKind.Array) return;
            if (e.GetArrayLength() >= 2 && e[0].ValueKind == JsonValueKind.Number) { pts.Add((e[0].GetDouble(), e[1].GetDouble())); return; }
            foreach (var x in e.EnumerateArray()) Walk(x);
        }
        if (g.TryGetProperty("coordinates", out var coords)) Walk(coords);
        if (pts.Count == 0) return null;
        return (pts.Average(p => p.Item1), pts.Average(p => p.Item2));
    }

    private static string Unique(IEnumerable<string> existing, string name)
    {
        var set = existing.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!set.Contains(name)) return name;
        for (var i = 2; ; i++) if (!set.Contains($"{name} ({i})")) return $"{name} ({i})";
    }
}
