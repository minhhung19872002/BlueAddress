import 'package:flutter/material.dart';
import 'package:provider/provider.dart';

import '../core/api.dart';
import '../core/app_state.dart';
import '../widgets/common.dart';
import 'house_detail_screen.dart';
import 'install_screen.dart';
import 'survey_form_screen.dart';

const taskStatusLabel = {
  'Assigned': 'Được giao',
  'InProgress': 'Đang thực hiện',
  'Submitted': 'Đã gửi',
  'Completed': 'Hoàn thành',
  'Redo': 'Cần làm lại',
};
const _eventLabel = {
  'Assigned': 'Giao nhiệm vụ', 'Updated': 'Cập nhật', 'Started': 'Bắt đầu', 'Submitted': 'Gửi kết quả', 'Issue': 'Báo cáo vấn đề',
  'Reviewed': 'Nghiệm thu', 'Completed': 'Hoàn thành', 'Redo': 'Yêu cầu làm lại',
};
const _resultLabel = {'Pending': 'Chờ nghiệm thu', 'Passed': 'Đạt', 'Resurvey': 'Làm lại'};
const _plateLabel = {'Issued': 'Chờ gắn', 'Installed': 'Đã gắn', 'NotInstalled': 'Chưa gắn được', 'Revoked': 'Đã thu hồi'};

Color taskStatusColor(String s) => switch (s) {
      'Redo' => Colors.red,
      'InProgress' => Colors.blue,
      'Submitted' => Colors.orange,
      'Completed' => Colors.green,
      _ => Colors.grey,
    };

String _date(Object? v) {
  if (v == null) return '';
  final d = DateTime.tryParse(v.toString());
  if (d == null) return v.toString();
  final l = d.isUtc ? d.toLocal() : d;
  String two(int x) => x.toString().padLeft(2, '0');
  return v.toString().length <= 10 ? '${two(l.day)}/${two(l.month)}/${l.year}' : '${two(l.day)}/${two(l.month)}/${l.year} ${two(l.hour)}:${two(l.minute)}';
}

Future<String?> askText(BuildContext context, String title, String hint, {bool required = true}) async {
  final c = TextEditingController();
  return showDialog<String>(
    context: context,
    builder: (ctx) => AlertDialog(
      title: Text(title),
      content: TextField(controller: c, autofocus: true, maxLines: 3, decoration: InputDecoration(hintText: hint, border: const OutlineInputBorder())),
      actions: [
        TextButton(onPressed: () => Navigator.pop(ctx), child: const Text('Hủy')),
        FilledButton(
          onPressed: () {
            if (required && c.text.trim().isEmpty) return;
            Navigator.pop(ctx, c.text.trim());
          },
          child: const Text('Xác nhận'),
        ),
      ],
    ),
  );
}

/// DD-04 Nhiệm vụ của tôi: danh sách nhiệm vụ khảo sát / gắn biển được giao (dùng được khi mất mạng).
class TasksScreen extends StatefulWidget {
  const TasksScreen({super.key});
  @override
  State<TasksScreen> createState() => _TasksScreenState();
}

class _TasksScreenState extends State<TasksScreen> {
  @override
  Widget build(BuildContext context) {
    final store = context.watch<AppState>().tasks;
    final list = store.tasks;
    return RefreshIndicator(
      onRefresh: store.refresh,
      child: ListView(
        padding: const EdgeInsets.all(12),
        children: [
          if (store.error != null)
            Card(color: Colors.orange.shade50, child: ListTile(leading: const Icon(Icons.cloud_off), title: Text(store.error!), subtitle: Text(store.fetchedAt == null ? 'Chưa có dữ liệu trên máy' : 'Dữ liệu lúc ${_date(store.fetchedAt!.toUtc().toIso8601String())}'))),
          if (store.loading && list.isEmpty) const Padding(padding: EdgeInsets.all(32), child: Center(child: CircularProgressIndicator())),
          if (!store.loading && list.isEmpty) const Padding(padding: EdgeInsets.all(32), child: Center(child: Text('Chưa có nhiệm vụ nào được giao'))),
          for (final t in list) _TaskCard(t: t),
        ],
      ),
    );
  }
}

