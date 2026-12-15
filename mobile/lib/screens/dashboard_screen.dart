import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:provider/provider.dart';

import '../core/app_state.dart';
import '../widgets/common.dart';
import 'house_list_screen.dart';
import 'qr_scan_screen.dart';
import 'survey_form_screen.dart';

/// DD-02 Tổng quan: chỉ số cá nhân + lối tắt. Tính từ dữ liệu trên máy (dùng được khi mất mạng).
class DashboardScreen extends StatefulWidget {
  const DashboardScreen({super.key, required this.onGo});
  final void Function(int tab) onGo;
  @override
  State<DashboardScreen> createState() => _DashboardScreenState();
}

class _Kpi {
  int total = 0, today = 0, week = 0, resurvey = 0, plates = 0, noNumber = 0, warnings = 0;
}

class _DashboardScreenState extends State<DashboardScreen> {
  _Kpi? _k;

  @override
  void initState() {
    super.initState();
    final s = context.read<AppState>();
    s.sync.addListener(_load);
    _load();
  }

  @override
  void dispose() {
    context.read<AppState>().sync.removeListener(_load);
    super.dispose();
  }

  DateTime? _lastLoad;
  Future<void> _load() async {
    if (_lastLoad != null && DateTime.now().difference(_lastLoad!) < const Duration(seconds: 2)) return;
    _lastLoad = DateTime.now();
    final s = context.read<AppState>();
    final me = s.me?['id'];
    final now = DateTime.now();
    final day0 = DateTime(now.year, now.month, now.day);
    final week0 = day0.subtract(Duration(days: now.weekday - 1));
    final k = _Kpi();
    final rows = await s.db.db.query('houses', columns: ['json']);
    for (final r in rows) {
      final h = jsonDecode(r['json'] as String) as Map<String, dynamic>;
      k.total++;
      if (h['needsResurvey'] == true) k.resurvey++;
      if (h['plateStatus'] == 'Issued') k.plates++;
      if (h['numberStatus'] == 'NoNumber') k.noNumber++;
      if (h['hasRuleWarning'] == true) k.warnings++;
      final created = DateTime.tryParse('${h['createdAt'] ?? ''}')?.toLocal();
      if (created != null && h['createdBy'] == me) {
        if (!created.isBefore(day0)) k.today++;
        if (!created.isBefore(week0)) k.week++;
      }
    }
    if (mounted) setState(() => _k = k);
  }

  @override
  Widget build(BuildContext context) {
    final s = context.watch<AppState>();
    final k = _k;
    final cs = Theme.of(context).colorScheme;
    Widget tile(String label, int? v, IconData icon, Color color, {VoidCallback? onTap}) => Card(
          clipBehavior: Clip.antiAlias,
          child: InkWell(
            onTap: onTap,
            child: Padding(
              padding: const EdgeInsets.all(14),
              child: Row(children: [
                CircleAvatar(backgroundColor: color.withValues(alpha: 0.15), foregroundColor: color, child: Icon(icon)),
                const SizedBox(width: 12),
                Expanded(
                  child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                    Text(v == null ? '…' : fmtNum(v), style: const TextStyle(fontSize: 24, fontWeight: FontWeight.bold)),
                    Text(label, style: TextStyle(color: cs.onSurfaceVariant)),
                  ]),
                ),
              ]),
            ),
          ),
        );
    return RefreshIndicator(
      onRefresh: () async {
        await s.sync.checkAndSync(pullToo: true);
        _lastLoad = null;
        await _load();
      },
      child: ListView(padding: const EdgeInsets.all(12), children: [
        Text('Xin chào, ${s.displayName}', style: Theme.of(context).textTheme.titleLarge?.copyWith(fontWeight: FontWeight.bold)),
        Text(((s.me?['scope'] as Map?)?['description'] as String?) ?? '', style: TextStyle(color: cs.onSurfaceVariant)),
        ListenableBuilder(
          listenable: s.sync,
          builder: (_, _) => Text(
            s.sync.lastPull == null ? 'Chưa tải dữ liệu về máy' : 'Dữ liệu trên máy cập nhật lúc ${fmtDateTime(s.sync.lastPull)}',
            style: TextStyle(color: cs.onSurfaceVariant, fontSize: 13),
          ),
        ),
        const SizedBox(height: 12),
        GridView.count(
          crossAxisCount: MediaQuery.of(context).size.width > 600 ? 3 : 2,
          shrinkWrap: true,
          physics: const NeverScrollableScrollPhysics(),
          childAspectRatio: 1.9,
          children: [
            tile('Khảo sát hôm nay', k?.today, Icons.today, Colors.blue),
            tile('Khảo sát tuần này', k?.week, Icons.date_range, Colors.indigo),
            tile('Cần khảo sát lại', k?.resurvey, Icons.replay, Colors.purple, onTap: () => _open(context, 'resurvey')),
            tile('Biển cần gắn', k?.plates, Icons.signpost, Colors.teal, onTap: () => _open(context, 'plates')),
            ListenableBuilder(
              listenable: s.sync,
              builder: (_, _) => tile('Chờ đồng bộ', s.sync.pending + s.sync.failed, Icons.sync_problem, s.sync.failed > 0 ? Colors.red : Colors.orange, onTap: () => widget.onGo(3)),
            ),
            tile('Hồ sơ trên máy', k?.total, Icons.home_work, Colors.green, onTap: () => _open(context, 'all')),
            if (s.hasTasks)
              ListenableBuilder(
                listenable: s.tasks,
                builder: (_, _) => tile('Nhiệm vụ đang mở', s.tasks.tasks.where((t) => t['status'] != 'Completed' && t['status'] != 'Submitted').length, Icons.assignment, Colors.deepOrange,
                    onTap: () => widget.onGo(2)),
              ),
          ],
        ),
        const SizedBox(height: 16),
        Text('Lối tắt', style: Theme.of(context).textTheme.titleMedium?.copyWith(fontWeight: FontWeight.bold)),
        const SizedBox(height: 8),
        if (s.canSurvey && s.can('house.create'))
          FilledButton.icon(
            icon: const Icon(Icons.add_home_work),
            label: const Text('Lập hồ sơ mới tại vị trí hiện tại'),
            onPressed: () => Navigator.of(context).push(MaterialPageRoute(builder: (_) => const SurveyFormScreen(useGps: true))),
          ),
        const SizedBox(height: 8),
        Row(children: [
          Expanded(child: OutlinedButton.icon(icon: const Icon(Icons.qr_code_scanner), label: const Text('Quét QR'), onPressed: () => Navigator.of(context).push(MaterialPageRoute(builder: (_) => const QrScanScreen())))),
          const SizedBox(width: 8),
          Expanded(child: OutlinedButton.icon(icon: const Icon(Icons.map), label: const Text('Bản đồ'), onPressed: () => widget.onGo(1))),
        ]),
        const SizedBox(height: 8),
        OutlinedButton.icon(icon: const Icon(Icons.replay), label: const Text('Danh sách nhà cần khảo sát lại'), onPressed: () => _open(context, 'resurvey')),
      ]),
    );
  }

  void _open(BuildContext context, String filter) =>
      Navigator.of(context).push(MaterialPageRoute(builder: (_) => HouseListScreen(filter: filter)));
}
