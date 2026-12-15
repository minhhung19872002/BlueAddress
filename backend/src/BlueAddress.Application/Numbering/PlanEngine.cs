using BlueAddress.Domain;

namespace BlueAddress.Application.Numbering;

public record PlanConfig(bool SplitOddEven, Side OddSide, int StartNumber, int Step, NumberingMethod Method, double DistanceUnitM,
    double? FromChainageM = null, double? ToChainageM = null);

public record PlanHouse(Guid HouseId, Side? Side, double? ChainageM, string? OldNumber, string? ProposedNumber = null, bool IsManualOverride = false, bool HasLocation = true);

public record PlanIssue(Guid HouseId, string Code, string Message, string Severity);

/// <summary>PA-02 number generation and PA-03 validation.</summary>
public static class PlanEngine
{
    /// <summary>Generate proposed numbers. Manual overrides are kept.</summary>
    public static Dictionary<Guid, string> Generate(PlanConfig cfg, IReadOnlyList<PlanHouse> houses)
    {
        var result = new Dictionary<Guid, string>();
        var located = houses.Where(h => h.ChainageM is not null).ToList();
        if (!cfg.SplitOddEven)
        {
            var step = Math.Max(1, cfg.Step);
            var n = Math.Max(1, cfg.StartNumber);
            var prev = 0;
            foreach (var h in located.OrderBy(h => h.ChainageM))
            {
                var num = cfg.Method == NumberingMethod.Distance ? Math.Max(prev + 1, (int)Math.Round(h.ChainageM!.Value / cfg.DistanceUnitM)) : n;
                if (num < 1) num = 1;
                if (h.IsManualOverride && h.ProposedNumber is not null) { result[h.HouseId] = h.ProposedNumber; }
                else result[h.HouseId] = num.ToString();
                prev = num; n = num + step;
            }
            return result;
        }

        foreach (var parity in new[] { Parity.Odd, Parity.Even })
        {
            var side = ParityRules.SideOf(parity, cfg.OddSide);
            var step = cfg.Step <= 0 ? 2 : (cfg.Step % 2 == 0 ? cfg.Step : cfg.Step + 1);
            var n = ParityRules.FirstOf(parity, Math.Max(1, cfg.StartNumber));
            var prev = 0;
            foreach (var h in located.Where(h => h.Side == side).OrderBy(h => h.ChainageM))
            {
                int num;
                if (cfg.Method == NumberingMethod.Distance)
                {
                    num = (int)Math.Round(h.ChainageM!.Value / Math.Max(0.1, cfg.DistanceUnitM));
                    if (!ParityRules.Matches(num, parity)) num++;
                    if (num < ParityRules.FirstOf(parity, 1)) num = ParityRules.FirstOf(parity, 1);
                    while (num <= prev) num += 2;
                }
                else num = n;
                if (h.IsManualOverride && h.ProposedNumber is not null) result[h.HouseId] = h.ProposedNumber;
                else result[h.HouseId] = num.ToString();
                prev = num; n = num + step;
            }
        }
        return result;
    }

    /// <summary>
    /// PA-03: duplicates (within plan and with houses outside the plan on the same street), missing side,
    /// wrong parity, wrong order along chainage, out of scope, missing coordinates.
    /// </summary>
    public static List<PlanIssue> Validate(PlanConfig cfg, IReadOnlyList<PlanHouse> items, IReadOnlyCollection<string> outsideNumbers)
    {
        var issues = new List<PlanIssue>();
        var outside = outsideNumbers.Select(HouseNumber.Normalize).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var g in items.Where(i => !string.IsNullOrWhiteSpace(i.ProposedNumber)).GroupBy(i => HouseNumber.Normalize(i.ProposedNumber)))
        {
            if (g.Count() > 1)
                foreach (var i in g) issues.Add(new(i.HouseId, "DUPLICATE_IN_PLAN", $"Số {g.Key} bị trùng trong phương án ({g.Count()} nhà)", "Nghiêm trọng"));
            if (outside.Contains(g.Key))
                foreach (var i in g) issues.Add(new(i.HouseId, "DUPLICATE_OUTSIDE", $"Số {g.Key} trùng với nhà ngoài phương án trên cùng tuyến", "Nghiêm trọng"));
        }
        foreach (var i in items)
        {
            if (!i.HasLocation || i.ChainageM is null) issues.Add(new(i.HouseId, "NO_LOCATION", "Nhà chưa có tọa độ", "Nghiêm trọng"));
            if (i.Side is null && cfg.SplitOddEven) issues.Add(new(i.HouseId, "NO_SIDE", "Thiếu thông tin bên đường", "Nghiêm trọng"));
            if (string.IsNullOrWhiteSpace(i.ProposedNumber)) issues.Add(new(i.HouseId, "NO_NUMBER", "Chưa có số đề xuất", "Nghiêm trọng"));
            else if (!HouseNumber.TryParse(i.ProposedNumber, out _)) issues.Add(new(i.HouseId, "BAD_FORMAT", $"Số '{i.ProposedNumber}' không đúng định dạng", "Nghiêm trọng"));
            if (cfg.SplitOddEven && i.Side is not null && HouseNumber.TryParse(i.ProposedNumber, out var hn))
            {
                var expected = ParityRules.ParityOf(i.Side.Value, cfg.OddSide);
                if (hn.Parity != expected)
                    issues.Add(new(i.HouseId, "WRONG_PARITY", $"Số {hn} sai chẵn/lẻ: bên đường này phải là số {(expected == Parity.Odd ? "lẻ" : "chẵn")}", "Nghiêm trọng"));
            }
            if (i.ChainageM is not null && ((cfg.FromChainageM is not null && i.ChainageM < cfg.FromChainageM) || (cfg.ToChainageM is not null && i.ChainageM > cfg.ToChainageM)))
                issues.Add(new(i.HouseId, "OUT_OF_SCOPE", "Nhà nằm ngoài phạm vi phương án", "Cảnh báo"));
        }
        // Order check per side: numbers must increase with chainage.
        foreach (var side in items.Where(i => i.Side is not null || !cfg.SplitOddEven).GroupBy(i => cfg.SplitOddEven ? i.Side : null))
        {
            HouseNumber? last = null;
            foreach (var i in side.Where(i => i.ChainageM is not null).OrderBy(i => i.ChainageM))
            {
                if (!HouseNumber.TryParse(i.ProposedNumber, out var hn)) continue;
                if (last is { } l && (hn.Main < l.Main || (hn.Main == l.Main && string.CompareOrdinal(hn.Suffix ?? "", l.Suffix ?? "") < 0)))
                    issues.Add(new(i.HouseId, "WRONG_ORDER", $"Sai thứ tự: số {hn} đứng sau số {l} theo hướng tuyến", "Nghiêm trọng"));
                last = hn;
            }
        }
        return issues;
    }
}