class _TaskCard extends StatelessWidget {
  const _TaskCard({required this.t});
  final Map<String, dynamic> t;

  @override
  Widget build(BuildContext context) {
    final status = t['status'] as String;
    final quota = (t['quotaHouses'] as num?)?.toInt() ?? 0;
    final done = (t['done'] as num?)?.toInt() ?? 0;
    final install = t['type'] == 'Install';
    return Card(
      child: InkWell(
        borderRadius: BorderRadius.circular(12),
        onTap: () => Navigator.of(context).push(MaterialPageRoute(builder: (_) => TaskDetailScreen(taskId: t['id'] as String, summary: t))),
        child: Padding(
          padding: const EdgeInsets.all(12),
          child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            Row(children: [
              Icon(install ? Icons.signpost_outlined : Icons.fact_check_outlined, color: Theme.of(context).colorScheme.primary),
              const SizedBox(width: 8),
              Expanded(child: Text('${t['campaign']}${t['zone'] != null ? ' – ${t['zone']}' : ''}', style: const TextStyle(fontWeight: FontWeight.w600))),
              Chip(label: Text(taskStatusLabel[status] ?? status), backgroundColor: taskStatusColor(status).withValues(alpha: .15), side: BorderSide.none, visualDensity: VisualDensity.compact),
            ]),
            const SizedBox(height: 4),
            Text('${install ? 'Thi công gắn biển' : 'Khảo sát'}${t['dueDate'] != null ? ' · Hạn ${_date(t['dueDate'])}' : ''}${t['overdue'] == true ? ' · TRỄ HẠN' : ''}',
                style: TextStyle(color: t['overdue'] == true ? Colors.red : Theme.of(context).colorScheme.onSurfaceVariant)),
            const SizedBox(height: 8),
            LinearProgressIndicator(value: quota == 0 ? 0 : (done / quota).clamp(0, 1).toDouble(), minHeight: 6, borderRadius: BorderRadius.circular(3)),
            const SizedBox(height: 4),
            Text('$done/$quota nhà · ${t['passed']} đạt · ${t['resurvey']} cần làm lại', style: const TextStyle(fontSize: 12)),
          ]),
        ),
      ),
    );
  }
}

/// Chi tiết nhiệm vụ: dòng thời gian, phản hồi nghiệm thu, danh sách nhà / biển, bắt đầu, gửi kết quả, báo cáo vấn đề.
class TaskDetailScreen extends StatefulWidget {
  const TaskDetailScreen({super.key, required this.taskId, this.summary});
  final String taskId;
  final Map<String, dynamic>? summary;
  @override
  State<TaskDetailScreen> createState() => _TaskDetailScreenState();
}

