import 'dart:convert';

import 'package:flutter/foundation.dart';
import 'package:sqflite/sqflite.dart';
import 'package:sqflite_common_ffi_web/sqflite_ffi_web.dart';

/// DD-06 offline-first local store (SQLite). Every write goes here first, then to [sync_queue].
class LocalDb {
  LocalDb._(this.db);
  final Database db;

  static Future<LocalDb> open({DatabaseFactory? factory, String name = 'blueaddress.db'}) async {
    final f = factory ?? (kIsWeb ? databaseFactoryFfiWeb : databaseFactory);
    final db = await f.openDatabase(name, options: OpenDatabaseOptions(version: 1, onCreate: (db, v) async {
      await db.execute('CREATE TABLE kv (k TEXT PRIMARY KEY, v TEXT)');
      // Houses mirror the server, plus local (unsynced) edits. json = full record as used by the UI.
      await db.execute('''CREATE TABLE houses (
        id TEXT PRIMARY KEY, json TEXT NOT NULL, lng REAL, lat REAL, street_id TEXT, hamlet_id TEXT,
        number TEXT, search TEXT, needs_resurvey INTEGER DEFAULT 0, local_only INTEGER DEFAULT 0, changed TEXT)''');
      await db.execute('CREATE INDEX ix_houses_street ON houses(street_id)');
      await db.execute('CREATE INDEX ix_houses_geo ON houses(lng, lat)');
      // status: pending | syncing | done | error | conflict
      await db.execute('''CREATE TABLE sync_queue (
        id TEXT PRIMARY KEY, kind TEXT NOT NULL, entity_id TEXT NOT NULL, title TEXT, payload TEXT NOT NULL, file_path TEXT,
        status TEXT NOT NULL DEFAULT 'pending', error TEXT, server_json TEXT, attempts INTEGER NOT NULL DEFAULT 0,
        next_try INTEGER NOT NULL DEFAULT 0, created_at INTEGER NOT NULL, synced_at INTEGER)''');
      await db.execute('CREATE TABLE tiles (key TEXT PRIMARY KEY, bytes BLOB NOT NULL, at INTEGER NOT NULL)');
      // Photos taken offline (same storage on Android and web; no dart:io needed).
      await db.execute('CREATE TABLE files (key TEXT PRIMARY KEY, bytes BLOB NOT NULL, name TEXT, at INTEGER NOT NULL)');
    }));
    return LocalDb._(db);
  }

  // ---- kv ----
  Future<String?> get(String k) async => (await db.query('kv', where: 'k = ?', whereArgs: [k])).firstOrNull?['v'] as String?;
  Future<void> put(String k, String? v) => v == null
      ? db.delete('kv', where: 'k = ?', whereArgs: [k])
      : db.insert('kv', {'k': k, 'v': v}, conflictAlgorithm: ConflictAlgorithm.replace);
  Future<Map<String, dynamic>?> getJson(String k) async {
    final s = await get(k);
    return s == null ? null : jsonDecode(s) as Map<String, dynamic>;
  }

  Future<void> putJson(String k, Object v) => put(k, jsonEncode(v));

  // ---- houses ----
  static String searchText(Map<String, dynamic> h, String Function(String?) key) =>
      [h['houseCode'], h['currentNumber'], h['ownerName'], h['newAddress'], h['oldAddress'], h['rawStreetName']].map((x) => key(x?.toString())).join(' | ');

  Future<void> upsertHouses(List<Map<String, dynamic>> items, String Function(String?) key, {bool localOnly = false}) async {
    final batch = db.batch();
    for (final h in items) {
      batch.insert('houses', {
        'id': h['id'], 'json': jsonEncode(h), 'lng': h['lng'], 'lat': h['lat'], 'street_id': h['streetId'], 'hamlet_id': h['hamletId'],
        'number': h['currentNumber'], 'search': searchText(h, key), 'needs_resurvey': h['needsResurvey'] == true ? 1 : 0,
        'local_only': localOnly ? 1 : 0, 'changed': h['changed']?.toString(),
      }, conflictAlgorithm: ConflictAlgorithm.replace);
    }
    await batch.commit(noResult: true);
  }

  /// Server pull must not overwrite records the user changed locally and has not pushed yet.
  Future<Set<String>> pendingEntityIds() async => (await db.rawQuery(
          "SELECT DISTINCT entity_id FROM sync_queue WHERE kind IN ('house.create','house.update') AND status <> 'done'"))
      .map((r) => r['entity_id'] as String)
      .toSet();

  Future<void> deleteHouses(List<String> ids) async {
    if (ids.isEmpty) return;
    await db.delete('houses', where: 'id IN (${List.filled(ids.length, '?').join(',')})', whereArgs: ids);
  }

  Future<Map<String, dynamic>?> house(String id) async {
    final r = await db.query('houses', columns: ['json'], where: 'id = ?', whereArgs: [id]);
    return r.isEmpty ? null : jsonDecode(r.first['json'] as String) as Map<String, dynamic>;
  }

  Future<List<Map<String, dynamic>>> housesWhere(String where, List<Object?> args, {int limit = 500, String? orderBy}) async =>
      (await db.query('houses', columns: ['json'], where: where, whereArgs: args, limit: limit, orderBy: orderBy))
          .map((r) => jsonDecode(r['json'] as String) as Map<String, dynamic>)
          .toList();

  Future<List<Map<String, dynamic>>> housesInBox(double minLng, double minLat, double maxLng, double maxLat, {int limit = 3000}) =>
      housesWhere('lng BETWEEN ? AND ? AND lat BETWEEN ? AND ?', [minLng, maxLng, minLat, maxLat], limit: limit);

  Future<int> count(String table, [String? where, List<Object?>? args]) async =>
      Sqflite.firstIntValue(await db.rawQuery('SELECT COUNT(*) FROM $table${where == null ? '' : ' WHERE $where'}', args)) ?? 0;

  // ---- files (offline photos) ----
  Future<void> putFile(String key, Uint8List bytes, String name) =>
      db.insert('files', {'key': key, 'bytes': bytes, 'name': name, 'at': DateTime.now().millisecondsSinceEpoch}, conflictAlgorithm: ConflictAlgorithm.replace);
  Future<(Uint8List, String)?> getFile(String key) async {
    final r = await db.query('files', where: 'key = ?', whereArgs: [key]);
    return r.isEmpty ? null : (r.first['bytes'] as Uint8List, (r.first['name'] as String?) ?? 'photo.jpg');
  }

  /// DD-09: wipe personal / cached data on logout when the user asks for it.
  Future<void> wipe() async {
    await db.delete('houses');
    await db.delete('sync_queue');
    await db.delete('kv');
    await db.delete('files');
  }
}
