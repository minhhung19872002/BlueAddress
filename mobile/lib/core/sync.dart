import 'dart:async';
import 'dart:convert';
import 'dart:math' as math;

import 'package:connectivity_plus/connectivity_plus.dart';
import 'package:dio/dio.dart';
import 'package:flutter/foundation.dart';
import 'package:uuid/uuid.dart';

import '../domain/numbering.dart';
import 'api.dart';
import 'db.dart';

/// Queue item status (DD-06): Chờ → Đang đồng bộ → Đã đồng bộ | Lỗi | Xung đột.
class SyncStatus {
  static const pending = 'pending', syncing = 'syncing', done = 'done', error = 'error', conflict = 'conflict';
  static String label(String s) => switch (s) {
        pending => 'Chờ',
        syncing => 'Đang đồng bộ',
        done => 'Đã đồng bộ',
        conflict => 'Lỗi – Xung đột',
        _ => 'Lỗi',
      };
}

class QueueItem {
  QueueItem(this.row);
  final Map<String, Object?> row;
  String get id => row['id'] as String;
  String get kind => row['kind'] as String;
  String get entityId => row['entity_id'] as String;
  String get title => (row['title'] as String?) ?? kind;
  String get status => row['status'] as String;
  String? get error => row['error'] as String?;
  int get attempts => row['attempts'] as int;
  String? get filePath => row['file_path'] as String?;
  DateTime get createdAt => DateTime.fromMillisecondsSinceEpoch(row['created_at'] as int);
  DateTime? get syncedAt => row['synced_at'] == null ? null : DateTime.fromMillisecondsSinceEpoch(row['synced_at'] as int);
  Map<String, dynamic> get payload => jsonDecode(row['payload'] as String) as Map<String, dynamic>;
  Map<String, dynamic>? get server => row['server_json'] == null ? null : jsonDecode(row['server_json'] as String) as Map<String, dynamic>;
}

/// Uploads a photo file. Platform specific (file path on Android, bytes kept in kv on web) → injected.
typedef PhotoReader = Future<MultipartFile> Function(String path);

/// DD-06 offline-first sync: queue every write locally, push in order with exponential backoff when online,
/// idempotent (Idempotency-Key = record UUID), 409 → conflict for the user to resolve; pull bootstrap + houses incrementally.
class SyncService extends ChangeNotifier {
  SyncService(this.api, this.db, {this.photoReader, Connectivity? connectivity}) : _connectivity = connectivity;

  final Api api;
  final LocalDb db;
  final PhotoReader? photoReader;
  final Connectivity? _connectivity;
  static const _uuid = Uuid();

  bool online = false;
  bool busy = false;
  int pending = 0;
  int failed = 0;
  DateTime? lastPull;
  String? lastError;
  Map<String, dynamic>? bootstrap;
  StreamSubscription<List<ConnectivityResult>>? _sub;
  Timer? _timer;

  Future<void> start() async {
    stop();
    bootstrap = await db.getJson('bootstrap');
    final lp = await db.get('lastPull');
    lastPull = lp == null ? null : DateTime.tryParse(lp);
    await refreshCounts();
    _sub = (_connectivity ?? Connectivity()).onConnectivityChanged.listen((r) {
      if (r.any((x) => x != ConnectivityResult.none)) {
        checkAndSync();
      } else {
        _setOnline(false);
      }
    });
    _timer = Timer.periodic(const Duration(seconds: 30), (_) => checkAndSync());
    unawaited(checkAndSync(pullToo: true));
  }

  /// Stop background sync (logout). start() can be called again.
  void stop() {
    _sub?.cancel();
    _timer?.cancel();
    _sub = null;
    _timer = null;
    online = false;
  }

  @override
  void dispose() {
    stop();
    super.dispose();
  }

  void _setOnline(bool v) {
    if (online == v) return;
    online = v;
    notifyListeners();
  }

  Future<void> refreshCounts() async {
    pending = await db.count('sync_queue', "status IN ('pending','syncing')");
    failed = await db.count('sync_queue', "status IN ('error','conflict')");
    notifyListeners();
  }

  /// Connectivity is only trusted after /health answers (captive portals, dead Wi-Fi).
  Future<void> checkAndSync({bool pullToo = false}) async {
    final ok = await api.ping();
    final cameBack = ok && !online;
    _setOnline(ok);
    if (!ok) return;
    await push();
    if (pullToo || cameBack || lastPull == null || DateTime.now().difference(lastPull!) > const Duration(minutes: 10)) await pull();
  }

  // ---------------- queue ----------------

