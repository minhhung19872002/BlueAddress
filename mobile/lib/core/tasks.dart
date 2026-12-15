import 'dart:async';

import 'package:flutter/foundation.dart';

import 'api.dart';
import 'db.dart';
import 'sync.dart';

/// DD-04 nhiệm vụ của tôi (KS-03 / TC-02): list + details cached in kv so the field officer
/// can open them offline; actions go through the sync queue and are applied to the cache at once.
class TaskStore extends ChangeNotifier {
  TaskStore(this.api, this.db, this.sync);
  final Api api;
  final LocalDb db;
  final SyncService sync;

  List<Map<String, dynamic>> tasks = [];
  DateTime? fetchedAt;
  String? error;
  bool loading = false;

  static const _listKey = 'tasks.mine';
  static String _detailKey(String id) => 'task.$id';

  Future<void> restore() async {
    final cached = await db.getJson(_listKey);
    if (cached != null) {
      tasks = (cached['items'] as List).cast<Map<String, dynamic>>();
      fetchedAt = DateTime.tryParse(cached['at'] as String? ?? '');
    }
    notifyListeners();
  }

  /// Open tasks first (Redo, InProgress, Assigned), then submitted / completed.
  static int rank(String s) => const {'Redo': 0, 'InProgress': 1, 'Assigned': 2, 'Submitted': 3, 'Completed': 4}[s] ?? 5;

  Future<void> refresh() async {
    loading = true;
    notifyListeners();
    try {
      final list = (await api.get<List<dynamic>>('/tasks', query: {'mine': true})).cast<Map<String, dynamic>>();
      list.sort((a, b) => rank(a['status'] as String).compareTo(rank(b['status'] as String)));
      tasks = list;
      fetchedAt = DateTime.now();
      error = null;
      await db.putJson(_listKey, {'items': list, 'at': fetchedAt!.toIso8601String()});
      // Prefetch details of open tasks so they work offline (install tasks carry the plate ids).
      for (final t in list.where((t) => rank(t['status'] as String) <= 3)) {
        unawaited(detail(t['id'] as String, force: true).catchError((_) => null));
      }
    } on ApiError catch (e) {
      error = e.message;
    } finally {
      loading = false;
      notifyListeners();
    }
  }

  Future<Map<String, dynamic>?> cachedDetail(String id) async {
    return db.getJson(_detailKey(id));
  }

  /// Server copy when online, else the cached one. Pending local actions are re-applied on top.
  Future<Map<String, dynamic>?> detail(String id, {bool force = false}) async {
    if (sync.online || force) {
      try {
        final d = await api.get<Map<String, dynamic>>('/tasks/$id');
        await db.putJson(_detailKey(id), d);
        return await _withPending(d);
      } on ApiError catch (e) {
        if (!e.isNetwork) rethrow;
      }
    }
    final c = await cachedDetail(id);
    return c == null ? null : _withPending(c);
  }

  Future<Map<String, dynamic>> _withPending(Map<String, dynamic> d) async {
    final task = d['task'] as Map<String, dynamic>;
    final pending = await db.db.query('sync_queue', where: "status <> 'done' AND kind IN ('task.action','plate.install')", orderBy: 'created_at');
    for (final r in pending) {
      final q = QueueItem(r);
      if (q.kind == 'task.action' && q.entityId == task['id']) {
        final path = q.payload['path'] as String;
        if (path.endsWith('/start')) task['status'] = 'InProgress';
        if (path.endsWith('/submit')) task['status'] = 'Submitted';
      } else if (q.kind == 'plate.install') {
        for (final h in (d['houses'] as List).cast<Map<String, dynamic>>()) {
          final pl = h['plate'] as Map<String, dynamic>?;
          if (pl != null && pl['id'] == q.payload['plateId']) {
            pl['status'] = q.payload['installed'] == true ? 'Installed' : 'NotInstalled';
            pl['notInstalledReason'] = q.payload['reason'];
            pl['pendingSync'] = true;
          }
        }
      }
    }
    return d;
  }

  /// Writes the new status into both caches: once the queued action has synced it is no longer re-applied by [_withPending].
  Future<void> _setStatus(String id, String status) async {
    for (final t in tasks) {
      if (t['id'] == id) t['status'] = status;
    }
    await db.putJson(_listKey, {'items': tasks, 'at': (fetchedAt ?? DateTime.now()).toIso8601String()});
    final d = await cachedDetail(id);
    if (d != null) {
      (d['task'] as Map<String, dynamic>)['status'] = status;
      await db.putJson(_detailKey(id), d);
    }
    notifyListeners();
  }

  Future<void> start(Map<String, dynamic> t) async {
    await sync.enqueue('task.action', t['id'] as String, 'Bắt đầu nhiệm vụ: ${t['campaign']}', {'method': 'POST', 'path': '/tasks/${t['id']}/start', 'body': {}});
    await _setStatus(t['id'] as String, 'InProgress');
  }

  Future<void> submit(Map<String, dynamic> t, String? note) async {
    await sync.enqueue('task.action', t['id'] as String, 'Gửi kết quả: ${t['campaign']}', {'method': 'POST', 'path': '/tasks/${t['id']}/submit', 'body': {'reason': note}});
    await _setStatus(t['id'] as String, 'Submitted');
  }

  Future<void> reportIssue(Map<String, dynamic> t, String reason) =>
      sync.enqueue('task.action', t['id'] as String, 'Báo cáo vấn đề: ${t['campaign']}', {'method': 'POST', 'path': '/tasks/${t['id']}/issue', 'body': {'reason': reason}});

  /// DD-08: confirm a plate as installed / not installed, with an optional photo (file key in the local file store).
  Future<void> confirmInstall({
    required String plateId,
    required String plateNumber,
    required bool installed,
    String? reason,
    String? taskId,
    String? photoKey,
    double? lng,
    double? lat,
  }) async {
    await sync.enqueue(
      'plate.install',
      plateId,
      '${installed ? 'Đã gắn' : 'Chưa gắn được'} biển $plateNumber',
      {'plateId': plateId, 'installed': installed, 'reason': reason, 'taskId': taskId, 'lng': lng, 'lat': lat, 'at': DateTime.now().toUtc().toIso8601String()},
      filePath: photoKey,
    );
    if (taskId != null) {
      final d = await cachedDetail(taskId);
      if (d != null) {
        for (final h in (d['houses'] as List).cast<Map<String, dynamic>>()) {
          final pl = h['plate'] as Map<String, dynamic>?;
          if (pl != null && pl['id'] == plateId) {
            pl['status'] = installed ? 'Installed' : 'NotInstalled';
            pl['notInstalledReason'] = reason;
          }
        }
        await db.putJson(_detailKey(taskId), d);
      }
    }
    notifyListeners();
  }
}
