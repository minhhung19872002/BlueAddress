import 'package:blueaddress_mobile/core/sync.dart';
import 'package:blueaddress_mobile/screens/qr_scan_screen.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  test('DD-06 exponential backoff 5 s → 10 min cap', () {
    expect(SyncService.backoffMs(1), 5000);
    expect(SyncService.backoffMs(2), 10000);
    expect(SyncService.backoffMs(4), 40000);
    expect(SyncService.backoffMs(20), 600000);
  });
  test('status labels are Vietnamese', () {
    expect(SyncStatus.label(SyncStatus.pending), 'Chờ');
    expect(SyncStatus.label(SyncStatus.syncing), 'Đang đồng bộ');
    expect(SyncStatus.label(SyncStatus.done), 'Đã đồng bộ');
    expect(SyncStatus.label(SyncStatus.error), 'Lỗi');
  });
  test('DD-07 QR token from portal URL or raw token', () {
    expect(qrTokenOf('https://tracuu.tanan.gov.vn/q/AbC123xyz'), 'AbC123xyz');
    expect(qrTokenOf('AbC123xyz'), 'AbC123xyz');
  });
}