  Future<String> enqueue(String kind, String entityId, String title, Map<String, dynamic> payload, {String? filePath}) async {
    final id = _uuid.v7();
    await db.db.insert('sync_queue', {
      'id': id, 'kind': kind, 'entity_id': entityId, 'title': title, 'payload': jsonEncode(payload), 'file_path': filePath,
      'status': SyncStatus.pending, 'created_at': DateTime.now().millisecondsSinceEpoch,
    });
    await refreshCounts();
    if (online) unawaited(push());
    return id;
  }

  Future<List<QueueItem>> items({bool includeDone = true}) async => (await db.db.query('sync_queue',
          where: includeDone ? null : "status <> 'done'", orderBy: 'created_at DESC', limit: 500))
      .map(QueueItem.new)
      .toList();

  /// Exponential backoff: 5 s, 10 s, 20 s … capped at 10 min.
  static int backoffMs(int attempts) => math.min(600000, 5000 * math.pow(2, math.max(0, attempts - 1)).toInt());

  bool _pushing = false;
  Future<void> push({bool force = false}) async {
    if (_pushing) return;
    _pushing = true;
    busy = true;
    notifyListeners();
    try {
      final now = DateTime.now().millisecondsSinceEpoch;
      final rows = await db.db.query('sync_queue',
          where: force ? "status IN ('pending','error','syncing')" : "status IN ('pending','syncing') AND next_try <= ?",
          whereArgs: force ? null : [now], orderBy: 'created_at');
      for (final r in rows) {
        final it = QueueItem(r);
        // A photo / update waits for the house to exist on the server.
        if (it.kind != 'house.create') {
          final blocker = await db.count('sync_queue', "kind = 'house.create' AND entity_id = ? AND status <> 'done'", [it.kind == 'photo' ? it.payload['houseId'] : it.entityId]);
          if (blocker > 0) continue;
        }
        final ok = await _pushOne(it);
        if (!ok) break; // offline: stop, keep order
      }
    } finally {
      _pushing = false;
      busy = false;
      await refreshCounts();
    }
  }

  Future<void> _mark(String id, Map<String, Object?> values) => db.db.update('sync_queue', values, where: 'id = ?', whereArgs: [id]);

  /// Returns false when the network is down (caller stops the run).
  Future<bool> _pushOne(QueueItem it) async {
    await _mark(it.id, {'status': SyncStatus.syncing});
    notifyListeners();
    try {
      switch (it.kind) {
        case 'house.create':
          final r = await api.post<Map<String, dynamic>>('/houses', data: it.payload, headers: {'Idempotency-Key': it.entityId});
          await _afterHouseSaved(it.entityId, r);
        case 'house.update':
          final r = await api.put<Map<String, dynamic>>('/houses/${it.entityId}', data: it.payload);
          await _afterHouseSaved(it.entityId, r);
        case 'photo':
          final p = it.payload;
          if (photoReader == null || it.filePath == null) throw ApiError('Không đọc được ảnh trên máy', status: 0);
          final form = FormData.fromMap({
            'file': await photoReader!(it.filePath!), 'photoType': p['photoType'], 'clientId': it.id,
            if (p['lng'] != null) 'lng': p['lng'], if (p['lat'] != null) 'lat': p['lat'], if (p['takenAt'] != null) 'takenAt': p['takenAt'],
          });
          await api.post('/houses/${p['houseId']}/photos', data: form, headers: {'Idempotency-Key': it.id});
        case 'plate.install':
          // DD-08 / BS-02: clientId = queue id → the server ignores a replay of the same confirmation.
          final p = it.payload;
          final form = FormData.fromMap({
            'installed': p['installed'].toString(), 'clientId': it.id, 'at': p['at'],
            if (p['reason'] != null) 'reason': p['reason'], if (p['taskId'] != null) 'taskId': p['taskId'],
            if (p['lng'] != null) 'lng': p['lng'], if (p['lat'] != null) 'lat': p['lat'],
            if (it.filePath != null && photoReader != null) 'file': await photoReader!(it.filePath!),
          });
          await api.post('/plates/${p['plateId']}/install', data: form, headers: {'Idempotency-Key': it.id});
        default:
          // Generic JSON call: payload = {method, path, body}
          final p = it.payload;
          if (p['method'] == 'PUT') {
            await api.put(p['path'] as String, data: p['body']);
          } else {
            await api.post(p['path'] as String, data: p['body'], headers: {'Idempotency-Key': it.id});
          }
      }
      await _mark(it.id, {'status': SyncStatus.done, 'error': null, 'synced_at': DateTime.now().millisecondsSinceEpoch});
      return true;
    } on ApiError catch (e) {
      final attempts = it.attempts + 1;
      if (e.isNetwork || (e.status != null && e.status! >= 500)) {
        await _mark(it.id, {'status': SyncStatus.pending, 'attempts': attempts, 'error': e.message, 'next_try': DateTime.now().millisecondsSinceEpoch + backoffMs(attempts)});
        if (e.isNetwork) _setOnline(false);
        return !e.isNetwork;
      }
      if (e.isConflict) {
        await _mark(it.id, {'status': SyncStatus.conflict, 'attempts': attempts, 'error': e.message, 'server_json': jsonEncode(e.data?['current'])});
      } else if (e.status == 401) {
        await _mark(it.id, {'status': SyncStatus.pending, 'attempts': attempts, 'error': 'Phiên đăng nhập hết hạn'});
        return false;
      } else {
        await _mark(it.id, {'status': SyncStatus.error, 'attempts': attempts, 'error': e.message});
      }
      return true;
    }
  }

