using BlueAddress.Application.Common;
using BlueAddress.Application.Numbering;
using BlueAddress.Domain;
using FluentAssertions;

namespace BlueAddress.UnitTests;

/// <summary>§9 Gợi ý số nhà (tình huống 14) — the SPEC's required cases.</summary>
public class NumberSuggesterTests
{
    private static NumberedNeighbor N(string num, double ch) => new(Guid.NewGuid(), num, ch);

    [Fact]
    public void Free_number_between_neighbours()
    {
        var r = NumberSuggester.Suggest(new SuggestInput(30, Parity.Odd, [N("11", 10), N("15", 50)]));
        r.Number.Should().Be("13");
        r.IsSub.Should().BeFalse();
        r.PrevNumber.Should().Be("11");
        r.NextNumber.Should().Be("15");
    }

    [Fact]
    public void No_free_number_gives_sub_number_A()
    {
        var r = NumberSuggester.Suggest(new SuggestInput(30, Parity.Odd, [N("13", 10), N("15", 50)]));
        r.Number.Should().Be("13A");
        r.IsSub.Should().BeTrue();
        r.Reason.Should().Contain("số phụ");
    }

    [Fact]
    public void Second_sub_number_is_B_or_slash_2()
    {
        NumberSuggester.Suggest(new SuggestInput(35, Parity.Odd, [N("13", 10), N("13A", 25), N("15", 50)])).Number.Should().Be("13B");
        NumberSuggester.Suggest(new SuggestInput(35, Parity.Odd, [N("13", 10), N("13/1", 25), N("15", 50)], SubSuffixStyle.Slash)).Number.Should().Be("13/2");
    }

    [Fact]
    public void Start_of_street_before_first_house()
    {
        NumberSuggester.Suggest(new SuggestInput(5, Parity.Odd, [N("5", 30), N("7", 50)])).Number.Should().Be("3");
        var full = NumberSuggester.Suggest(new SuggestInput(5, Parity.Odd, [N("1", 30), N("3", 50)]));
        full.Number.Should().Be("1A");
        full.Reason.Should().Contain("đầu tuyến");
    }

    [Fact]
    public void End_of_street_after_last_house()
    {
        var r = NumberSuggester.Suggest(new SuggestInput(500, Parity.Even, [N("2", 10), N("40", 400)]));
        r.Number.Should().Be("42");
        r.PrevNumber.Should().Be("40");
    }

    [Fact]
    public void Even_side_ignores_odd_neighbours()
    {
        var r = NumberSuggester.Suggest(new SuggestInput(30, Parity.Even, [N("11", 10), N("13", 50), N("10", 10), N("16", 50)]));
        r.Number.Should().BeOneOf("12", "14");
    }

    [Fact]
    public void Empty_side_starts_at_first_number_or_by_distance()
    {
        NumberSuggester.Suggest(new SuggestInput(80, Parity.Even, [])).Number.Should().Be("2");
        NumberSuggester.Suggest(new SuggestInput(80, Parity.Odd, [], Method: NumberingMethod.Distance, DistanceUnitM: 2)).Number.Should().Be("41");
    }

    [Fact]
    public void Reversed_street_changes_chainage_and_side()
    {
        var line = GeoMath.Factory.CreateLineString([new(106.40, 10.54), new(106.41, 10.54)]);
        var p = GeoMath.Pt(106.403, 10.5401); // north of a west→east line
        var a = GeoMath.Locate(line, p);
        var b = GeoMath.Locate(GeoMath.Reverse(line), p);
        a.Side.Should().Be(Side.Left);
        b.Side.Should().Be(Side.Right);
        (a.ChainageM + b.ChainageM).Should().BeApproximately(a.LengthM, 0.5);
        // With OddSide = Left, the same house becomes even after reversal.
        ParityRules.ParityOf(a.Side, Side.Left).Should().Be(Parity.Odd);
        ParityRules.ParityOf(b.Side, Side.Left).Should().Be(Parity.Even);
    }
}

public class GeoMathTests
{
    [Fact]
    public void Length_of_one_thousandth_degree_longitude_near_10N()
    {
        var line = GeoMath.Factory.CreateLineString([new(106.40, 10.54), new(106.41, 10.54)]);
        GeoMath.LengthM(line).Should().BeApproximately(1094.6, 3);
    }

    [Fact]
    public void PointAt_round_trips_with_Locate()
    {
        var line = GeoMath.Factory.CreateLineString([new(106.40, 10.54), new(106.405, 10.541), new(106.41, 10.54)]);
        var p = GeoMath.PointAt(line, 300, Side.Right, 15);
        var pos = GeoMath.Locate(line, p);
        pos.ChainageM.Should().BeApproximately(300, 1.5);
        pos.Side.Should().Be(Side.Right);
        pos.DistanceM.Should().BeApproximately(15, 1);
    }
}

public class HouseNumberTests
{
    [Theory]
    [InlineData("15", 15, null)]
    [InlineData(" 15a ", 15, "A")]
    [InlineData("15/2", 15, "/2")]
    [InlineData("Số 7B", 7, "B")]
    public void Parses_main_and_suffix(string input, int main, string? suffix)
    {
        HouseNumber.TryParse(input, out var n).Should().BeTrue();
        n.Main.Should().Be(main);
        n.Suffix.Should().Be(suffix);
    }

    [Fact]
    public void Invalid_numbers_fail() => HouseNumber.TryParse("abc", out _).Should().BeFalse();
}

public class VnTextTests
{
    [Fact]
    public void Street_key_strips_prefixes_and_accents()
    {
        VnText.StreetKey("Đường Hùng Vương").Should().Be(VnText.StreetKey("hung vuong"));
        VnText.StreetKey("Đ. Hùng Vương").Should().Be(VnText.StreetKey("HÙNG VƯƠNG"));
    }

    [Fact]
    public void Masks_pii()
    {
        VnText.MaskId("072200001234").Should().NotContain("0001");
        VnText.MaskPhone("0912345678").Should().EndWith("678").And.Contain("*");
    }
}

public class TabularReaderTests
{
    [Fact]
    public void DM06_Csv_skips_title_rows_and_detects_semicolon()
    {
        var csv = "DANH SÁCH HỘ DÂN KHU PHỐ 3\nSTT;Khu phố;Tên đường;Số nhà\n1;KP3;Hùng Vương;901\n2;KP3;\"Trần Hưng Đạo; nhánh\";5\n";
        var d = BlueAddress.Infrastructure.Import.TabularReader.Read("x.csv", System.Text.Encoding.UTF8.GetBytes(csv));
        Assert.Equal(["STT", "Khu phố", "Tên đường", "Số nhà"], d.Columns);
        Assert.Equal(2, d.Rows.Count);
        Assert.Equal("Trần Hưng Đạo; nhánh", d.Rows[1]["Tên đường"]);
    }

    [Fact]
    public void DM06_Automap_vietnamese_headers()
    {
        var m = BlueAddress.Infrastructure.Import.ImportService.AutoMap(["STT", "Khu phố", "Tên đường", "Số nhà", "Họ và tên chủ hộ", "Số CCCD", "SĐT", "Vĩ độ", "Kinh độ"]);
        Assert.Equal("Tên đường", m["street"]);
        Assert.Equal("Số nhà", m["currentNumber"]);
        Assert.Equal("Số CCCD", m["ownerIdNumber"]);
        Assert.Equal("SĐT", m["ownerPhone"]);
        Assert.Equal("Vĩ độ", m["lat"]);
        Assert.Equal("Kinh độ", m["lng"]);
    }
}
