// Dart port of backend Application/Numbering (HouseNumber, ParityRules, GeoMath.Locate, NumberSuggester)
// so the survey form can suggest numbers offline (§9, DD-05). Keep in sync with the C# version.
import 'dart:math' as math;

enum Parity { odd, even }

enum Side { left, right }

Side? sideFrom(String? s) => s == 'Left' ? Side.left : s == 'Right' ? Side.right : null;
String sideName(Side s) => s == Side.left ? 'Left' : 'Right';

class HouseNumber {
  final int main;
  final String? suffix;
  const HouseNumber(this.main, this.suffix);

  bool get isSub => suffix != null && suffix!.isNotEmpty;
  Parity get parity => main % 2 == 0 ? Parity.even : Parity.odd;
  @override
  String toString() => '$main${suffix ?? ''}';

  static final _re = RegExp(r'^(?:SỐ\s*|SO\s*|SN\s*|NO\.?\s*)?(\d{1,6})\s*([A-Z]|/\s*\d{1,3})?$');

  static HouseNumber? tryParse(String? s) {
    if (s == null || s.trim().isEmpty) return null;
    final m = _re.firstMatch(s.trim().toUpperCase());
    if (m == null) return null;
    final suffix = (m.group(2) ?? '').replaceAll(' ', '');
    return HouseNumber(int.parse(m.group(1)!), suffix.isEmpty ? null : suffix);
  }

  static String normalize(String? s) => tryParse(s)?.toString() ?? (s ?? '').trim().toUpperCase();

  static Iterable<String> suffixSequence(bool slash) sync* {
    if (!slash) {
      for (var c = 65; c <= 90; c++) {
        yield String.fromCharCode(c);
      }
    } else {
      for (var i = 1; i <= 99; i++) {
        yield '/$i';
      }
    }
  }
}

class ParityRules {
  static Parity parityOf(Side side, Side oddSide) => side == oddSide ? Parity.odd : Parity.even;
  static bool matches(int n, Parity p) => (n % 2 == 0) == (p == Parity.even);
  static int firstOf(Parity p, int start) => matches(start, p) ? start : start + 1;
}

class LinePosition {
  final double chainageM, distanceM, lengthM;
  final Side side;
  const LinePosition(this.chainageM, this.side, this.distanceM, this.lengthM);
}

/// Linear referencing on WGS84 with a local equirectangular projection (same as backend GeoMath).
class GeoMath {
  static const double r = 6371008.8;

  static double distanceM(double lng1, double lat1, double lng2, double lat2) {
    final dLat = (lat2 - lat1) * math.pi / 180;
    final dLng = (lng2 - lng1) * math.pi / 180;
    final a = math.sin(dLat / 2) * math.sin(dLat / 2) +
        math.cos(lat1 * math.pi / 180) * math.cos(lat2 * math.pi / 180) * math.sin(dLng / 2) * math.sin(dLng / 2);
    return 2 * r * math.asin(math.min(1, math.sqrt(a)));
  }

  /// [line] as [[lng,lat],...]. Returns chainage from the start, side relative to the drawing direction, perpendicular distance.
  static LinePosition? locate(List<List<double>> line, double lng, double lat) {
    if (line.length < 2) return null;
    final k = math.cos(lat * math.pi / 180);
    List<double> p(List<double> c) => [(c[0] - lng) * math.pi / 180 * r * k, (c[1] - lat) * math.pi / 180 * r];
    final pts = line.map(p).toList();
    var best = double.infinity, bestCh = 0.0, total = 0.0;
    Side side = Side.left;
    for (var i = 0; i < pts.length - 1; i++) {
      final a = pts[i], b = pts[i + 1];
      final dx = b[0] - a[0], dy = b[1] - a[1];
      final len = math.sqrt(dx * dx + dy * dy);
      if (len == 0) continue;
      // Point is the origin (0,0) in projected coordinates.
      var t = ((0 - a[0]) * dx + (0 - a[1]) * dy) / (len * len);
      t = t.clamp(0.0, 1.0);
      final px = a[0] + t * dx, py = a[1] + t * dy;
      final d = math.sqrt(px * px + py * py);
      if (d < best) {
        best = d;
        bestCh = total + t * len;
        final cross = dx * (0 - a[1]) - dy * (0 - a[0]);
        side = cross >= 0 ? Side.left : Side.right;
      }
      total += len;
    }
    double r2(double v) => (v * 100).roundToDouble() / 100;
    return LinePosition(r2(bestCh), side, r2(best), r2(total));
  }
}

class NumberedNeighbor {
  final String id;
  final String number;
  final double chainageM;
  const NumberedNeighbor(this.id, this.number, this.chainageM);
}

class NumberSuggestion {
  final String number;
  final String reason;
  final List<String> alternatives;
  final String? prev, next;
  final bool isSub;
  const NumberSuggestion(this.number, this.reason, this.alternatives, this.prev, this.next, this.isSub);
}

