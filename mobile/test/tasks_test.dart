// DD-04 / DD-08: task cache works offline and queued actions show up immediately.
import 'package:blueaddress_mobile/core/api.dart';
import 'package:blueaddress_mobile/core/db.dart';
import 'package:blueaddress_mobile/core/sync.dart';
import 'package:blueaddress_mobile/core/tasks.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:sqflite_common_ffi/sqflite_ffi.dart';

void main() {
  sqfliteFfiInit();
  late LocalDb db;
  late SyncService sync;
  late TaskStore store;

  final task = {'id': 't1', 'campaign': 'Gắn biển KP1', 'type': 'Install', 'status': 'Assigned', 'quotaHouses': 2, 'done': 0, 'passed': 0, 'resurvey': 0, 'pending': 2};
  Map<String, dynamic> detail() => {
        'task': Map<String, dynamic>.from(task),
        'events': <dynamic>[],
        'houses': [
          {'houseId': 'h1', 'houseCode': 'TANAN-000001', 'result': 'Pending', 'plate': {'id': 'p1', 'plateNumber': '12/D01', 'status': 'Issued'}},
          {'houseId': 'h2', 'houseCode': 'TANAN-000002', 'result': 'Pending', 'plate': {'id': 'p2', 'plateNumber': '14/D01', 'status': 'Issued'}},
        ],
      };

  setUp(() async {
    db = await LocalDb.open(factory: databaseFactoryFfi, name: inMemoryDatabasePath);
    final api = Api(baseUrl: 'http://127.0.0.1:9'); // nothing listens → offline
    sync = SyncService(api, db);
    store = TaskStore(api, db, sync);
  });

  tearDown(() => db.db.close());

  test('DD-04 cached list and detail are served offline', () async {
    await db.putJson('tasks.mine', {'items': [task], 'at': DateTime.now().toIso8601String()});
    await db.putJson('task.t1', detail());
    await store.restore();
    expect(store.tasks.single['campaign'], 'Gắn biển KP1');
    final d = await store.detail('t1');
    expect((d!['houses'] as List).length, 2);
    expect(await store.detail('missing'), isNull);
  });

  test('DD-04 start / submit are queued and reflected in the cache', () async {
    await db.putJson('task.t1', detail());
    await store.restore();
    store.tasks = [Map<String, dynamic>.from(task)];
    await store.start(store.tasks.single);
    expect(store.tasks.single['status'], 'InProgress');
    final d = await store.detail('t1');
    expect((d!['task'] as Map)['status'], 'InProgress');
    await store.submit(store.tasks.single, 'Xong');
    final q = await sync.items();
    expect(q.map((x) => x.kind), everyElement('task.action'));
    expect(q.map((x) => x.payload['path']), containsAll(['/tasks/t1/start', '/tasks/t1/submit']));
    expect(((await store.detail('t1'))!['task'] as Map)['status'], 'Submitted');
  });

  test('DD-08 install confirmation is queued with the photo and shown as pending', () async {
    await db.putJson('task.t1', detail());
    await store.confirmInstall(plateId: 'p2', plateNumber: '14/D01', installed: false, reason: 'Chủ nhà vắng', taskId: 't1', photoKey: 'plate-1', lng: 106.41, lat: 10.53);
    final q = (await sync.items()).single;
    expect(q.kind, 'plate.install');
    expect(q.entityId, 'p2');
    expect(q.payload['installed'], isFalse);
    expect(q.payload['reason'], 'Chủ nhà vắng');
    expect(q.row['file_path'], 'plate-1');
    final houses = ((await store.detail('t1'))!['houses'] as List).cast<Map<String, dynamic>>();
    final p2 = houses.firstWhere((h) => h['houseId'] == 'h2')['plate'] as Map;
    expect(p2['status'], 'NotInstalled');
    expect(p2['pendingSync'], isTrue);
    expect((houses.firstWhere((h) => h['houseId'] == 'h1')['plate'] as Map)['status'], 'Issued');
  });

  test('open tasks are listed first', () {
    final l = ['Completed', 'Assigned', 'Redo', 'Submitted', 'InProgress'];
    l.sort((a, b) => TaskStore.rank(a).compareTo(TaskStore.rank(b)));
    expect(l, ['Redo', 'InProgress', 'Assigned', 'Submitted', 'Completed']);
  });
}
