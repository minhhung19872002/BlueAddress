import 'dart:typed_data';

import 'package:flutter/material.dart';
import 'package:image_picker/image_picker.dart';
import 'package:provider/provider.dart';
import 'package:uuid/uuid.dart';

import '../core/app_state.dart';
import '../widgets/common.dart';
import 'map_screen.dart';

/// DD-08 / BS-02 Xác nhận gắn biển tại hiện trường: Đã gắn / Chưa gắn được (bắt buộc lý do), ảnh hiện trường, tọa độ.
/// Lưu vào hàng đợi trên máy, gửi khi có mạng (idempotent theo clientId).
class InstallScreen extends StatefulWidget {
  const InstallScreen({super.key, required this.plate, required this.house, this.taskId});
  final Map<String, dynamic> plate;
  final Map<String, dynamic> house;
  final String? taskId;
  @override
  State<InstallScreen> createState() => _InstallScreenState();
}

const _reasons = ['Chủ nhà vắng', 'Chủ nhà không đồng ý', 'Tường / cổng không phù hợp', 'Nhà đang xây dựng', 'Sai số nhà trên biển'];

class _InstallScreenState extends State<InstallScreen> {
  bool _installed = true;
  final _reason = TextEditingController();
  String? _photoKey;
  Uint8List? _photo;
  double? _lng, _lat, _acc;
  bool _busy = false;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addPostFrameCallback((_) => _locate());
  }

  Future<void> _locate() async {
    final p = await currentPosition(context);
    if (p == null || !mounted) return;
    setState(() {
      _lng = p.longitude;
      _lat = p.latitude;
      _acc = p.accuracy;
    });
  }

  Future<void> _takePhoto(ImageSource src) async {
    final db = context.read<AppState>().db;
    try {
      final x = await ImagePicker().pickImage(source: src, maxWidth: 2048, imageQuality: 80);
      if (x == null) return;
      final bytes = await x.readAsBytes();
      final key = 'plate-${const Uuid().v7()}';
      await db.putFile(key, bytes, x.name.isEmpty ? 'plate.jpg' : x.name);
      setState(() {
        _photoKey = key;
        _photo = bytes;
      });
    } catch (e) {
      if (mounted) toast(context, 'Không chụp được ảnh: $e', error: true);
    }
  }

  Future<void> _save() async {
    if (!_installed && _reason.text.trim().isEmpty) return toast(context, 'Nhập lý do chưa gắn được', error: true);
    if (_installed && _photoKey == null) {
      final go = await showDialog<bool>(
        context: context,
        builder: (ctx) => AlertDialog(
          title: const Text('Chưa có ảnh hiện trường'),
          content: const Text('Nghiệm thu sẽ báo thiếu ảnh. Vẫn lưu?'),
          actions: [TextButton(onPressed: () => Navigator.pop(ctx, false), child: const Text('Chụp ảnh')), FilledButton(onPressed: () => Navigator.pop(ctx, true), child: const Text('Vẫn lưu'))],
        ),
      );
      if (go != true) return;
    }
    if (!mounted) return;
    setState(() => _busy = true);
    final s = context.read<AppState>();
    await s.tasks.confirmInstall(
      plateId: widget.plate['id'] as String,
      plateNumber: widget.plate['plateNumber'] as String,
      installed: _installed,
      reason: _installed ? null : _reason.text.trim(),
      taskId: widget.taskId,
      photoKey: _photoKey,
      lng: _lng,
      lat: _lat,
    );
    if (!mounted) return;
    toast(context, s.sync.online ? 'Đã ghi nhận' : 'Đã lưu trên máy, sẽ gửi khi có mạng');
    Navigator.pop(context, true);
  }

  @override
  Widget build(BuildContext context) {
    final h = widget.house;
    final p = widget.plate;
    return Scaffold(
      appBar: AppBar(title: Text('Gắn biển ${p['plateNumber']}'), actions: const [SyncBadge(), SizedBox(width: 4)]),
      body: ListView(padding: const EdgeInsets.all(16), children: [
        Card(
          child: Padding(
            padding: const EdgeInsets.all(12),
            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Text(p['plateNumber'] as String, style: Theme.of(context).textTheme.headlineSmall?.copyWith(fontWeight: FontWeight.bold)),
              InfoRow('Hồ sơ', h['houseCode'] as String?),
              InfoRow('Chủ hộ', h['ownerName'] as String?),
              InfoRow('Địa chỉ', (h['newAddress'] ?? '${h['currentNumber'] ?? ''} ${h['street'] ?? ''}') as String?),
              if (p['notInstalledReason'] != null) InfoRow('Lần trước', 'Chưa gắn được: ${p['notInstalledReason']}'),
              if ((h['reviewNote'] as String?)?.isNotEmpty == true) InfoRow('Phản hồi nghiệm thu', h['reviewNote'] as String),
            ]),
          ),
        ),
        const SizedBox(height: 12),
        SegmentedButton<bool>(
          segments: const [
            ButtonSegment(value: true, icon: Icon(Icons.check_circle_outline), label: Text('Đã gắn')),
            ButtonSegment(value: false, icon: Icon(Icons.block), label: Text('Chưa gắn được')),
          ],
          selected: {_installed},
          onSelectionChanged: (v) => setState(() => _installed = v.first),
        ),
        if (!_installed) ...[
          const SizedBox(height: 12),
          Wrap(spacing: 6, runSpacing: 6, children: [
            for (final r in _reasons) ActionChip(label: Text(r), onPressed: () => setState(() => _reason.text = r)),
          ]),
          const SizedBox(height: 8),
          TextField(controller: _reason, maxLines: 2, decoration: const InputDecoration(labelText: 'Lý do (bắt buộc)', border: OutlineInputBorder())),
        ],
        const SizedBox(height: 16),
        Text('Ảnh hiện trường', style: Theme.of(context).textTheme.titleSmall),
        const SizedBox(height: 8),
        if (_photo != null) ClipRRect(borderRadius: BorderRadius.circular(8), child: Image.memory(_photo!, height: 220, fit: BoxFit.cover)),
        Row(children: [
          Expanded(child: OutlinedButton.icon(icon: const Icon(Icons.photo_camera), label: Text(_photo == null ? 'Chụp ảnh' : 'Chụp lại'), onPressed: () => _takePhoto(ImageSource.camera))),
          const SizedBox(width: 8),
          Expanded(child: OutlinedButton.icon(icon: const Icon(Icons.photo_library), label: const Text('Thư viện'), onPressed: () => _takePhoto(ImageSource.gallery))),
        ]),
        const SizedBox(height: 12),
        ListTile(
          contentPadding: EdgeInsets.zero,
          leading: const Icon(Icons.my_location),
          title: Text(_lng == null ? 'Chưa có tọa độ' : '${_lat!.toStringAsFixed(6)}, ${_lng!.toStringAsFixed(6)}'),
          subtitle: _acc == null ? null : Text('Sai số ${_acc!.toStringAsFixed(0)} m'),
          trailing: TextButton(onPressed: _locate, child: const Text('Lấy lại')),
        ),
        const SizedBox(height: 16),
        FilledButton.icon(
          icon: _busy ? const SizedBox(width: 18, height: 18, child: CircularProgressIndicator(strokeWidth: 2)) : const Icon(Icons.save),
          label: const Text('Lưu xác nhận'),
          onPressed: _busy ? null : _save,
          style: FilledButton.styleFrom(minimumSize: const Size.fromHeight(48)),
        ),
      ]),
    );
  }
}
