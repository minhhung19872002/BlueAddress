import 'package:flutter/material.dart';
import 'package:provider/provider.dart';

import '../core/app_state.dart';
import '../widgets/common.dart';
import 'account_screen.dart';
import 'dashboard_screen.dart';
import 'map_screen.dart';
import 'search_screen.dart';
import 'sync_screen.dart';
import 'tasks_screen.dart';

/// Bottom navigation; the network / pending badge is shown on every tab (DD-06).
class HomeShell extends StatefulWidget {
  const HomeShell({super.key});
  @override
  State<HomeShell> createState() => _HomeShellState();
}

class _HomeShellState extends State<HomeShell> {
  int _tab = 0;
  void go(int i) => setState(() => _tab = i);

  @override
  Widget build(BuildContext context) {
    final s = context.watch<AppState>();
    // DD-04: field officers get a "Nhiệm vụ" tab; search then moves to the app bar.
    final tasks = s.hasTasks;
    final pages = [
      DashboardScreen(onGo: go),
      const MapScreen(),
      tasks ? const TasksScreen() : const SearchScreen(),
      const SyncScreen(embedded: true),
      const AccountScreen(),
    ];
    final titles = ['Tổng quan', 'Bản đồ', tasks ? 'Nhiệm vụ của tôi' : 'Tra cứu hồ sơ', 'Đồng bộ', 'Tài khoản'];
    return Scaffold(
      appBar: AppBar(
        title: Text(titles[_tab]),
        actions: [
          if (tasks)
            IconButton(
              tooltip: 'Tra cứu hồ sơ',
              icon: const Icon(Icons.search),
              onPressed: () => Navigator.of(context).push(MaterialPageRoute(
                  builder: (_) => Scaffold(appBar: AppBar(title: const Text('Tra cứu hồ sơ')), body: const SearchScreen()))),
            ),
          const SyncBadge(),
          const SizedBox(width: 4),
        ],
      ),
      body: IndexedStack(index: _tab, children: pages),
      bottomNavigationBar: NavigationBar(
        selectedIndex: _tab,
        onDestinationSelected: go,
        destinations: [
          const NavigationDestination(icon: Icon(Icons.dashboard_outlined), selectedIcon: Icon(Icons.dashboard), label: 'Tổng quan'),
          const NavigationDestination(icon: Icon(Icons.map_outlined), selectedIcon: Icon(Icons.map), label: 'Bản đồ'),
          tasks
              ? NavigationDestination(
                  icon: ListenableBuilder(
                    listenable: s.tasks,
                    builder: (_, _) {
                      final open = s.tasks.tasks.where((t) => t['status'] == 'Assigned' || t['status'] == 'Redo').length;
                      return Badge(isLabelVisible: open > 0, label: Text('$open'), child: const Icon(Icons.assignment_outlined));
                    },
                  ),
                  label: 'Nhiệm vụ')
              : const NavigationDestination(icon: Icon(Icons.search), label: 'Tra cứu'),
          NavigationDestination(
            icon: ListenableBuilder(
              listenable: s.sync,
              builder: (_, _) => Badge(isLabelVisible: s.sync.pending + s.sync.failed > 0, label: Text('${s.sync.pending + s.sync.failed}'), child: const Icon(Icons.sync)),
            ),
            label: 'Đồng bộ',
          ),
          const NavigationDestination(icon: Icon(Icons.person_outline), selectedIcon: Icon(Icons.person), label: 'Tài khoản'),
        ],
      ),
    );
  }
}
