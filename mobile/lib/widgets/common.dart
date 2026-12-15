import 'package:flutter/material.dart';
import 'package:intl/intl.dart';
import 'package:provider/provider.dart';

import '../core/app_state.dart';
import '../core/sync.dart';
import '../screens/sync_screen.dart';

final _dt = DateFormat('dd/MM/yyyy HH:mm', 'vi');
final _num = NumberFormat.decimalPattern('vi');
String fmtDateTime(DateTime? d) => d == null ? '' : _dt.format(d.toLocal());
String fmtNum(num? n) => n == null ? '' : _num.format(n);

/// DD-06: network state + pending records, always visible in the app bar.
class SyncBadge extends StatelessWidget {
  const SyncBadge({super.key});

  @override
  Widget build(BuildContext context) {
    final sync = context.watch<AppState>().sync;
    return ListenableBuilder(
      listenable: sync,
      builder: (context, _) {
        final color = sync.online ? Colors.green.shade600 : Colors.red.shade600;
        return InkWell(
          borderRadius: BorderRadius.circular(20),
          onTap: () => Navigator.of(context).push(MaterialPageRoute(builder: (_) => const SyncScreen())),
          child: Padding(
            padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 6),
            child: Row(mainAxisSize: MainAxisSize.min, children: [
              Icon(sync.online ? Icons.cloud_done : Icons.cloud_off, color: color, size: 22),
              const SizedBox(width: 4),
              Text(sync.online ? 'Trực tuyến' : 'Ngoại tuyến', style: TextStyle(color: color, fontWeight: FontWeight.w600, fontSize: 13)),
              if (sync.busy) const Padding(padding: EdgeInsets.only(left: 6), child: SizedBox(width: 14, height: 14, child: CircularProgressIndicator(strokeWidth: 2))),
              if (sync.pending + sync.failed > 0)
                Padding(
                  padding: const EdgeInsets.only(left: 6),
                  child: Badge(
                    label: Text('${sync.pending + sync.failed}'),
                    backgroundColor: sync.failed > 0 ? Colors.red : Colors.orange.shade700,
                    child: const Icon(Icons.sync, size: 22),
                  ),
                ),
            ]),
          ),
        );
      },
    );
  }
}

Color statusColor(String? s) => switch (s) {
      SyncStatus.done => Colors.green.shade700,
      SyncStatus.syncing => Colors.blue.shade700,
      SyncStatus.conflict => Colors.purple.shade700,
      SyncStatus.error => Colors.red.shade700,
      _ => Colors.orange.shade800,
    };

/// House marker colour by number status (same palette as the web map).
Color houseColor(Map<String, dynamic> h) {
  if (h['local'] == true) return Colors.blue.shade700;
  if (h['needsResurvey'] == true) return Colors.purple;
  if (h['hasRuleWarning'] == true) return Colors.red.shade700;
  return switch (h['numberStatus']) {
    'HasNumber' => Colors.green.shade700,
    'NoNumber' => Colors.grey.shade700,
    'PlannedNew' => Colors.orange.shade800,
    'PlannedChange' => Colors.amber.shade800,
    _ => Colors.grey,
  };
}

void toast(BuildContext context, String msg, {bool error = false}) {
  ScaffoldMessenger.of(context)
    ..hideCurrentSnackBar()
    ..showSnackBar(SnackBar(content: Text(msg), backgroundColor: error ? Colors.red.shade700 : null, behavior: SnackBarBehavior.floating));
}

class InfoRow extends StatelessWidget {
  const InfoRow(this.label, this.value, {super.key});
  final String label;
  final String? value;

  @override
  Widget build(BuildContext context) => Padding(
        padding: const EdgeInsets.symmetric(vertical: 6),
        child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
          SizedBox(width: 130, child: Text(label, style: TextStyle(color: Theme.of(context).colorScheme.onSurfaceVariant))),
          Expanded(child: Text(value == null || value!.isEmpty ? '—' : value!, style: const TextStyle(fontWeight: FontWeight.w500))),
        ]),
      );
}