class _TaskDetailScreenState extends State<TaskDetailScreen> {
  Map<String, dynamic>? _d;
  String? _error;
  bool _loading = true;

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    setState(() => _loading = true);
    try {
      final d = await context.read<AppState>().tasks.detail(widget.taskId);
      if (!mounted) return;
      setState(() {
        _d = d;
        _error = d == null ? 'Nhiệm vụ chưa được tải về máy. Hãy kết nối mạng để mở lần đầu.' : null;
      });
    } on ApiError catch (e) {
      if (mounted) setState(() => _error = e.message);
    } finally {
      if (mounted) setState(() => _loading = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final s = context.read<AppState>();
    final d = _d;
    final t = (d?['task'] as Map<String, dynamic>?) ?? widget.summary;
    return Scaffold(
      appBar: AppBar(title: Text(t == null ? 'Nhiệm vụ' : (t['type'] == 'Install' ? 'Nhiệm vụ gắn biển' : 'Nhiệm vụ khảo sát')), actions: const [SyncBadge(), SizedBox(width: 4)]),
      floatingActionButton: d != null && t!['type'] == 'Survey' && t['status'] != 'Completed' && t['status'] != 'Submitted'
          ? FloatingActionButton.extended(
              icon: const Icon(Icons.add_home_work_outlined),
              label: const Text('Khảo sát nhà'),
              onPressed: () async {
                await Navigator.of(context).push(MaterialPageRoute(builder: (_) => SurveyFormScreen(useGps: true, taskId: widget.taskId)));
                if (mounted) _load();
              },
            )
          : null,
      body: _loading && d == null
          ? const Center(child: CircularProgressIndicator())
          : d == null
              ? Center(child: Padding(padding: const EdgeInsets.all(24), child: Text(_error ?? 'Không có dữ liệu', textAlign: TextAlign.center)))
              : RefreshIndicator(onRefresh: _load, child: _body(s, d)),
    );
  }

  Widget _body(AppState s, Map<String, dynamic> d) {
    final t = d['task'] as Map<String, dynamic>;
    final status = t['status'] as String;
    final install = t['type'] == 'Install';
    final houses = (d['houses'] as List).cast<Map<String, dynamic>>();
    final events = (d['events'] as List).cast<Map<String, dynamic>>();
    final redo = houses.where((h) => h['result'] == 'Resurvey').toList();
    final mine = t['assigneeUserId'] == s.me?['id'];
    final canStart = mine && (status == 'Assigned' || status == 'Redo');
    final canSubmit = mine && (status == 'InProgress' || status == 'Redo');
    return ListView(padding: const EdgeInsets.fromLTRB(12, 12, 12, 96), children: [
      Card(
        child: Padding(
          padding: const EdgeInsets.all(12),
          child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            Text('${t['campaign']}${t['zone'] != null ? ' – ${t['zone']}' : ''}', style: Theme.of(context).textTheme.titleMedium),
            const SizedBox(height: 6),
            Wrap(spacing: 8, children: [
              Chip(label: Text(taskStatusLabel[status] ?? status), backgroundColor: taskStatusColor(status).withValues(alpha: .15), side: BorderSide.none),
              if (t['overdue'] == true) const Chip(label: Text('Trễ hạn'), side: BorderSide.none),
            ]),
            InfoRow('Chỉ tiêu', '${t['quotaHouses']} nhà'),
            InfoRow(install ? 'Đã xử lý biển' : 'Đã khảo sát', '${t['done']}'),
            InfoRow('Đạt / chờ / làm lại', '${t['passed']} / ${t['pending']} / ${t['resurvey']}'),
            InfoRow('Hạn', _date(t['dueDate'])),
            if ((t['notes'] as String?)?.isNotEmpty == true) InfoRow('Ghi chú', t['notes'] as String),
            const SizedBox(height: 8),
            Wrap(spacing: 8, runSpacing: 8, children: [
              if (canStart)
                FilledButton.icon(icon: const Icon(Icons.play_arrow), label: const Text('Bắt đầu'), onPressed: () async {
                  await s.tasks.start(t);
                  if (mounted) toast(context, s.sync.online ? 'Đã bắt đầu nhiệm vụ' : 'Đã lưu trên máy, sẽ gửi khi có mạng');
                  _load();
                }),
              if (canSubmit)
                FilledButton.icon(icon: const Icon(Icons.send), label: const Text('Gửi kết quả'), onPressed: () async {
                  final pendingHouses = await s.db.count('sync_queue', "status <> 'done' AND kind IN ('house.create','house.update','photo','plate.install')");
                  if (!mounted) return;
                  final note = await askText(context, 'Gửi kết quả nhiệm vụ',
                      pendingHouses > 0 ? 'Còn $pendingHouses mục chờ đồng bộ, sẽ gửi trước kết quả. Ghi chú (tùy chọn)' : 'Ghi chú (tùy chọn)', required: false);
                  if (note == null) return;
                  await s.tasks.submit(t, note.isEmpty ? null : note);
                  if (mounted) toast(context, 'Đã gửi kết quả');
                  _load();
                }),
              if (mine && status != 'Completed')
                OutlinedButton.icon(icon: const Icon(Icons.report_problem_outlined), label: const Text('Báo cáo vấn đề'), onPressed: () async {
                  final r = await askText(context, 'Báo cáo vấn đề', 'Mô tả vấn đề tại hiện trường');
                  if (r == null) return;
                  await s.tasks.reportIssue(t, r);
                  if (mounted) toast(context, 'Đã gửi báo cáo');
                }),
            ]),
          ]),
        ),
      ),
      if (redo.isNotEmpty) ...[
        const SizedBox(height: 8),
        Card(
          color: Colors.red.withValues(alpha: .08),
          child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            ListTile(leading: const Icon(Icons.replay, color: Colors.red), title: Text('${redo.length} nhà cần ${install ? 'thi công' : 'khảo sát'} lại')),
            for (final h in redo) _houseTile(s, t, h, install),
          ]),
        ),
      ],
      const SizedBox(height: 8),
      Text(install ? 'Biển cần gắn (${houses.length})' : 'Nhà đã khảo sát (${houses.length})', style: Theme.of(context).textTheme.titleSmall),
      if (houses.isEmpty) Padding(padding: const EdgeInsets.all(16), child: Text(install ? 'Không có biển trong phân vùng' : 'Bấm "Khảo sát nhà" để lập hồ sơ trong nhiệm vụ này')),
      for (final h in houses.where((h) => h['result'] != 'Resurvey')) Card(child: _houseTile(s, t, h, install)),
      const SizedBox(height: 8),
      Text('Dòng thời gian', style: Theme.of(context).textTheme.titleSmall),
      Card(
        child: Column(children: [
          for (final e in events.reversed)
            ListTile(
              dense: true,
              leading: Icon(Icons.circle, size: 12, color: e['eventType'] == 'Redo' || e['eventType'] == 'Issue' ? Colors.red : e['eventType'] == 'Completed' ? Colors.green : Colors.blueGrey),
              title: Text('${_eventLabel[e['eventType']] ?? e['eventType']} · ${_date(e['at'])}'),
              subtitle: Text('${e['byUserName'] ?? ''}\n${e['message'] ?? ''}'),
              isThreeLine: true,
            ),
        ]),
      ),
    ]);
  }

  Widget _houseTile(AppState s, Map<String, dynamic> t, Map<String, dynamic> h, bool install) {
    final plate = h['plate'] as Map<String, dynamic>?;
    final issues = ((h['issues'] as List?) ?? const []).cast<String>();
    final result = h['result'] as String;
    final note = h['reviewNote'] as String?;
    final sub = <String>[
      if (h['street'] != null) h['street'] as String,
      if (install && plate != null) 'Biển ${plate['plateNumber']}: ${_plateLabel[plate['status']] ?? plate['status']}${plate['pendingSync'] == true ? ' (chờ đồng bộ)' : ''}',
      'Nghiệm thu: ${_resultLabel[result] ?? result}',
      if (note != null && note.isNotEmpty) 'Phản hồi: $note',
      ...issues,
    ];
    final canInstall = install && plate != null && (plate['status'] == 'Issued' || plate['status'] == 'NotInstalled' || result == 'Resurvey') && t['status'] != 'Completed';
    return ListTile(
      leading: CircleAvatar(
        backgroundColor: (result == 'Passed' ? Colors.green : result == 'Resurvey' ? Colors.red : issues.isNotEmpty ? Colors.orange : Colors.blueGrey).withValues(alpha: .2),
        child: Text(h['currentNumber']?.toString() ?? '?', style: const TextStyle(fontSize: 12)),
      ),
      title: Text('${h['houseCode']}${h['ownerName'] != null ? ' · ${h['ownerName']}' : ''}'),
      subtitle: Text(sub.join('\n')),
      isThreeLine: sub.length > 1,
      trailing: canInstall
          ? FilledButton.tonal(
              onPressed: () async {
                final ok = await Navigator.of(context).push<bool>(MaterialPageRoute(builder: (_) => InstallScreen(plate: plate, house: h, taskId: t['id'] as String)));
                if (ok == true && mounted) _load();
              },
              child: const Text('Xác nhận'),
            )
          : const Icon(Icons.chevron_right),
      onTap: () async {
        final local = await s.db.house(h['houseId'] as String);
        if (!mounted) return;
        if (local == null) return toast(context, 'Hồ sơ chưa có trên máy, hãy đồng bộ', error: true);
        // A survey house sent back for resurvey opens straight in the form (HS-10 clears the flag on save).
        await Navigator.of(context).push(MaterialPageRoute(
            builder: (_) => !install && result == 'Resurvey' && t['status'] != 'Completed'
                ? SurveyFormScreen(existing: local, taskId: t['id'] as String)
                : HouseDetailScreen(id: h['houseId'] as String)));
        if (mounted) _load();
      },
    );
  }
}
