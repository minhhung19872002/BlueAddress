import 'dart:convert';

import 'package:uuid/uuid.dart';

import '../domain/numbering.dart';
import 'api.dart';
import 'db.dart';
import 'sync.dart';

class StreetInfo {
  StreetInfo(this.m) : geometry = (m['geometry'] as List?)?.map((c) => (c as List).map((v) => (v as num).toDouble()).toList()).toList();
  final Map<String, dynamic> m;
  final List<List<double>>? geometry;
  String get id => m['id'] as String;
  String get name => m['name'] as String;
  Side get oddSide => m['oddSide'] == 'Right' ? Side.right : Side.left;
  String? get parentStreetId => m['parentStreetId'] as String?;
  List<String> get aliases => ((m['aliases'] as List?) ?? const []).cast<String>();
}

class NearStreet {
  NearStreet(this.street, this.pos);
  final StreetInfo street;
  final LinePosition pos;
}

class LocalSuggestion {
  LocalSuggestion(this.s, {required this.offline});
  final NumberSuggestion s;
  final bool offline;
}

/// Offline house logic for the survey form (DD-05) on top of the local SQLite mirror.
class HouseRepo {
  HouseRepo(this.db, this.sync, this.api);
  final LocalDb db;
  final SyncService sync;
  final Api api;
  static const _uuid = Uuid();

  Map<String, dynamic> get boot => sync.bootstrap ?? const {};
  List<StreetInfo> get streets => ((boot['streets'] as List?) ?? const []).map((s) => StreetInfo(s as Map<String, dynamic>)).toList();
  List<Map<String, dynamic>> get hamlets => ((boot['hamlets'] as List?) ?? const []).cast<Map<String, dynamic>>();
  Map<String, dynamic> get settings => (boot['settings'] as Map<String, dynamic>?) ?? const {};
  int get gpsThresholdM => (settings['gpsAccuracyThresholdM'] as num?)?.toInt() ?? 15;
  int get duplicateRadiusM => (settings['nearbyDuplicateRadiusM'] as num?)?.toInt() ?? 30;
  bool get slashStyle => settings['subSuffixStyle'] == 'Slash';

  StreetInfo? streetById(String? id) => id == null ? null : streets.where((s) => s.id == id).firstOrNull;
  String? hamletName(String? id) => hamlets.where((h) => h['id'] == id).firstOrNull?['name'] as String?;

  String label(String group, String? v) => v == null ? '' : ((boot['enums'] as Map?)?[group] as Map?)?[v]?.toString() ?? v;

  /// "Gợi ý tên đường": nearest streets to the GPS point (≤ 300 m), closest first.
  List<NearStreet> nearestStreets(double lng, double lat, {int take = 5, double maxM = 300}) {
    final list = <NearStreet>[];
    for (final s in streets) {
      if (s.geometry == null) continue;
      final p = GeoMath.locate(s.geometry!, lng, lat);
      if (p != null && p.distanceM <= maxM) list.add(NearStreet(s, p));
    }
    list.sort((a, b) => a.pos.distanceM.compareTo(b.pos.distanceM));
    return list.take(take).toList();
  }

  /// Accent-insensitive street search (name + aliases).
  List<StreetInfo> searchStreets(String q) {
    final k = streetKey(q);
    if (k.isEmpty) return streets;
    return streets.where((s) => [s.name, ...s.aliases].any((n) => streetKey(n).contains(k))).toList();
  }

  /// Hamlet containing the point (ray casting on the boundary ring).
  Map<String, dynamic>? hamletAt(double lng, double lat) {
    for (final h in hamlets) {
      final ring = (h['boundary'] as List?)?.map((c) => (c as List).map((v) => (v as num).toDouble()).toList()).toList();
      if (ring == null || ring.length < 3) continue;
      var inside = false;
      for (var i = 0, j = ring.length - 1; i < ring.length; j = i++) {
        final xi = ring[i][0], yi = ring[i][1], xj = ring[j][0], yj = ring[j][1];
        if (((yi > lat) != (yj > lat)) && (lng < (xj - xi) * (lat - yi) / (yj - yi) + xi)) inside = !inside;
      }
      if (inside) return h;
    }
    return null;
  }

