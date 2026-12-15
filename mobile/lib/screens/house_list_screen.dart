import 'package:flutter/material.dart';
import 'package:provider/provider.dart';

import '../core/app_state.dart';
import '../domain/numbering.dart';
import '../widgets/common.dart';
import 'house_detail_screen.dart';

/// Local (offline) house queries.
Future<List<Map<String, dynamic>>> queryHouses(AppState s, {String q = '', String? filter, int limit = 200}) {
  final where = <String>[];
  final args = <Object?>[];
  final k = vnKey(q);
  if (k.isNotEmpty) {
    for (final w in k.split(' ')) {
      where.add('search LIKE ?');
      args.add('%$w%');
    }
  }
  if (filter == 'resurvey') where.add('needs_resurvey = 1');
  if (filter == 'local') where.add('local_only = 1');
  if (filter == 'plates') where.add("json LIKE '%\"plateStatus\":\"Issued\"%'");
  if (filter == 'noNumber') where.add('number IS NULL');
  return s.db.housesWhere(where.isEmpty ? '1=1' : where.join(' AND '), args, limit: limit, orderBy: 'street_id, number');
}

class HouseTile extends StatelessWidget {
  const HouseTile(this.h, {super.key, this.trailing});
  final Map<String, dynamic> h;
  final Widget? trailing;

  @override
  Widget build(BuildContext context) {
    final s = context.read<AppState>();
    final street = s.repo.streetById(h['streetId'] as String?)?.name ?? h['rawStreetName'] as String? ?? '';
    final num = h['currentNumber'] as String?;
    return ListTile(
      leading: CircleAvatar(backgroundColor: houseColor(h), foregroundColor: Colors.white, child: Text(num ?? '?', style: const TextStyle(fontSize: 12, fontWeight: FontWeight.bold))),
      title: Text('${num ?? 'Chưa có số'} $street', style: const TextStyle(fontWeight: FontWeight.w600)),
      subtitle: Text([
        h['houseCode'] ?? 'Chưa đồng bộ',
        if (h['ownerName'] != null) h['ownerName'],
        s.repo.hamletName(h['hamletId'] as String?),
      ].whereType<String>().join(' · ')),
      trailing: trailing ??
          Wrap(spacing: 4, children: [
            if (h['local'] == true) const Tooltip(message: 'Chưa đồng bộ', child: Icon(Icons.cloud_upload, color: Colors.blue)),
            if (h['needsResurvey'] == true) const Tooltip(message: 'Cần khảo sát lại', child: Icon(Icons.replay, color: Colors.purple)),
            if (h['hasRuleWarning'] == true) const Tooltip(message: 'Có cảnh báo quy tắc', child: Icon(Icons.warning_amber, color: Colors.red)),
          ]),
      onTap: () => Navigator.of(context).push(MaterialPageRoute(builder: (_) => HouseDetailScreen(id: h['id'] as String))),
    );
  }
}

/// Fixed-filter list (cần khảo sát lại, biển cần gắn…).
class HouseListScreen extends StatefulWidget {
  const HouseListScreen({super.key, required this.filter});
  final String filter;
  @override
  State<HouseListScreen> createState() => _HouseListScreenState();
}

class _HouseListScreenState extends State<HouseListScreen> {
  List<Map<String, dynamic>>? _rows;

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    final r = await queryHouses(context.read<AppState>(), filter: widget.filter, limit: 1000);
    if (mounted) setState(() => _rows = r);
  }

  @override
  Widget build(BuildContext context) {
    final title = switch (widget.filter) { 'resurvey' => 'Nhà cần khảo sát lại', 'plates' => 'Biển số cần gắn', 'local' => 'Hồ sơ chưa đồng bộ', _ => 'Hồ sơ' };
    return Scaffold(
      appBar: AppBar(title: Text(title), actions: const [SyncBadge()]),
      body: _rows == null
          ? const Center(child: CircularProgressIndicator())
          : _rows!.isEmpty
              ? const Center(child: Text('Không có hồ sơ nào'))
              : RefreshIndicator(
                  onRefresh: _load,
                  child: ListView.separated(
                    itemCount: _rows!.length,
                    separatorBuilder: (_, _) => const Divider(height: 1),
                    itemBuilder: (_, i) {
                      final h = _rows![i];
                      return Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                        HouseTile(h),
                        if (widget.filter == 'resurvey' && h['resurveyReason'] != null)
                          Padding(padding: const EdgeInsets.fromLTRB(72, 0, 16, 10), child: Text('Lý do: ${h['resurveyReason']}', style: const TextStyle(color: Colors.purple))),
                      ]);
                    },
                  ),
                ),
    );
  }
}