/// §9 Gợi ý số nhà: free number of the right parity between the neighbours, else a sub-number, else the next number.
class NumberSuggester {
  static NumberSuggestion suggest({
    required double chainageM,
    required Parity parity,
    required List<NumberedNeighbor> neighbors,
    bool slashStyle = false,
    bool byDistance = false,
    double distanceUnitM = 2,
    int startNumber = 1,
  }) {
    final parityLabel = parity == Parity.odd ? 'phía lẻ' : 'phía chẵn';
    final at = 'cách điểm đầu tuyến ${chainageM.toStringAsFixed(0)} m';
    final parsed = <(NumberedNeighbor, HouseNumber)>[];
    for (final n in neighbors) {
      final hn = HouseNumber.tryParse(n.number);
      if (hn != null && ParityRules.matches(hn.main, parity)) parsed.add((n, hn));
    }
    parsed.sort((a, b) {
      final c = a.$1.chainageM.compareTo(b.$1.chainageM);
      if (c != 0) return c;
      final m = a.$2.main.compareTo(b.$2.main);
      return m != 0 ? m : (a.$2.suffix ?? '').compareTo(b.$2.suffix ?? '');
    });
    final used = parsed.map((x) => x.$2.toString().toUpperCase()).toSet();
    final usedMain = parsed.where((x) => !x.$2.isSub).map((x) => x.$2.main).toSet();
    final first = ParityRules.firstOf(parity, math.max(1, startNumber));
    final prevs = parsed.where((x) => x.$1.chainageM <= chainageM).toList();
    final nexts = parsed.where((x) => x.$1.chainageM > chainageM).toList();
    final prev = prevs.isEmpty ? null : prevs.last;
    final next = nexts.isEmpty ? null : nexts.first;

    int byDist(int minExclusive) {
      var n = (chainageM / math.max(0.1, distanceUnitM)).round();
      if (!ParityRules.matches(n, parity)) n++;
      if (n < first) n = first;
      while (n <= minExclusive || usedMain.contains(n)) {
        n += 2;
      }
      return n;
    }

    List<String> alternatives(int num) =>
        [num + 2, num + 4].where((x) => !usedMain.contains(x) && ParityRules.matches(x, parity)).map((x) => '$x').toList();
    List<int> freeBetween(int low, int high) => [
          for (var x = low + 1; x < high; x++)
            if (x > 0 && ParityRules.matches(x, parity) && !usedMain.contains(x)) x
        ];
    String nextSuffix(int main) => HouseNumber.suffixSequence(slashStyle).map((s) => '$main$s').firstWhere((s) => !used.contains(s));

    if (prev == null && next == null) {
      final num = byDistance ? byDist(0) : first;
      return NumberSuggestion('$num',
          'Chưa có nhà nào được đánh số ở $parityLabel, nhà $at → đề xuất số $num${byDistance ? ' (theo khoảng cách)' : ' (số đầu tiên)'}',
          alternatives(num), null, null, false);
    }
    if (prev != null && next == null) {
      final p = prev.$2;
      var num = p.main + 2;
      if (byDistance) num = math.max(num, byDist(p.main));
      while (usedMain.contains(num)) {
        num += 2;
      }
      return NumberSuggestion('$num', 'Nhà nằm sau số $p (nhà cuối cùng $parityLabel), $at → đề xuất số kế tiếp $num', alternatives(num), '$p', null, false);
    }
    if (prev == null && next != null) {
      final n = next.$2;
      final free = freeBetween(first - 2, n.main);
      if (free.isNotEmpty) {
        final pick = free.last;
        return NumberSuggestion('$pick', 'Nhà nằm trước số $n (đầu tuyến, $parityLabel), $at, còn số trống → đề xuất số $pick',
            free.where((x) => x != pick).map((x) => '$x').toList(), null, '$n', false);
      }
      final sub = nextSuffix(n.main);
      return NumberSuggestion(sub,
          'Nhà nằm trước số $n ở đầu tuyến ($parityLabel), $at, không còn số trống phía trước → đề xuất số phụ $sub; cần xem xét điều chỉnh phương án đánh số đầu tuyến',
          const [], null, '$n', true);
    }
    final p = prev!.$2, n = next!.$2;
    final free = freeBetween(p.main, n.main);
    if (free.isNotEmpty) {
      final span = next.$1.chainageM - prev.$1.chainageM;
      final t = span <= 0 ? 0.5 : (chainageM - prev.$1.chainageM) / span;
      final pick = free[(t * (free.length - 1)).round().clamp(0, free.length - 1)];
      return NumberSuggestion('$pick', 'Nhà nằm giữa số $p và $n, $parityLabel, $at, còn số trống → đề xuất số $pick',
          free.where((x) => x != pick).map((x) => '$x').toList(), '$p', '$n', false);
    }
    final sub = nextSuffix(p.main);
    final alts = HouseNumber.suffixSequence(slashStyle).map((s) => '${p.main}$s').where((s) => !used.contains(s) && s != sub).take(2).toList();
    return NumberSuggestion(sub, 'Nhà nằm giữa số $p và $n, $parityLabel, $at, không còn số trống → đề xuất số phụ $sub', alts, '$p', '$n', true);
  }
}

/// Vietnamese accent folding for offline search ("Hùng Vương" ~ "hung vuong").
String vnKey(String? s) {
  if (s == null) return '';
  const from = 'àáạảãâầấậẩẫăằắặẳẵèéẹẻẽêềếệểễìíịỉĩòóọỏõôồốộổỗơờớợởỡùúụủũưừứựửữỳýỵỷỹđ';
  const to = 'aaaaaaaaaaaaaaaaaeeeeeeeeeeeiiiiiooooooooooooooooouuuuuuuuuuuyyyyyd';
  final b = StringBuffer();
  for (final ch in s.toLowerCase().split('')) {
    final i = from.indexOf(ch);
    b.write(i >= 0 ? to[i] : ch);
  }
  return b.toString().replaceAll(RegExp(r'\s+'), ' ').trim();
}

/// Street key: drops "đường/phố/hẻm…" prefixes so "Đường Hùng Vương" == "Hùng Vương".
/// Mirrors backend VnText.StreetKey.
String streetKey(String? s) => vnKey(vnKey(s).replaceAll('.', ' ').replaceAll(',', ' '))
    .replaceFirst(RegExp(r'^(duong|d|hxh|hem xe hoi|hem|kiet|ngo|ngach|pho|tuyen)\s+'), '')
    .replaceAll(RegExp(r'\s+'), ' ')
    .trim();