  /// "Gợi ý chủ hộ / nhà ở gần trong bán kính 30 m" — computed offline to avoid duplicates.
  Future<List<(Map<String, dynamic>, double)>> nearbyHouses(double lng, double lat, {double? radiusM, String? excludeId}) async {
    final r = radiusM ?? duplicateRadiusM.toDouble();
    final dLat = r / 111320.0, dLng = r / (111320.0 * 0.98);
    final cands = await db.housesInBox(lng - dLng, lat - dLat, lng + dLng, lat + dLat, limit: 200);
    final out = <(Map<String, dynamic>, double)>[];
    for (final h in cands) {
      if (h['id'] == excludeId || h['lng'] == null) continue;
      final d = GeoMath.distanceM(lng, lat, (h['lng'] as num).toDouble(), (h['lat'] as num).toDouble());
      if (d <= r) out.add((h, d));
    }
    out.sort((a, b) => a.$2.compareTo(b.$2));
    return out;
  }

  /// "Gợi ý số nhà": online → server (authoritative); offline → same algorithm on local data, flagged "cần xác nhận lại".
  Future<LocalSuggestion?> suggestNumber({required String streetId, required double lng, required double lat, String? houseId, bool synced = false}) async {
    if (sync.online) {
      try {
        final r = await api.post<Map<String, dynamic>>(synced && houseId != null ? '/houses/$houseId/suggest-number' : '/houses/suggest-number',
            data: {'streetId': streetId, 'lng': lng, 'lat': lat});
        return LocalSuggestion(
            NumberSuggestion(r['number'] as String, r['reason'] as String, ((r['alternatives'] as List?) ?? const []).cast<String>(), r['prevNumber'] as String?,
                r['nextNumber'] as String?, r['isSub'] == true),
            offline: false);
      } on ApiError catch (e) {
        if (!e.isNetwork) rethrow;
      }
    }
    final st = streetById(streetId);
    if (st?.geometry == null) return null;
    final pos = GeoMath.locate(st!.geometry!, lng, lat)!;
    final parity = ParityRules.parityOf(pos.side, st.oddSide);
    final rows = await db.housesWhere('street_id = ? AND number IS NOT NULL', [streetId], limit: 5000);
    final neighbors = <NumberedNeighbor>[];
    for (final h in rows) {
      if (h['id'] == houseId || h['lng'] == null) continue;
      final p = GeoMath.locate(st.geometry!, (h['lng'] as num).toDouble(), (h['lat'] as num).toDouble());
      if (p == null || p.side != pos.side) continue;
      neighbors.add(NumberedNeighbor(h['id'] as String, h['currentNumber'] as String, p.chainageM));
    }
    return LocalSuggestion(NumberSuggester.suggest(chainageM: pos.chainageM, parity: parity, neighbors: neighbors, slashStyle: slashStyle), offline: true);
  }

