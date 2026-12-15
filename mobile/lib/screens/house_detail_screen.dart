import 'package:flutter/material.dart';
import 'package:flutter_map/flutter_map.dart';
import 'package:latlong2/latlong.dart';
import 'package:provider/provider.dart';

import '../core/api.dart';
import '../core/app_state.dart';
import '../widgets/common.dart';
import 'survey_form_screen.dart';

/// Chi tiết hồ sơ từ dữ liệu trên máy; khi có mạng bổ sung ảnh và lịch sử từ máy chủ.
class HouseDetailScreen extends StatefulWidget {
  const HouseDetailScreen({super.key, required this.id});
  final String id;
  @override
  State<HouseDetailScreen> createState() => _HouseDetailScreenState();
}

class _HouseDetailScreenState extends State<HouseDetailScreen> {
  Map<String, dynamic>? _h;
  Map<String, dynamic>? _server;
  List<dynamic>? _history;
  String? _serverError;

  late final AppState _state = context.read<AppState>();
  int _pending = -1;

  @override
  void initState() {
    super.initState();
    _state.sync.addListener(_onSync);
    _load();
  }

  @override
  void dispose() {
    _state.sync.removeListener(_onSync);
    super.dispose();
  }

  /// Reload after a sync run so the house code / version from the server show up.
  void _onSync() {
    final p = _state.sync.pending;
    if (p != _pending && !_state.sync.busy) {
      _pending = p;
      _load();
    }
  }

