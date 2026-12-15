using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace BlueAddress.Application.Common;

/// <summary>Vietnamese text helpers: NFC normalization, accent removal, street name normalization (DM-03).</summary>
public static partial class VnText
{
    public static string Nfc(string? s) => (s ?? "").Normalize(NormalizationForm.FormC).Trim();

    public static string Unaccent(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var d = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(c switch { 'đ' => 'd', 'Đ' => 'D', _ => c });
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>Lowercase, unaccented, collapsed whitespace — used for fuzzy search keys.</summary>
    public static string Key(string? s) => MultiSpace().Replace(Unaccent(s).ToLowerInvariant(), " ").Trim();

    /// <summary>Normalizes street names: strips prefixes "Đ.", "Đường", "HXH", "Hẻm", "Phố" and punctuation.</summary>
    public static string StreetKey(string? s)
    {
        var k = Key(s).Replace('.', ' ').Replace(',', ' ');
        k = StreetPrefix().Replace(k, "");
        return MultiSpace().Replace(k, " ").Trim();
    }

    public static int Levenshtein(string a, string b)
    {
        if (a.Length == 0) return b.Length;
        if (b.Length == 0) return a.Length;
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }

    /// <summary>Similarity 0..1 based on Levenshtein over normalized street keys.</summary>
    public static double Similarity(string a, string b)
    {
        a = StreetKey(a); b = StreetKey(b);
        if (a.Length == 0 && b.Length == 0) return 1;
        var max = Math.Max(a.Length, b.Length);
        return 1.0 - (double)Levenshtein(a, b) / max;
    }

    public static string MaskId(string? v) => string.IsNullOrEmpty(v) || v.Length < 4 ? (v ?? "") : new string('*', v.Length - 4) + v[^4..];
    public static string MaskPhone(string? v) => string.IsNullOrEmpty(v) || v.Length < 6 ? (v ?? "") : v[..3] + new string('*', v.Length - 6) + v[^3..];

    [GeneratedRegex(@"\s+")] private static partial Regex MultiSpace();
    [GeneratedRegex(@"^(duong|d|hxh|hem xe hoi|hem|kiet|ngo|ngach|pho|tuyen)\s+")] private static partial Regex StreetPrefix();
}
