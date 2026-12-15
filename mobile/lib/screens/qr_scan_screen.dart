import 'package:flutter/material.dart';
import 'package:mobile_scanner/mobile_scanner.dart';
import 'package:provider/provider.dart';

import '../core/api.dart';
import '../core/app_state.dart';
import '../widgets/common.dart';
import 'house_detail_screen.dart';

/// QR content is either the bare token or a portal URL ending with /q/{token} (or ?t={token}).
String qrTokenOf(String raw) {
  final s = raw.trim();
  final u = Uri.tryParse(s);
  if (u != null && u.hasScheme) {
    if (u.queryParameters['t'] != null) return u.queryParameters['t']!;
    if (u.pathSegments.isNotEmpty) return u.pathSegments.last;
  }
  return s;
}

/// DD-07 Quét QR trên biển số → mở hồ sơ. Tra trên máy trước (ngoại tuyến), sau đó hỏi máy chủ.
class QrScanScreen extends StatefulWidget {
  const QrScanScreen({super.key});
  @override
  State<QrScanScreen> createState() => _QrScanScreenState();
}

class _QrScanScreenState extends State<QrScanScreen> {
  final _ctrl = MobileScannerController(detectionSpeed: DetectionSpeed.noDuplicates);
  final _manual = TextEditingController();
  bool _busy = false;

  Future<void> _open(String raw) async {
    if (_busy) return;
    setState(() => _busy = true);
    final s = context.read<AppState>();
    final token = qrTokenOf(raw);
    try {
      var id = (await s.db.housesWhere("json LIKE ?", ['%"qrToken":"$token"%'], limit: 1)).firstOrNull?['id'] as String?;
      id ??= (await s.db.housesWhere('id = ?', [token], limit: 1)).firstOrNull?['id'] as String?;
      if (id == null && s.sync.online) {
        final h = await s.api.get<Map<String, dynamic>>('/houses/by-qr/$token');
        id = h['id'] as String?;
      }
      if (!mounted) return;
      if (id == null) {
        toast(context, s.sync.online ? 'Không tìm thấy hồ sơ cho mã này' : 'Không có trên máy — cần mạng để tra cứu', error: true);
      } else {
        await Navigator.of(context).pushReplacement(MaterialPageRoute(builder: (_) => HouseDetailScreen(id: id!)));
      }
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message, error: true);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  void dispose() {
    _ctrl.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('Quét mã QR biển số'), actions: [
        IconButton(tooltip: 'Bật/tắt đèn', icon: const Icon(Icons.flashlight_on), onPressed: () => _ctrl.toggleTorch()),
      ]),
      body: Column(children: [
        Expanded(
          child: Stack(children: [
            MobileScanner(
              controller: _ctrl,
              onDetect: (c) {
                final v = c.barcodes.firstOrNull?.rawValue;
                if (v != null) _open(v);
              },
              errorBuilder: (_, e) => Center(child: Padding(padding: const EdgeInsets.all(24), child: Text('Không mở được camera (${e.errorCode.name}). Có thể nhập mã bên dưới.', textAlign: TextAlign.center))),
            ),
            if (_busy) const Center(child: CircularProgressIndicator()),
          ]),
        ),
        SafeArea(
          child: Padding(
            padding: const EdgeInsets.all(12),
            child: Row(children: [
              Expanded(child: TextField(controller: _manual, decoration: const InputDecoration(labelText: 'Hoặc nhập mã QR'), onSubmitted: _open)),
              const SizedBox(width: 8),
              FilledButton(onPressed: () => _open(_manual.text), child: const Text('Tra cứu')),
            ]),
          ),
        ),
      ]),
    );
  }
}
