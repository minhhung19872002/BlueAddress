// DD-06: offline save → local mirror + sync_queue, without a server.
import 'package:blueaddress_mobile/core/api.dart';
import 'package:blueaddress_mobile/core/db.dart';
import 'package:blueaddress_mobile/core/repo.dart';
import 'package:blueaddress_mobile/core/sync.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:sqflite_common_ffi/sqflite_ffi.dart';

void main() {
  sqfliteFfiInit();
  late LocalDb db;
  late SyncService sync;
  late HouseRepo repo;

  setUp(() async {
    db = await LocalDb.open(factory: databaseFactoryFfi, name: inMemoryDatabasePath);
    final api = Api(baseUrl: 'http://127.0.0.1:9'); // nothing listens → offline
    sync = SyncService(api, db);
    sync.bootstrap = {
      'streets': [
        {'id': 's1', 'name': 'Hùng Vương', 'oddSide': 'Left', 'aliases': ['Đường Hùng Vương'], 'geometry': [[106.4100, 10.5300], [106.4120, 10.5300]]},
      ],
      'hamlets': [
        {'id': 'h1', 'name': 'Khu phố 1', 'assigned': true, 'boundary': [[106.40, 10.52], [106.42, 10.52], [106.42, 10.54], [106.40, 10.54], [106.40, 10.52]]},
      ],
      'settings': {'gpsAccuracyThresholdM': 15, 'nearbyDuplicateRadiusM': 30, 'farFromStreetM': 100},
    };
    repo = HouseRepo(db, sync, api);
  });

  tearDown(() => db.db.close());

  test('save offline queues a create and strips PII from the local mirror', () async {
    final id = await repo.save({'streetId': 's1', 'hamletId': 'h1', 'currentNumber': '5a', 'ownerName': 'Nguyễn Văn A', 'ownerIdNumber': '079123456789', 'lng': 106.4110, 'lat': 10.5301});
    final h = (await db.house(id))!;
    expect(h['currentNumber'], '5A');
    expect(h['local'], isTrue);
    expect(h['computedSide'], 'Left');
    expect(h.containsKey('ownerIdNumber'), isFalse);
    final q = await sync.items();
    expect(q.single.kind, 'house.create');
    expect(q.single.payload['ownerIdNumber'], '079123456789');
    expect(sync.pending, 1);

    // Editing before the first sync folds into the pending create (one request, same Idempotency-Key).
    await repo.save({'streetId': 's1', 'hamletId': 'h1', 'currentNumber': '7', 'lng': 106.4110, 'lat': 10.5301}, existing: h);
    final q2 = await sync.items();
    expect(q2.length, 1);
    expect(q2.single.payload['currentNumber'], '7');
    expect(q2.single.payload['ownerIdNumber'], '079123456789');
  });

  test('photos are queued after the house and pull protection covers unsynced houses', () async {
    final id = await repo.save({'streetId': 's1', 'hamletId': 'h1', 'currentNumber': '9', 'lng': 106.4111, 'lat': 10.5301}, photos: [('photo-1', 'Facade')]);
    final q = await sync.items();
    expect(q.map((x) => x.kind).toSet(), {'house.create', 'photo'});
    expect(q.firstWhere((x) => x.kind == 'photo').payload['houseId'], id);
    expect(await db.pendingEntityIds(), contains(id));
  });

  test('local validation: parity, duplicate, nearby and hamlet lookup', () async {
    await repo.save({'streetId': 's1', 'hamletId': 'h1', 'currentNumber': '3', 'lng': 106.4105, 'lat': 10.5301});
    final w = await repo.validate({'id': 'x', 'streetId': 's1', 'currentNumber': '3', 'lng': 106.4106, 'lat': 10.5301});
    expect(w.any((x) => x.startsWith('Trùng số')), isTrue);
    final w2 = await repo.validate({'id': 'x', 'streetId': 's1', 'currentNumber': '4', 'lng': 106.4106, 'lat': 10.5301});
    expect(w2.any((x) => x.startsWith('Sai chẵn/lẻ')), isTrue);
    expect((await repo.nearbyHouses(106.4106, 10.5301)).length, 1);
    expect(repo.hamletAt(106.41, 10.53)?['id'], 'h1');
    expect(repo.nearestStreets(106.4110, 10.5302).first.street.id, 's1');
    expect(repo.searchStreets('hung vuong').single.id, 's1');
  });

  test('offline number suggestion uses local neighbours', () async {
    await repo.save({'streetId': 's1', 'hamletId': 'h1', 'currentNumber': '1', 'lng': 106.4101, 'lat': 10.5301});
    await repo.save({'streetId': 's1', 'hamletId': 'h1', 'currentNumber': '5', 'lng': 106.4115, 'lat': 10.5301});
    final s = await repo.suggestNumber(streetId: 's1', lng: 106.4108, lat: 10.5301);
    expect(s!.offline, isTrue);
    expect(s.s.number, '3');
  });

  test('ApiError marks network failures', () {
    expect(ApiError('x').isNetwork, isTrue);
    expect(ApiError('x', status: 409, code: 'CONCURRENCY_CONFLICT').isConflict, isTrue);
  });
}