  /// Same checks as the web form (HS-02), run locally so the surveyor sees them offline.
  Future<List<String>> validate(Map<String, dynamic> h) async {
    final w = <String>[];
    final numStr = h['currentNumber'] as String?;
    final st = streetById(h['streetId'] as String?);
    if (numStr != null && numStr.isNotEmpty) {
      final hn = HouseNumber.tryParse(numStr);
      if (hn == null) {
        w.add('Số nhà "$numStr" không đúng định dạng (VD: 15, 15A, 15/1)');
      } else if (st != null) {
        final dup = await db.housesWhere('street_id = ? AND number = ? AND id <> ?', [st.id, hn.toString(), h['id']], limit: 3);
        if (dup.isNotEmpty) w.add('Trùng số: ${hn.toString()} ${st.name} đã có (${dup.map((d) => d['houseCode'] ?? 'mới').join(', ')})');
        if (h['lng'] != null && st.geometry != null) {
          final pos = GeoMath.locate(st.geometry!, (h['lng'] as num).toDouble(), (h['lat'] as num).toDouble());
          if (pos != null) {
            final expect = ParityRules.parityOf(pos.side, st.oddSide);
            if (!ParityRules.matches(hn.main, expect)) w.add('Sai chẵn/lẻ: nhà nằm ở phía ${expect == Parity.odd ? 'lẻ' : 'chẵn'} nhưng số ${hn.main} là số ${hn.main.isEven ? 'chẵn' : 'lẻ'}');
            final far = (settings['farFromStreetM'] as num?) ?? 100;
            if (pos.distanceM > far) w.add('Nhà cách tim tuyến ${pos.distanceM.toStringAsFixed(0)} m (> $far m) — kiểm tra lại tuyến hoặc vị trí');
          }
        }
      }
    }
    final cccd = h['ownerIdNumber'] as String?;
    if (cccd != null && cccd.isNotEmpty && !RegExp(r'^\d{12}$').hasMatch(cccd)) w.add('Số CCCD phải gồm 12 chữ số');
    final phone = h['ownerPhone'] as String?;
    if (phone != null && phone.isNotEmpty && !RegExp(r'^0\d{9}$').hasMatch(phone)) w.add('Số điện thoại phải gồm 10 chữ số, bắt đầu bằng 0');
    final acc = (h['locationAccuracyM'] as num?)?.toDouble();
    if (acc != null && acc > gpsThresholdM) w.add('Độ chính xác GPS ${acc.toStringAsFixed(0)} m kém hơn ngưỡng $gpsThresholdM m');
    if (h['lng'] == null) w.add('Chưa có tọa độ');
    return w;
  }

  /// Save offline-first: write the local mirror, then queue the API call. Returns the house id.
  Future<String> save(Map<String, dynamic> input, {Map<String, dynamic>? existing, List<(String path, String type)> photos = const []}) async {
    final id = existing?['id'] as String? ?? _uuid.v7();
    final st = streetById(input['streetId'] as String?);
    final local = <String, dynamic>{...?existing, ...input, 'id': id, 'local': true, 'changed': DateTime.now().toUtc().toIso8601String()};
    final hn = HouseNumber.tryParse(input['currentNumber'] as String?);
    if (hn != null) local['currentNumber'] = hn.toString();
    if (st != null && local['lng'] != null && st.geometry != null) {
      final pos = GeoMath.locate(st.geometry!, (local['lng'] as num).toDouble(), (local['lat'] as num).toDouble());
      if (pos != null) {
        local['chainageM'] = pos.chainageM;
        local['computedSide'] = sideName(pos.side);
      }
    }
    // Owner PII stays only in the queued payload, never in the browsable local mirror.
    local.remove('ownerIdNumber');
    local.remove('ownerPhone');
    await db.upsertHouses([local], vnKey, localOnly: true);

    final payload = Map<String, dynamic>.from(input)..['id'] = id;
    final title = '${hn?.toString() ?? 'Chưa số'} ${st?.name ?? input['rawStreetName'] ?? ''}'.trim();
    final pendingCreate = existing == null
        ? const <Map<String, Object?>>[]
        : await db.db.query('sync_queue', where: "kind = 'house.create' AND entity_id = ? AND status <> 'done'", whereArgs: [id]);
    if (existing == null) {
      await sync.enqueue('house.create', id, 'Lập hồ sơ: $title', payload);
    } else if (pendingCreate.isNotEmpty) {
      // Not on the server yet: fold the edit into the pending create.
      await db.db.update('sync_queue', {'payload': jsonEncode({...QueueItem(pendingCreate.first).payload, ...payload}), 'title': 'Lập hồ sơ: $title', 'status': SyncStatus.pending, 'next_try': 0},
          where: 'id = ?', whereArgs: [pendingCreate.first['id']]);
      await sync.refreshCounts();
    } else {
      payload['version'] = existing['version'];
      await sync.enqueue('house.update', id, 'Cập nhật: $title', payload);
    }
    for (final (path, type) in photos) {
      await sync.enqueue('photo', id, 'Ảnh ${label('PhotoType', type).toLowerCase()}: $title',
          {'houseId': id, 'photoType': type, 'lng': input['lng'], 'lat': input['lat'], 'takenAt': DateTime.now().toUtc().toIso8601String()}, filePath: path);
    }
    if (sync.online) await sync.push();
    return id;
  }

}
