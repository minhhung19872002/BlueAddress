import 'dart:async';

import 'package:flutter/material.dart';
import 'package:provider/provider.dart';

import '../core/app_state.dart';
import '../widgets/common.dart';
import 'house_list_screen.dart';
import 'qr_scan_screen.dart';

/// DD-07 Tra cứu hồ sơ trên máy: mã, số nhà, chủ hộ, địa chỉ (không dấu).
class SearchScreen extends StatefulWidget {
  const SearchScreen({super.key});
  @override
  State<SearchScreen> createState() => _SearchScreenState();
}

class _SearchScreenState extends State<SearchScreen> {
  final _q = TextEditingController();
  String? _filter;
  List<Map<String, dynamic>> _rows = [];
  Timer? _debounce;
  bool _loading = false;

  @override
  void initState() {
    super.initState();
    _run();
  }

  Future<void> _run() async {
    setState(() => _loading = true);
    final r = await queryHouses(context.read<AppState>(), q: _q.text, filter: _filter);
    if (mounted) setState(() {
      _rows = r;
      _loading = false;
    });
  }

  @override
  Widget build(BuildContext context) {
    Widget chip(String? f, String label) => Padding(
          padding: const EdgeInsets.only(right: 6),
          child: ChoiceChip(label: Text(label), selected: _filter == f, onSelected: (_) {
            setState(() => _filter = f);
            _run();
          }),
        );
    return Column(children: [
      Padding(
        padding: const EdgeInsets.fromLTRB(12, 12, 12, 4),
        child: Row(children: [
          Expanded(
            child: TextField(
              controller: _q,
              decoration: InputDecoration(
                hintText: 'Mã hồ sơ, số nhà, chủ hộ, địa chỉ…',
                prefixIcon: const Icon(Icons.search),
                suffixIcon: _q.text.isEmpty ? null : IconButton(tooltip: 'Xóa', icon: const Icon(Icons.clear), onPressed: () {
                  _q.clear();
                  _run();
                }),
              ),
              onChanged: (_) {
                _debounce?.cancel();
                _debounce = Timer(const Duration(milliseconds: 300), _run);
              },
            ),
          ),
          const SizedBox(width: 8),
          IconButton.filledTonal(
            tooltip: 'Quét mã QR',
            iconSize: 28,
            icon: const Icon(Icons.qr_code_scanner),
            onPressed: () => Navigator.of(context).push(MaterialPageRoute(builder: (_) => const QrScanScreen())),
          ),
        ]),
      ),
      SingleChildScrollView(
        scrollDirection: Axis.horizontal,
        padding: const EdgeInsets.symmetric(horizontal: 12),
        child: Row(children: [chip(null, 'Tất cả'), chip('resurvey', 'Cần khảo sát lại'), chip('noNumber', 'Chưa có số'), chip('plates', 'Biển cần gắn'), chip('local', 'Chưa đồng bộ')]),
      ),
      if (_loading) const LinearProgressIndicator(),
      Expanded(
        child: _rows.isEmpty && !_loading
            ? const Center(child: Text('Không tìm thấy hồ sơ trên máy'))
            : ListView.separated(
                itemCount: _rows.length + 1,
                separatorBuilder: (_, _) => const Divider(height: 1),
                itemBuilder: (_, i) => i == _rows.length
                    ? Padding(padding: const EdgeInsets.all(12), child: Text(_rows.length >= 200 ? 'Hiển thị 200 kết quả đầu, nhập thêm từ khóa để thu hẹp' : '${fmtNum(_rows.length)} kết quả', textAlign: TextAlign.center))
                    : HouseTile(_rows[i]),
              ),
      ),
    ]);
  }
}