  Future<void> _afterHouseSaved(String id, Map<String, dynamic> r) async {
    final h = await db.house(id);
    if (h == null) return;
    h['houseCode'] = r['houseCode'];
    h['version'] = r['version'];
    h['serverWarnings'] = r['warnings'];
    h['local'] = false;
    await db.upsertHouses([h], vnKey);
    // Queued updates for the same house were built on the old version → carry the new one forward.
    final later = await db.db.query('sync_queue', where: "kind = 'house.update' AND entity_id = ? AND status IN ('pending','error')", whereArgs: [id]);
    for (final l in later) {
      final p = jsonDecode(l['payload'] as String) as Map<String, dynamic>;
      p['version'] = r['version'];
      await _mark(l['id'] as String, {'payload': jsonEncode(p)});
    }
  }

  /// Đồng bộ lại một bản ghi (hoặc tất cả khi [id] null).
  Future<void> retry([String? id]) async {
    await db.db.update('sync_queue', {'status': SyncStatus.pending, 'next_try': 0},
        where: id == null ? "status IN ('error','pending')" : 'id = ?', whereArgs: id == null ? null : [id]);
    await refreshCounts();
    await checkAndSync();
  }

  /// Conflict resolution: keep the device data (overwrite the server, using the server's current version) or keep the server data.
  Future<void> resolveConflict(QueueItem it, {required bool keepLocal}) async {
    final server = it.server;
    if (keepLocal) {
      final p = it.payload..['version'] = server?['version'];
      await _mark(it.id, {'status': SyncStatus.pending, 'payload': jsonEncode(p), 'next_try': 0, 'server_json': null, 'error': null});
      await refreshCounts();
      await push();
    } else {
      if (server != null) {
        final local = await db.house(it.entityId) ?? {};
        await db.upsertHouses([{...local, ...server, 'id': it.entityId, 'local': false}], vnKey);
      }
      await _mark(it.id, {'status': SyncStatus.done, 'error': 'Đã chọn giữ dữ liệu máy chủ', 'synced_at': DateTime.now().millisecondsSinceEpoch});
      await refreshCounts();
    }
  }

  Future<void> clearDone() async {
    await db.db.delete('sync_queue', where: "status = 'done'");
    notifyListeners();
  }

  // ---------------- pull ----------------

  bool _pulling = false;
  Future<void> pull() async {
    if (_pulling) return;
    _pulling = true;
    busy = true;
    notifyListeners();
    try {
      final b = await api.get<Map<String, dynamic>>('/mobile/bootstrap');
      bootstrap = b;
      await db.putJson('bootstrap', b);
      final protected = await db.pendingEntityIds();
      final sinceStr = await db.get('houses.since');
      String? after;
      Object? nextSince;
      do {
        final page = await api.get<Map<String, dynamic>>('/mobile/houses', query: {
          if (sinceStr != null) 'since': sinceStr,
          if (after != null) 'after': after,
          'limit': 2000,
        });
        final items = (page['items'] as List).cast<Map<String, dynamic>>().where((h) => !protected.contains(h['id'])).toList();
        await db.upsertHouses(items, vnKey);
        await db.deleteHouses((page['deleted'] as List).cast<String>());
        after = page['nextAfter'] as String?;
        nextSince = page['nextSince'];
        if (page['hasMore'] != true) break;
      } while (after != null);
      if (nextSince != null) await db.put('houses.since', nextSince.toString());
      lastPull = DateTime.now();
      await db.put('lastPull', lastPull!.toIso8601String());
      lastError = null;
    } on ApiError catch (e) {
      lastError = e.message;
      if (e.isNetwork) _setOnline(false);
    } finally {
      _pulling = false;
      busy = false;
      notifyListeners();
    }
  }
}
