using BlueAddress.Domain;

namespace BlueAddress.Application.Numbering;

/// <summary>A numbered neighbour on the street (same side), ordered by chainage.</summary>
public record NumberedNeighbor(Guid HouseId, string Number, double ChainageM);

public record SuggestInput(
    double ChainageM,
    Parity Parity,
    IReadOnlyList<NumberedNeighbor> Neighbors,
    SubSuffixStyle Style = SubSuffixStyle.Letter,
    NumberingMethod Method = NumberingMethod.Sequential,
    double DistanceUnitM = 2,
    int StartNumber = 1);

public record NumberSuggestion(string Number, string Reason, List<string> Alternatives, string? PrevNumber, string? NextNumber, bool IsSub);

/// <summary>
/// §9 "Gợi ý số nhà cho nhà mới, nhà xây xen giữa" (III.13, tình huống 14).
/// 1) locate previous (P) and next (N) numbered houses on the same side by chainage;
/// 2) free number of correct parity between P and N → suggest it;
/// 3) else sub-number from P (13A, 13B… or 13/1);
/// 4) after last house → next number of correct parity (or by distance).
/// </summary>
public static class NumberSuggester
{
    public static NumberSuggestion Suggest(SuggestInput input)
    {
        var parityLabel = input.Parity == Parity.Odd ? "phía lẻ" : "phía chẵn";
        var at = $"cách điểm đầu tuyến {input.ChainageM:0} m";
        var parsed = input.Neighbors
            .Select(n => (n, ok: HouseNumber.TryParse(n.Number, out var hn), hn))
            .Where(x => x.ok && ParityRules.Matches(x.hn.Main, input.Parity))
            .OrderBy(x => x.n.ChainageM).ThenBy(x => x.hn.Main).ThenBy(x => x.hn.Suffix ?? "")
            .ToList();
        var used = parsed.Select(x => x.hn.ToString()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var usedMain = parsed.Where(x => !x.hn.IsSub).Select(x => x.hn.Main).ToHashSet();
        var first = ParityRules.FirstOf(input.Parity, Math.Max(1, input.StartNumber));

        var prev = parsed.LastOrDefault(x => x.n.ChainageM <= input.ChainageM);
        var next = parsed.FirstOrDefault(x => x.n.ChainageM > input.ChainageM);
        var hasPrev = prev.n is not null;
        var hasNext = next.n is not null;

        // No numbered house on this side yet.
        if (!hasPrev && !hasNext)
        {
            var num = input.Method == NumberingMethod.Distance ? ByDistance(input, first, 0, usedMain) : first;
            return new NumberSuggestion(num.ToString(),
                $"Chưa có nhà nào được đánh số ở {parityLabel}, nhà {at} → đề xuất số {num}" + (input.Method == NumberingMethod.Distance ? " (theo khoảng cách)" : " (số đầu tiên)"),
                Alternatives(input.Parity, num, usedMain), null, null, false);
        }

        // After the last numbered house.
        if (hasPrev && !hasNext)
        {
            var p = prev.hn;
            var num = p.Main + 2;
            if (input.Method == NumberingMethod.Distance) num = Math.Max(num, ByDistance(input, first, p.Main, usedMain));
            while (usedMain.Contains(num)) num += 2;
            return new NumberSuggestion(num.ToString(),
                $"Nhà nằm sau số {p} (nhà cuối cùng {parityLabel}), {at} → đề xuất số kế tiếp {num}",
                Alternatives(input.Parity, num, usedMain), p.ToString(), null, false);
        }

        // Before the first numbered house.
        if (!hasPrev && hasNext)
        {
            var n = next.hn;
            var free = FreeBetween(first - 2, n.Main, input.Parity, usedMain);
            if (free.Count > 0)
            {
                var pick = free[^1];
                return new NumberSuggestion(pick.ToString(),
                    $"Nhà nằm trước số {n} (đầu tuyến, {parityLabel}), {at}, còn số trống → đề xuất số {pick}",
                    free.Where(x => x != pick).Select(x => x.ToString()).ToList(), null, n.ToString(), false);
            }
            var sub = NextSuffix(n.Main, used, input.Style);
            return new NumberSuggestion(sub,
                $"Nhà nằm trước số {n} ở đầu tuyến ({parityLabel}), {at}, không còn số trống phía trước → đề xuất số phụ {sub}; cần xem xét điều chỉnh phương án đánh số đầu tuyến",
                [], null, n.ToString(), true);
        }

        // Between P and N.
        {
            var p = prev.hn; var n = next.hn;
            var free = FreeBetween(p.Main, n.Main, input.Parity, usedMain);
            if (free.Count > 0)
            {
                // Interpolate by chainage to choose among several free numbers.
                var span = next.n.ChainageM - prev.n.ChainageM;
                var t = span <= 0 ? 0.5 : (input.ChainageM - prev.n.ChainageM) / span;
                var pick = free[Math.Clamp((int)Math.Round(t * (free.Count - 1)), 0, free.Count - 1)];
                return new NumberSuggestion(pick.ToString(),
                    $"Nhà nằm giữa số {p} và {n}, {parityLabel}, {at}, còn số trống → đề xuất số {pick}",
                    free.Where(x => x != pick).Select(x => x.ToString()).ToList(), p.ToString(), n.ToString(), false);
            }
            var sub = NextSuffix(p.Main, used, input.Style);
            var alts = HouseNumber.SuffixSequence(input.Style).Select(s => $"{p.Main}{s}")
                .Where(s => !used.Contains(s) && s != sub).Take(2).ToList();
            return new NumberSuggestion(sub,
                $"Nhà nằm giữa số {p} và {n}, {parityLabel}, {at}, không còn số trống → đề xuất số phụ {sub}",
                alts, p.ToString(), n.ToString(), true);
        }
    }

    private static List<int> FreeBetween(int lowExclusive, int highExclusive, Parity parity, HashSet<int> usedMain)
    {
        var list = new List<int>();
        for (var x = lowExclusive + 1; x < highExclusive; x++)
            if (x > 0 && ParityRules.Matches(x, parity) && !usedMain.Contains(x)) list.Add(x);
        return list;
    }

    private static string NextSuffix(int main, HashSet<string> used, SubSuffixStyle style)
        => HouseNumber.SuffixSequence(style).Select(s => $"{main}{s}").First(s => !used.Contains(s));

    private static int ByDistance(SuggestInput input, int first, int minExclusive, HashSet<int> usedMain)
    {
        var n = (int)Math.Round(input.ChainageM / Math.Max(0.1, input.DistanceUnitM));
        if (!ParityRules.Matches(n, input.Parity)) n++;
        if (n < first) n = first;
        while (n <= minExclusive || usedMain.Contains(n)) n += 2;
        return n;
    }

    private static List<string> Alternatives(Parity parity, int num, HashSet<int> usedMain)
        => new[] { num + 2, num + 4 }.Where(x => !usedMain.Contains(x) && ParityRules.Matches(x, parity)).Select(x => x.ToString()).ToList();
}
