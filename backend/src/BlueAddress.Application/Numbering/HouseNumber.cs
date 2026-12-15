using System.Text.RegularExpressions;
using BlueAddress.Domain;

namespace BlueAddress.Application.Numbering;

/// <summary>Parsed house number: main number + optional suffix ("A", "B" or "/1", "/2").</summary>
public readonly partial record struct HouseNumber(int Main, string? Suffix)
{
    public bool IsSub => !string.IsNullOrEmpty(Suffix);
    public Parity Parity => Main % 2 == 0 ? Parity.Even : Parity.Odd;
    public override string ToString() => $"{Main}{Suffix}";

    public static bool TryParse(string? s, out HouseNumber n)
    {
        n = default;
        if (string.IsNullOrWhiteSpace(s)) return false;
        var m = Pattern().Match(s.Trim().ToUpperInvariant());
        if (!m.Success) return false;
        var suffix = m.Groups[2].Value.Replace(" ", "");
        n = new HouseNumber(int.Parse(m.Groups[1].Value), suffix.Length == 0 ? null : suffix);
        return true;
    }

    public static string Normalize(string? s) => TryParse(s, out var n) ? n.ToString() : (s ?? "").Trim().ToUpperInvariant();

    /// <summary>Sub-suffix sequence by configured style: Letter → A,B,C…; Slash → /1,/2,/3…</summary>
    public static IEnumerable<string> SuffixSequence(SubSuffixStyle style)
    {
        if (style == SubSuffixStyle.Letter)
        {
            for (var c = 'A'; c <= 'Z'; c++) yield return c.ToString();
        }
        else
        {
            for (var i = 1; i <= 99; i++) yield return "/" + i;
        }
    }

    [GeneratedRegex(@"^(?:SỐ\s*|SO\s*|SN\s*|NO\.?\s*)?(\d{1,6})\s*([A-Z]|/\s*\d{1,3})?$")] private static partial Regex Pattern();
}

public static class ParityRules
{
    /// <summary>Parity for a physical side given the street's odd side (TT 08/2024: default odd = left).</summary>
    public static Parity ParityOf(Side side, Side oddSide) => side == oddSide ? Parity.Odd : Parity.Even;
    public static Side SideOf(Parity parity, Side oddSide) => parity == Parity.Odd ? oddSide : (oddSide == Side.Left ? Side.Right : Side.Left);
    public static bool Matches(int number, Parity parity) => (number % 2 == 0) == (parity == Parity.Even);
    public static int FirstOf(Parity parity, int start) => Matches(start, parity) ? start : start + 1;
}
