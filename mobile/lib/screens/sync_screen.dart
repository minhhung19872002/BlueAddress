import 'package:flutter/material.dart';
import 'package:provider/provider.dart';

import '../core/app_state.dart';
import '../core/sync.dart';
import '../widgets/common.dart';

/// DD-06 Danh sách bản ghi chờ đồng bộ: trạng thái, đồng bộ lại, xử lý xung đột.
class SyncScreen extends StatefulWidget {
  const SyncScreen({super.key, this.embedded = false});
  final bool embedded;
  @override
  State<SyncScreen> createState() => _SyncScreenState();
}

class _SyncScreenState extends State<SyncScreen> {
  List<QueueItem> _items = [];
  bool _showDone = false;
  late final SyncService _sync;

  @override
  void initState() {
    super.initState();
    _sync = context.read<AppState>().sync;
    _sync.addListener(_load);
    _load();
  }

  @override
  void dispose() {
    _sync.removeListener(_load);
    super.dispose();
  }

  Future<void> _load() async {
    final r = await _sync.items(includeDone: _showDone);
    if (mounted) setState(() => _items = r);
  }

  Future<void> _conflict(QueueItem it) async {
    final local = it.payload;
    final server = it.server ?? const {};
    const fields = {
      'currentNumber': 'Số nhà', 'ownerName': 'Chủ hộ', 'numberStatus': 'Trạng thái số', 'streetId': 'Tuyến', 'hamletId': 'Khu phố',
      'oldAddress': 'Địa chỉ cũ', 'floors': 'Số tầng', 'householdCount': 'Số hộ', 'notes': 'Ghi chú', 'lng': 'Kinh độ', 'lat': 'Vĩ độ',
    };
    final repo = context.read<AppState>().repo;
    String show(String k, Object? v) => switch (k) {
          'streetId' => repo.streetById(v as String?)?.name ?? '${v ?? ''}',
          'hamletId' => repo.hamletName(v as String?) ?? '${v ?? ''}',
          'numberStatus' => repo.label('NumberStatus', v as String?),
          'lng' || 'lat' => v == null ? '' : (v as num).toStringAsFixed(6),
          _ => '${v ?? ''}',
        };
    final keepLocal = await showDialog<bool>(
      context: context,
      builder: (_) => AlertDialog(
        title: const Text('Xung đột dữ liệu'),
        content: SizedBox(
          width: 520,
          child: SingleChildScrollView(
            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Text(it.error ?? 'Hồ sơ đã được người khác cập nhật.'),
              const SizedBox(height: 12),
              Table(
                border: TableBorder.all(color: Colors.grey.shade400),
                columnWidths: const {0: IntrinsicColumnWidth()},
                children: [
                  const TableRow(children: [
                    Padding(padding: EdgeInsets.all(6), child: Text('Trường', style: TextStyle(fontWeight: FontWeight.bold))),
                    Padding(padding: EdgeInsets.all(6), child: Text('Trên máy', style: TextStyle(fontWeight: FontWeight.bold))),
                    Padding(padding: EdgeInsets.all(6), child: Text('Máy chủ', style: TextStyle(fontWeight: FontWeight.bold))),
                  ]),
                  for (final e in fields.entries)
                    if (local.containsKey(e.key) && show(e.key, local[e.key]) != show(e.key, server[e.key]))
                      TableRow(decoration: BoxDecoration(color: Colors.amber.withValues(alpha: 0.15)), children: [
                        Padding(padding: const EdgeInsets.all(6), child: Text(e.value)),
                        Padding(padding: const EdgeInsets.all(6), child: Text(show(e.key, local[e.key]))),
                        Padding(padding: const EdgeInsets.all(6), child: Text(show(e.key, server[e.key]))),
                      ]),
                ],
              ),
            ]),
          ),
        ),
        actions: [
          TextButton(onPressed: () => Navigator.pop(context), child: const Text('Để sau')),
          OutlinedButton(onPressed: () => Navigator.pop(context, false), child: const Text('Giữ dữ liệu máy chủ')),
          FilledButton(onPressed: () => Navigator.pop(context, true), child: const Text('Ghi đè bằng dữ liệu trên máy')),
        ],
      ),
    );
    if (keepLocal == null) return;
    await _sync.resolveConflict(it, keepLocal: keepLocal);
    _load();
  }

  @override
  Widget build(BuildContext context) {
    final body = ListenableBuilder(
      listenable: _sync,
      builder: (context, _) => Column(children: [
        Card(
          margin: const EdgeInsets.all(12),
          child: Padding(
            padding: const EdgeInsets.all(12),
            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Row(children: [
                Icon(_sync.online ? Icons.cloud_done : Icons.cloud_off, color: _sync.online ? Colors.green : Colors.red),
                const SizedBox(width: 8),
                Text(_sync.online ? 'Đang có kết nối máy chủ' : 'Không có kết nối — dữ liệu lưu trên máy', style: const TextStyle(fontWeight: FontWeight.w600)),
              ]),
              const SizedBox(height: 6),
              Text('Chờ đồng bộ: ${_sync.pending} · Lỗi: ${_sync.failed}'),
              Text('Lần tải dữ liệu gần nhất: ${_sync.lastPull == null ? 'chưa' : fmtDateTime(_sync.lastPull)}'),
              if (_sync.lastError != null) Text(_sync.lastError!, style: const TextStyle(color: Colors.red)),
              const SizedBox(height: 8),
              Row(children: [
                Expanded(
                  child: FilledButton.icon(
                    onPressed: _sync.busy ? null : () => _sync.retry(),
                    icon: _sync.busy ? const SizedBox(width: 18, height: 18, child: CircularProgressIndicator(strokeWidth: 2)) : const Icon(Icons.sync),
                    label: const Text('Đồng bộ ngay'),
                  ),
                ),
                const SizedBox(width: 8),
                Expanded(child: OutlinedButton.icon(onPressed: _sync.busy ? null : () => _sync.checkAndSync(pullToo: true), icon: const Icon(Icons.download), label: const Text('Tải dữ liệu mới'))),
              ]),
            ]),
          ),
        ),
        Padding(
          padding: const EdgeInsets.symmetric(horizontal: 12),
          child: Row(children: [
            FilterChip(label: const Text('Hiện cả bản ghi đã đồng bộ'), selected: _showDone, onSelected: (v) {
              setState(() => _showDone = v);
              _load();
            }),
            const Spacer(),
            if (_showDone) TextButton(onPressed: () async {
              await _sync.clearDone();
              _load();
            }, child: const Text('Xóa mục đã xong')),
          ]),
        ),
        Expanded(
          child: _items.isEmpty
              ? const Center(child: Text('Không có bản ghi chờ đồng bộ'))
              : ListView.separated(
                  itemCount: _items.length,
                  separatorBuilder: (_, _) => const Divider(height: 1),
                  itemBuilder: (_, i) {
                    final it = _items[i];
                    return ListTile(
                      leading: Icon(
                        switch (it.kind) { 'photo' => Icons.photo_camera, 'house.create' => Icons.add_home, _ => Icons.edit_note },
                        color: statusColor(it.status),
                      ),
                      title: Text(it.title),
                      subtitle: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                        Text('${fmtDateTime(it.createdAt)}${it.attempts > 0 ? ' · thử ${it.attempts} lần' : ''}${it.syncedAt != null ? ' · xong ${fmtDateTime(it.syncedAt)}' : ''}'),
                        if (it.error != null && it.status != SyncStatus.done) Text(it.error!, style: TextStyle(color: statusColor(it.status))),
                      ]),
                      isThreeLine: it.error != null && it.status != SyncStatus.done,
                      trailing: Column(mainAxisAlignment: MainAxisAlignment.center, crossAxisAlignment: CrossAxisAlignment.end, children: [
                        Chip(
                          label: Text(SyncStatus.label(it.status), style: const TextStyle(color: Colors.white, fontSize: 12)),
                          backgroundColor: statusColor(it.status),
                          visualDensity: VisualDensity.compact,
                          padding: EdgeInsets.zero,
                        ),
                      ]),
                      onTap: switch (it.status) {
                        SyncStatus.conflict => () => _conflict(it),
                        SyncStatus.error || SyncStatus.pending => () => _sync.retry(it.id),
                        _ => null,
                      },
                    );
                  },
                ),
        ),
      ]),
    );
    if (widget.embedded) return body;
    return Scaffold(appBar: AppBar(title: const Text('Đồng bộ dữ liệu')), body: body);
  }
}
