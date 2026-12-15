import 'package:flutter/material.dart';
import 'package:provider/provider.dart';

import '../core/app_state.dart';
import '../core/config.dart';
import '../widgets/common.dart';

/// Tài khoản: thông tin, giao diện sáng/tối, bộ nhớ đệm bản đồ, đăng xuất (DD-09).
class AccountScreen extends StatefulWidget {
  const AccountScreen({super.key});
  @override
  State<AccountScreen> createState() => _AccountScreenState();
}

class _AccountScreenState extends State<AccountScreen> {
  int? _tiles;

  @override
  void initState() {
    super.initState();
    context.read<AppState>().tiles.cachedCount().then((v) => mounted ? setState(() => _tiles = v) : null);
  }

  Future<void> _logout() async {
    final s = context.read<AppState>();
    final pending = s.sync.pending + s.sync.failed;
    var wipe = false;
    final ok = await showDialog<bool>(
      context: context,
      builder: (_) => StatefulBuilder(
        builder: (context, set) => AlertDialog(
          title: const Text('Đăng xuất'),
          content: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.start, children: [
            if (pending > 0) Text('Còn $pending bản ghi chưa đồng bộ. Nên đồng bộ trước khi đăng xuất.', style: const TextStyle(color: Colors.red, fontWeight: FontWeight.w600)),
            CheckboxListTile(
              contentPadding: EdgeInsets.zero,
              value: wipe,
              onChanged: pending > 0 ? null : (v) => set(() => wipe = v ?? false),
              title: const Text('Xóa dữ liệu hồ sơ trên máy'),
              subtitle: const Text('Dùng khi bàn giao thiết bị cho người khác'),
            ),
          ]),
          actions: [
            TextButton(onPressed: () => Navigator.pop(context, false), child: const Text('Hủy')),
            FilledButton(onPressed: () => Navigator.pop(context, true), child: const Text('Đăng xuất')),
          ],
        ),
      ),
    );
    if (ok == true) await s.logout(wipe: wipe);
  }

  @override
  Widget build(BuildContext context) {
    final s = context.watch<AppState>();
    final me = s.me ?? const {};
    return ListView(padding: const EdgeInsets.all(12), children: [
      Card(
        child: ListTile(
          leading: const CircleAvatar(child: Icon(Icons.person)),
          title: Text(s.displayName, style: const TextStyle(fontWeight: FontWeight.bold)),
          subtitle: Text([me['username'], ((me['roles'] as List?) ?? const []).join(', '), (me['scope'] as Map?)?['description']].whereType<String>().where((x) => x.isNotEmpty).join('\n')),
          isThreeLine: true,
        ),
      ),
      const SizedBox(height: 8),
      Text('Giao diện', style: Theme.of(context).textTheme.titleMedium),
      const SizedBox(height: 6),
      SegmentedButton<ThemeMode>(
        segments: const [
          ButtonSegment(value: ThemeMode.light, icon: Icon(Icons.light_mode), label: Text('Sáng')),
          ButtonSegment(value: ThemeMode.dark, icon: Icon(Icons.dark_mode), label: Text('Tối')),
          ButtonSegment(value: ThemeMode.system, icon: Icon(Icons.brightness_auto), label: Text('Theo máy')),
        ],
        selected: {s.themeMode},
        onSelectionChanged: (v) => s.setTheme(v.first),
      ),
      const SizedBox(height: 16),
      Card(
        child: Column(children: [
          ListTile(
            leading: const Icon(Icons.map),
            title: const Text('Bản đồ ngoại tuyến'),
            subtitle: Text('${_tiles == null ? '…' : fmtNum(_tiles)} ô đã lưu · nền: ${s.basemapKey}'),
            trailing: TextButton(
              onPressed: () async {
                await s.tiles.clear();
                setState(() => _tiles = 0);
              },
              child: const Text('Xóa'),
            ),
          ),
          ListTile(leading: const Icon(Icons.dns), title: const Text('Máy chủ'), subtitle: Text(s.api.dio.options.baseUrl)),
          ListTile(leading: const Icon(Icons.info_outline), title: Text(AppConfig.appName), subtitle: Text(AppConfig.unitName)),
        ]),
      ),
      const SizedBox(height: 16),
      OutlinedButton.icon(
        style: OutlinedButton.styleFrom(foregroundColor: Colors.red),
        icon: const Icon(Icons.logout),
        label: const Text('Đăng xuất'),
        onPressed: _logout,
      ),
    ]);
  }
}
