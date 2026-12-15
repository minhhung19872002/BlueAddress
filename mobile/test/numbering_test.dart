// Mirrors backend UnitTests/NumberingTests (§9 gợi ý số) so the offline suggestion matches the server.
import 'package:blueaddress_mobile/domain/numbering.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  group('HouseNumber', () {
    test('parses main, letter and slash sub numbers', () {
      expect(HouseNumber.tryParse('15')!.toString(), '15');
      expect(HouseNumber.tryParse(' 15a ')!.toString(), '15A');
      expect(HouseNumber.tryParse('15 / 1')!.toString(), '15/1');
      expect(HouseNumber.tryParse('Số 27')!.main, 27);
      expect(HouseNumber.tryParse('15A')!.isSub, isTrue);
      expect(HouseNumber.tryParse('abc'), isNull);
      expect(HouseNumber.tryParse(''), isNull);
    });
    test('normalize keeps unknown text uppercased', () {
      expect(HouseNumber.normalize('12b'), '12B');
      expect(HouseNumber.normalize('lô x'), 'LÔ X');
    });
  });

  group('ParityRules', () {
    test('odd side follows street setting', () {
      expect(ParityRules.parityOf(Side.left, Side.left), Parity.odd);
      expect(ParityRules.parityOf(Side.right, Side.left), Parity.even);
      expect(ParityRules.firstOf(Parity.even, 1), 2);
      expect(ParityRules.matches(7, Parity.odd), isTrue);
    });
  });

  group('GeoMath', () {
    // West → east line ~222 m long at the equator-ish latitude of Tân An.
    final line = [
      [106.4100, 10.5300],
      [106.4120, 10.5300],
    ];
    test('locate gives chainage, side and distance', () {
      final north = GeoMath.locate(line, 106.4110, 10.5301)!;
      expect(north.chainageM, closeTo(109.4, 2));
      expect(north.distanceM, closeTo(11.1, 0.5));
      expect(north.side, Side.left); // north of an eastbound line = left
      final south = GeoMath.locate(line, 106.4110, 10.5299)!;
      expect(south.side, Side.right);
    });
    test('distance', () {
      expect(GeoMath.distanceM(106.41, 10.53, 106.41, 10.531), closeTo(111.2, 0.5));
    });
  });

  group('NumberSuggester', () {
    test('first house on a side gets the first number of that parity', () {
      final r = NumberSuggester.suggest(chainageM: 10, parity: Parity.odd, neighbors: const []);
      expect(r.number, '1');
      final e = NumberSuggester.suggest(chainageM: 10, parity: Parity.even, neighbors: const []);
      expect(e.number, '2');
    });
    test('after the last house → next number', () {
      final r = NumberSuggester.suggest(chainageM: 50, parity: Parity.odd, neighbors: const [NumberedNeighbor('a', '1', 5), NumberedNeighbor('b', '3', 20)]);
      expect(r.number, '5');
      expect(r.prev, '3');
    });
    test('free number between neighbours', () {
      final r = NumberSuggester.suggest(chainageM: 30, parity: Parity.odd, neighbors: const [NumberedNeighbor('a', '3', 10), NumberedNeighbor('b', '7', 50)]);
      expect(r.number, '5');
      expect(r.isSub, isFalse);
    });
    test('no free number → sub number (letter or slash)', () {
      const n = [NumberedNeighbor('a', '3', 10), NumberedNeighbor('b', '5', 50)];
      expect(NumberSuggester.suggest(chainageM: 30, parity: Parity.odd, neighbors: n).number, '3A');
      expect(NumberSuggester.suggest(chainageM: 30, parity: Parity.odd, neighbors: n, slashStyle: true).number, '3/1');
      const n2 = [NumberedNeighbor('a', '3', 10), NumberedNeighbor('c', '3A', 20), NumberedNeighbor('b', '5', 50)];
      expect(NumberSuggester.suggest(chainageM: 30, parity: Parity.odd, neighbors: n2).number, '3B');
    });
    test('wrong-parity neighbours are ignored', () {
      final r = NumberSuggester.suggest(chainageM: 30, parity: Parity.even, neighbors: const [NumberedNeighbor('a', '3', 10), NumberedNeighbor('b', '5', 50)]);
      expect(r.number, '2');
    });
    test('before the first house with no free number → sub of next', () {
      final r = NumberSuggester.suggest(chainageM: 2, parity: Parity.odd, neighbors: const [NumberedNeighbor('a', '1', 10)]);
      expect(r.number, '1A');
      expect(r.isSub, isTrue);
    });
    test('distance method', () {
      final r = NumberSuggester.suggest(chainageM: 41, parity: Parity.odd, neighbors: const [], byDistance: true);
      expect(r.number, '21');
    });
  });

  group('text keys', () {
    test('vnKey folds accents', () => expect(vnKey('Hùng  Vương Đông'), 'hung vuong dong'));
    test('streetKey drops prefixes like the server', () {
      expect(streetKey('Đường Hùng Vương'), 'hung vuong');
      expect(streetKey('Hẻm xe hơi 12'), '12');
      expect(streetKey('Đ. Trần Hưng Đạo'), 'tran hung dao');
    });
  });
}