  Future<void> _load() async {
    final s = context.read<AppState>();
    final h = await s.db.house(widget.id);
    if (mounted) setState(() => _h = h);
    if (s.sync.online && h?['houseCode'] != null) {
      try {
        final r = await s.api.get<Map<String, dynamic>>('/houses/${widget.id}');
        final hist = await s.api.get<Map<String, dynamic>>('/houses/${widget.id}/history');
        if (mounted) setState(() {
          _server = r;
          _history = (hist['address'] as List?) ?? const [];
        });
      } on ApiError catch (e) {
        if (mounted) setState(() => _serverError = e.message);
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final s = context.watch<AppState>();
    final h = _h;
    if (h == null) return Scaffold(appBar: AppBar(), body: const Center(child: CircularProgressIndicator()));
    final st = s.repo.streetById(h['streetId'] as String?);
    final lng = (h['lng'] as num?)?.toDouble(), lat = (h['lat'] as num?)?.toDouble();
    // HS-10: surveyors may only edit houses flagged for resurvey.
    final canEdit = s.can('house.update') || (s.can('survey.task.execute') && h['needsResurvey'] == true);
    final photos = (_server?['photos'] as List?) ?? const [];
    return Scaffold(
      appBar: AppBar(title: Text('${h['currentNumber'] ?? 'Chưa số'} ${st?.name ?? h['rawStreetName'] ?? ''}'), actions: const [SyncBadge()]),
      floatingActionButton: canEdit
          ? FloatingActionButton.extended(
              icon: Icon(h['needsResurvey'] == true ? Icons.replay : Icons.edit),
              label: Text(h['needsResurvey'] == true ? 'Khảo sát lại' : 'Cập nhật'),
              onPressed: () async {
                await Navigator.of(context).push(MaterialPageRoute(builder: (_) => SurveyFormScreen(existing: h)));
                _load();
              },
            )
          : null,
      body: ListView(padding: const EdgeInsets.fromLTRB(16, 8, 16, 96), children: [
        if (h['local'] == true)
          const Card(color: Color(0xFFE3F2FD), child: ListTile(leading: Icon(Icons.cloud_upload, color: Colors.blue), title: Text('Có thay đổi chưa đồng bộ lên máy chủ'))),
        if (h['needsResurvey'] == true)
          Card(color: Colors.purple.shade50, child: ListTile(leading: const Icon(Icons.replay, color: Colors.purple), title: const Text('Cần khảo sát lại'), subtitle: Text(h['resurveyReason'] as String? ?? ''))),
        if (h['hasRuleWarning'] == true)
          Card(color: Colors.red.shade50, child: const ListTile(leading: Icon(Icons.warning_amber, color: Colors.red), title: Text('Hồ sơ có cảnh báo trùng số / sai quy tắc'))),
        InfoRow('Mã hồ sơ', h['houseCode'] as String? ?? 'Chưa cấp (chờ đồng bộ)'),
        InfoRow('Số nhà', h['currentNumber'] as String?),
        InfoRow('Trạng thái số', s.repo.label('NumberStatus', h['numberStatus'] as String?)),
        InfoRow('Tuyến', st?.name ?? h['rawStreetName'] as String?),
        InfoRow('Khu phố', s.repo.hamletName(h['hamletId'] as String?)),
        InfoRow('Phía', h['computedSide'] == null ? null : (h['computedSide'] == 'Left' ? 'Trái' : 'Phải') + (st == null ? '' : (h['computedSide'] == (st.oddSide.name == 'left' ? 'Left' : 'Right') ? ' (lẻ)' : ' (chẵn)'))),
        InfoRow('Cách đầu tuyến', h['chainageM'] == null ? null : '${fmtNum((h['chainageM'] as num).round())} m'),
        InfoRow('Địa chỉ mới', h['newAddress'] as String?),
        InfoRow('Địa chỉ cũ', h['oldAddress'] as String?),
        InfoRow('Chủ hộ', h['ownerName'] as String?),
        if (_server != null) InfoRow('CCCD', _server!['ownerIdNumber'] as String?),
        if (_server != null) InfoRow('Điện thoại', _server!['ownerPhone'] as String?),
        InfoRow('Giai đoạn duyệt', s.repo.label('ReviewStage', h['reviewStage'] as String?)),
        InfoRow('Biển số', h['plateStatus'] == null || h['plateStatus'] == '' ? 'Chưa cấp' : s.repo.label('PlateStatus', h['plateStatus'] as String?)),
        if (lng != null && lat != null) ...[
          const SizedBox(height: 8),
          SizedBox(
            height: 200,
            child: ClipRRect(
              borderRadius: BorderRadius.circular(12),
              child: FlutterMap(
                options: MapOptions(initialCenter: LatLng(lat, lng), initialZoom: 18, interactionOptions: const InteractionOptions(flags: InteractiveFlag.none)),
                children: [
                  TileLayer(urlTemplate: s.basemap.$1, tileProvider: s.tiles, userAgentPackageName: 'vn.bluestar.blueaddress_mobile', maxNativeZoom: s.basemap.$3),
                  if (st?.geometry != null) PolylineLayer(polylines: [Polyline(points: st!.geometry!.map((c) => LatLng(c[1], c[0])).toList(), strokeWidth: 5, color: Colors.blue.withValues(alpha: 0.6))]),
                  MarkerLayer(markers: [Marker(point: LatLng(lat, lng), child: Icon(Icons.location_on, color: houseColor(h), size: 36))]),
                ],
              ),
            ),
          ),
        ],
        if (_serverError != null) Padding(padding: const EdgeInsets.only(top: 8), child: Text(_serverError!, style: const TextStyle(color: Colors.red))),
        if (photos.isNotEmpty) ...[
          const SizedBox(height: 12),
          Text('Ảnh (${photos.length})', style: Theme.of(context).textTheme.titleMedium),
          const SizedBox(height: 6),
          SizedBox(
            height: 110,
            child: ListView(scrollDirection: Axis.horizontal, children: [
              for (final p in photos)
                Padding(
                  padding: const EdgeInsets.only(right: 8),
                  child: ClipRRect(
                    borderRadius: BorderRadius.circular(8),
                    child: Image.network('${s.api.dio.options.baseUrl}/houses/photos/${p['id']}?thumb=true',
                        headers: {'Authorization': 'Bearer ${s.api.accessToken}'}, width: 140, height: 110, fit: BoxFit.cover,
                        errorBuilder: (_, _, _) => const SizedBox(width: 140, child: Icon(Icons.broken_image))),
                  ),
                ),
            ]),
          ),
        ],
        if (_history != null && _history!.isNotEmpty) ...[
          const SizedBox(height: 12),
          Text('Lịch sử số nhà', style: Theme.of(context).textTheme.titleMedium),
          for (final e in _history!.take(10))
            ListTile(
              dense: true,
              contentPadding: EdgeInsets.zero,
              leading: const Icon(Icons.history),
              title: Text('${e['oldNumber'] ?? '—'} → ${e['newNumber'] ?? '—'} · ${s.repo.label('AddressChangeType', e['changeType'] as String?)}'),
              subtitle: Text('${fmtDateTime(DateTime.tryParse('${e['changedAt']}'))} · ${e['changedByName'] ?? ''}${e['reason'] != null ? ' · ${e['reason']}' : ''}'),
            ),
        ],
      ]),
    );
  }
}
