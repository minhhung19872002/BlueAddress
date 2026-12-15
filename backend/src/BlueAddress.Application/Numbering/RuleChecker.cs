using BlueAddress.Domain;

namespace BlueAddress.Application.Numbering;

public record RuleHouse(Guid Id, Guid StreetId, Guid? ParentStreetId, string? Number, Parity? DeclaredSide, Side? ComputedSide,
    double? ChainageM, double? DistanceToStreetM);

public record RuleFinding(WarningType Type, Guid HouseId, Guid? RelatedHouseId, Guid StreetId, string Message, string Fingerprint);

/// <summary>§9 "Phát hiện trùng số, sai quy tắc" — rule checks over all houses of one street.</summary>
public static class RuleChecker
{
    public const double FarThresholdM = 100;

    public static List<RuleFinding> Check(IReadOnlyList<RuleHouse> houses, Side oddSide, double farThresholdM = FarThresholdM)
    {
        var findings = new List<RuleFinding>();
        var numbered = houses.Where(h => HouseNumber.TryParse(h.Number, out _)).ToList();

        // Duplicate: same street, same alley level, same normalized number.
        foreach (var g in numbered.GroupBy(h => (h.StreetId, h.ParentStreetId, N: HouseNumber.Normalize(h.Number))).Where(g => g.Count() > 1))
        {
            var list = g.OrderBy(h => h.Id).ToList();
            for (var i = 1; i < list.Count; i++)
                findings.Add(new(WarningType.Duplicate, list[i].Id, list[0].Id, g.Key.StreetId,
                    $"Số {g.Key.N} trùng với một hồ sơ khác trên cùng tuyến", $"dup:{list[i].Id}:{g.Key.N}"));
        }

        foreach (var h in numbered)
        {
            HouseNumber.TryParse(h.Number, out var hn);
            // Wrong parity: compare number parity with declared side, or with computed side if not declared.
            Parity? expected = h.DeclaredSide ?? (h.ComputedSide is { } cs ? ParityRules.ParityOf(cs, oddSide) : null);
            if (expected is { } e && hn.Parity != e)
                findings.Add(new(WarningType.WrongParity, h.Id, null, h.StreetId,
                    $"Số {hn} là số {(hn.Parity == Parity.Odd ? "lẻ" : "chẵn")} nhưng nhà nằm phía {(e == Parity.Odd ? "lẻ" : "chẵn")}", $"par:{h.Id}:{hn}"));
            if (hn.IsSub && !numbered.Any(o => o.Id != h.Id && o.ParentStreetId == h.ParentStreetId && HouseNumber.TryParse(o.Number, out var on) && on.Main == hn.Main && !on.IsSub))
                findings.Add(new(WarningType.SubWithoutMain, h.Id, null, h.StreetId, $"Số phụ {hn} không có số chính {hn.Main}", $"sub:{h.Id}:{hn}"));
        }

        foreach (var h in houses.Where(h => h.DistanceToStreetM > farThresholdM))
            findings.Add(new(WarningType.FarFromStreet, h.Id, null, h.StreetId, $"Nhà cách tuyến {h.DistanceToStreetM:0} m (> {farThresholdM:0} m)", $"far:{h.Id}"));

        // Wrong order: on each parity side, numbers must increase with chainage.
        foreach (var side in numbered.Where(h => h.ChainageM is not null).GroupBy(h => (h.ParentStreetId, P: HouseNumber.TryParse(h.Number, out var x) ? x.Parity : Parity.Odd)))
        {
            var ordered = side.OrderBy(h => h.ChainageM).ToList();
            for (var i = 1; i < ordered.Count - 0; i++)
            {
                HouseNumber.TryParse(ordered[i - 1].Number, out var a);
                HouseNumber.TryParse(ordered[i].Number, out var b);
                // Flag house b if it is smaller than both neighbours' trend (a > b and next >= a) to avoid double-flagging.
                if (b.Main < a.Main)
                {
                    var next = i + 1 < ordered.Count && HouseNumber.TryParse(ordered[i + 1].Number, out var c) ? c.Main : int.MaxValue;
                    var culprit = next >= a.Main ? ordered[i] : ordered[i - 1];
                    findings.Add(new(WarningType.WrongOrder, culprit.Id, culprit.Id == ordered[i].Id ? ordered[i - 1].Id : ordered[i].Id, culprit.StreetId,
                        $"Sai thứ tự: số {b} nằm sau số {a} theo hướng đánh số", $"ord:{culprit.Id}:{a}:{b}"));
                }
            }
        }
        return findings.DistinctBy(f => f.Fingerprint).ToList();
    }
}
