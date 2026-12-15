import 'dart:async';
import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:flutter_map/flutter_map.dart';
import 'package:geolocator/geolocator.dart';
import 'package:latlong2/latlong.dart';
import 'package:provider/provider.dart';

import '../core/app_state.dart';
import '../core/tiles.dart';
import '../domain/numbering.dart';
import '../widgets/common.dart';
import 'house_detail_screen.dart';
import 'house_list_screen.dart';
import 'survey_form_screen.dart';

/// Current GPS fix with accuracy; null when permission is denied or the service is off.
Future<Position?> currentPosition(BuildContext context) async {
  try {
    if (!await Geolocator.isLocationServiceEnabled()) {
      if (context.mounted) toast(context, 'Hãy bật định vị (GPS) trên thiết bị', error: true);
      return null;
    }
    var p = await Geolocator.checkPermission();
    if (p == LocationPermission.denied) p = await Geolocator.requestPermission();
    if (p == LocationPermission.denied || p == LocationPermission.deniedForever) {
      if (context.mounted) toast(context, 'Ứng dụng chưa được cấp quyền vị trí', error: true);
      return null;
    }
    return await Geolocator.getCurrentPosition(locationSettings: const LocationSettings(accuracy: LocationAccuracy.best, timeLimit: Duration(seconds: 20)));
  } catch (e) {
    if (context.mounted) toast(context, 'Không lấy được vị trí: $e', error: true);
    return null;
  }
}

/// DD-03 Bản đồ hiện trường: nhà theo trạng thái (gom cụm khi thu nhỏ), vị trí GPS, khu được phân công, tải bản đồ ngoại tuyến.
class MapScreen extends StatefulWidget {
  const MapScreen({super.key});
  @override
  State<MapScreen> createState() => _MapScreenState();
}

class _MapScreenState extends State<MapScreen> {
  final _map = MapController();
  List<Map<String, dynamic>> _houses = [];
  Position? _me;
  Timer? _debounce;
  bool _showStreets = true;

  static const _fallbackCenter = LatLng(10.5359, 106.4139); // UBND phường Tân An

  LatLng get _initialCenter {
    final office = context.read<AppState>().repo.settings['officeLocation'] as List?; // [lng, lat]
    if (office != null && office.length == 2) return LatLng((office[1] as num).toDouble(), (office[0] as num).toDouble());
    return _fallbackCenter;
  }

  DateTime? _lastPull;
  late final AppState _state = context.read<AppState>();

  @override
  void initState() {
    super.initState();
    _state.sync.addListener(_onSync);
  }

  @override
  void dispose() {
    _state.sync.removeListener(_onSync);
    _debounce?.cancel();
    super.dispose();
  }

  /// New data pulled or a local save → refresh markers.
  void _onSync() {
    if (_state.sync.lastPull != _lastPull || !_state.sync.busy) {
      _lastPull = _state.sync.lastPull;
      try {
        _onMove(_map.camera);
      } catch (_) {
        // map not rendered yet; onMapReady loads it
      }
    }
  }

  void _onMove(MapCamera cam) {
    _debounce?.cancel();
    _debounce = Timer(const Duration(milliseconds: 250), () => _load(cam));
  }

  Future<void> _load(MapCamera cam) async {
    final b = cam.visibleBounds;
    final rows = await context.read<AppState>().db.housesInBox(b.west, b.south, b.east, b.north, limit: 4000);
    if (mounted) setState(() => _houses = rows);
  }

  /// Grid clustering below zoom 17 (keeps thousands of houses smooth on low-end phones).
  List<Marker> _markers(MapCamera cam) {
    final withPos = _houses.where((h) => h['lat'] != null).toList();
    if (cam.zoom >= 17 || withPos.length < 150) {
      return [
        for (final h in withPos)
          Marker(
            point: LatLng((h['lat'] as num).toDouble(), (h['lng'] as num).toDouble()),
            width: cam.zoom >= 18 ? 44 : 18,
            height: cam.zoom >= 18 ? 26 : 18,
            child: GestureDetector(
              onTap: () => _showHouse(h),
              child: cam.zoom >= 18
                  ? Container(
                      alignment: Alignment.center,
                      decoration: BoxDecoration(color: houseColor(h), borderRadius: BorderRadius.circular(6), border: Border.all(color: Colors.white, width: 1.5)),
                      child: Text((h['currentNumber'] as String?) ?? '?', style: const TextStyle(color: Colors.white, fontSize: 11, fontWeight: FontWeight.bold), overflow: TextOverflow.clip),
                    )
                  : Container(decoration: BoxDecoration(color: houseColor(h), shape: BoxShape.circle, border: Border.all(color: Colors.white, width: 2))),
            ),
          ),
      ];
    }
    final cell = 360 / math.pow(2, cam.zoom) * (80 / 256);
    final groups = <String, List<Map<String, dynamic>>>{};
    for (final h in withPos) {
      final k = '${((h['lng'] as num) / cell).floor()}_${((h['lat'] as num) / cell).floor()}';
      (groups[k] ??= []).add(h);
    }
    return [
      for (final g in groups.values)
        () {
          final lat = g.map((h) => (h['lat'] as num).toDouble()).reduce((a, b) => a + b) / g.length;
          final lng = g.map((h) => (h['lng'] as num).toDouble()).reduce((a, b) => a + b) / g.length;
          final size = g.length == 1 ? 18.0 : 30 + math.min(20, math.log(g.length) * 4).toDouble();
          return Marker(
            point: LatLng(lat, lng),
            width: size,
            height: size,
            child: GestureDetector(
              onTap: () => g.length == 1 ? _showHouse(g.first) : _map.move(LatLng(lat, lng), math.min(cam.zoom + 2, 19)),
              child: Container(
                alignment: Alignment.center,
                decoration: BoxDecoration(
                  color: g.length == 1 ? houseColor(g.first) : Theme.of(context).colorScheme.primary.withValues(alpha: 0.85),
                  shape: BoxShape.circle,
                  border: Border.all(color: Colors.white, width: 2),
                ),
                child: g.length == 1 ? null : Text('${g.length}', style: const TextStyle(color: Colors.white, fontWeight: FontWeight.bold, fontSize: 12)),
              ),
            ),
          );
        }(),
    ];
  }

  void _showHouse(Map<String, dynamic> h) {
    final s = context.read<AppState>();
    showModalBottomSheet(
      context: context,
      showDragHandle: true,
      builder: (_) => SafeArea(
        child: Column(mainAxisSize: MainAxisSize.min, children: [
          ChangeNotifierProvider.value(value: s, child: HouseTile(h)),
          Padding(
            padding: const EdgeInsets.fromLTRB(16, 0, 16, 16),
            child: FilledButton.icon(
              icon: const Icon(Icons.open_in_new),
              label: const Text('Mở hồ sơ'),
              onPressed: () {
                Navigator.pop(context);
                Navigator.of(context).push(MaterialPageRoute(builder: (_) => HouseDetailScreen(id: h['id'] as String)));
              },
            ),
          ),
        ]),
      ),
    );
  }

  Future<void> _locate() async {
    final p = await currentPosition(context);
    if (p == null || !mounted) return;
    setState(() => _me = p);
    _map.move(LatLng(p.latitude, p.longitude), math.max(_map.camera.zoom, 18));
  }

  /// "Tìm nhà gần đây": houses within 100 m of the current position.
  Future<void> _nearby() async {
    final s = context.read<AppState>();
    final p = _me ?? await currentPosition(context);
    if (p == null || !mounted) return;
    setState(() => _me = p);
    final list = await s.repo.nearbyHouses(p.longitude, p.latitude, radiusM: 100);
    if (!mounted) return;
    showModalBottomSheet(
      context: context,
      showDragHandle: true,
      isScrollControlled: true,
      builder: (_) => DraggableScrollableSheet(
        expand: false,
        initialChildSize: 0.5,
        builder: (_, sc) => ChangeNotifierProvider.value(
          value: s,
          child: list.isEmpty
              ? const Center(child: Text('Không có nhà nào trong bán kính 100 m'))
              : ListView(controller: sc, children: [
                  Padding(padding: const EdgeInsets.all(12), child: Text('${list.length} nhà trong bán kính 100 m', style: const TextStyle(fontWeight: FontWeight.bold))),
                  for (final (h, d) in list) HouseTile(h, trailing: Text('${d.round()} m')),
                ]),
        ),
      ),
    );
  }

  /// Offline basemap pack for the assigned hamlets (or the whole commune).
  Future<void> _downloadOffline() async {
    final s = context.read<AppState>();
    final hamlets = s.repo.hamlets.where((h) => h['assigned'] == true).toList();
    final source = hamlets.isEmpty ? s.repo.hamlets : hamlets;
    double minX = 180, minY = 90, maxX = -180, maxY = -90;
    for (final h in source) {
      for (final c in (h['boundary'] as List?) ?? const []) {
        final x = ((c as List)[0] as num).toDouble(), y = (c[1] as num).toDouble();
        minX = math.min(minX, x);
        minY = math.min(minY, y);
        maxX = math.max(maxX, x);
        maxY = math.max(maxY, y);
      }
    }
    if (minX > maxX) {
      final b = _map.camera.visibleBounds;
      minX = b.west;
      minY = b.south;
      maxX = b.east;
      maxY = b.north;
    }
    final maxZ = math.min(18, s.basemap.$3);
    final tiles = CachedTileProvider.tilesFor(minX, minY, maxX, maxY, 13, maxZ);
    final ok = await showDialog<bool>(
      context: context,
      builder: (_) => AlertDialog(
        title: const Text('Tải bản đồ ngoại tuyến'),
        content: Text('${hamlets.isEmpty ? 'Toàn phường' : 'Khu được phân công: ${hamlets.map((h) => h['name']).join(', ')}'}\n'
            'Mức thu phóng 13–$maxZ, khoảng ${fmtNum(tiles.length)} ô (~${(tiles.length * 18 / 1024).toStringAsFixed(0)} MB).\nNên dùng Wi-Fi.'),
        actions: [
          TextButton(onPressed: () => Navigator.pop(context, false), child: const Text('Hủy')),
          FilledButton(onPressed: () => Navigator.pop(context, true), child: const Text('Tải về')),
        ],
      ),
    );
    if (ok != true || !mounted) return;
    final progress = ValueNotifier<(int, int)>((0, tiles.length));
    var cancelled = false;
    showDialog(
      context: context,
      barrierDismissible: false,
      builder: (dc) => AlertDialog(
        title: const Text('Đang tải bản đồ'),
        content: ValueListenableBuilder(
          valueListenable: progress,
          builder: (_, v, _) => Column(mainAxisSize: MainAxisSize.min, children: [
            LinearProgressIndicator(value: v.$2 == 0 ? null : v.$1 / v.$2),
            const SizedBox(height: 8),
            Text('${fmtNum(v.$1)} / ${fmtNum(v.$2)} ô'),
          ]),
        ),
        actions: [TextButton(onPressed: () => cancelled = true, child: const Text('Dừng'))],
      ),
    );
    final (got, fail) = await s.tiles.download(s.downloadTemplate, tiles, onProgress: (d, t) => progress.value = (d, t), cancelled: () => cancelled);
    if (!mounted) return;
    Navigator.of(context, rootNavigator: true).pop();
    toast(context, 'Đã lưu ${fmtNum(got)} ô bản đồ${fail > 0 ? ', lỗi ${fmtNum(fail)} ô' : ''}', error: fail > 0 && got == 0);
  }

  @override
  Widget build(BuildContext context) {
    final s = context.watch<AppState>();
    final hamlets = s.repo.hamlets;
    final bm = s.basemap;
    return Stack(children: [
      FlutterMap(
        mapController: _map,
        options: MapOptions(
          initialCenter: _initialCenter,
          initialZoom: 16,
          maxZoom: 20,
          onMapReady: () => _load(_map.camera),
          onPositionChanged: (cam, _) => _onMove(cam),
          onLongPress: s.can('house.create')
              ? (_, ll) => Navigator.of(context).push(MaterialPageRoute(builder: (_) => SurveyFormScreen(initialPoint: ll)))
              : null,
        ),
        children: [
          TileLayer(urlTemplate: bm.$1, tileProvider: s.tiles, maxNativeZoom: bm.$3, maxZoom: 20, userAgentPackageName: 'vn.bluestar.blueaddress_mobile'),
          PolygonLayer(polygons: [
            for (final h in hamlets)
              if ((h['boundary'] as List?)?.isNotEmpty == true)
                Polygon(
                  points: (h['boundary'] as List).map((c) => LatLng(((c as List)[1] as num).toDouble(), (c[0] as num).toDouble())).toList(),
                  color: h['assigned'] == true ? Colors.blue.withValues(alpha: 0.06) : Colors.transparent,
                  borderColor: h['assigned'] == true ? Colors.blue.shade700 : Colors.grey,
                  borderStrokeWidth: h['assigned'] == true ? 3 : 1.5,
                  label: h['name'] as String?,
                ),
          ]),
          if (_showStreets)
            PolylineLayer(polylines: [
              for (final st in s.repo.streets)
                if (st.geometry != null) Polyline(points: st.geometry!.map((c) => LatLng(c[1], c[0])).toList(), strokeWidth: 3, color: Colors.indigo.withValues(alpha: 0.45)),
            ]),
          if (_me != null)
            CircleLayer(circles: [
              CircleMarker(point: LatLng(_me!.latitude, _me!.longitude), radius: _me!.accuracy, useRadiusInMeter: true, color: Colors.blue.withValues(alpha: 0.15), borderColor: Colors.blue, borderStrokeWidth: 1),
              CircleMarker(point: LatLng(_me!.latitude, _me!.longitude), radius: 8, color: Colors.blue, borderColor: Colors.white, borderStrokeWidth: 3),
            ]),
          Builder(builder: (ctx) => MarkerLayer(markers: _markers(MapCamera.of(ctx)))),
          RichAttributionWidget(attributions: [TextSourceAttribution(bm.$2)]),
        ],
      ),
      Positioned(
        right: 12,
        top: 12,
        child: Column(children: [
          _btn(Icons.my_location, 'Vị trí của tôi', _locate),
          _btn(Icons.radar, 'Nhà gần đây (100 m)', _nearby),
          _btn(s.satellite ? Icons.map : Icons.satellite_alt, s.satellite ? 'Bản đồ đường phố' : 'Ảnh vệ tinh', s.toggleSatellite),
          _btn(_showStreets ? Icons.alt_route : Icons.route, _showStreets ? 'Ẩn tim tuyến' : 'Hiện tim tuyến', () => setState(() => _showStreets = !_showStreets)),
          _btn(Icons.download_for_offline, 'Tải bản đồ ngoại tuyến', _downloadOffline),
        ]),
      ),
      if (_me != null && _me!.accuracy > s.repo.gpsThresholdM)
        Positioned(
          left: 12,
          top: 12,
          right: 72,
          child: Card(
            color: Colors.orange.shade100,
            child: Padding(padding: const EdgeInsets.all(8), child: Text('GPS sai số ${_me!.accuracy.round()} m (ngưỡng ${s.repo.gpsThresholdM} m)', style: const TextStyle(color: Colors.black))),
          ),
        ),
      if (s.can('house.create'))
        Positioned(
          right: 16,
          bottom: 16,
          child: FloatingActionButton.extended(
            heroTag: 'map-new',
            icon: const Icon(Icons.add_home_work),
            label: const Text('Lập hồ sơ'),
            onPressed: () => Navigator.of(context).push(MaterialPageRoute(builder: (_) => const SurveyFormScreen(useGps: true))),
          ),
        ),
      Positioned(
        left: 12,
        bottom: 16,
        child: Card(
          child: Padding(
            padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
            child: Text(s.can('house.create') ? 'Nhấn giữ trên bản đồ để lập hồ sơ tại điểm đó' : '${fmtNum(_houses.length)} nhà trong khung nhìn', style: const TextStyle(fontSize: 12)),
          ),
        ),
      ),
    ]);
  }

  Widget _btn(IconData icon, String tip, VoidCallback onTap) => Padding(
        padding: const EdgeInsets.only(bottom: 8),
        child: Material(
          elevation: 3,
          shape: const CircleBorder(),
          color: Theme.of(context).colorScheme.surface,
          child: IconButton(tooltip: tip, iconSize: 26, padding: const EdgeInsets.all(12), icon: Icon(icon), onPressed: onTap),
        ),
      );
}

/// Small helper so other screens can show "street name" for a GPS point.
String nearestStreetLabel(AppState s, double lng, double lat) {
  final n = s.repo.nearestStreets(lng, lat, take: 1);
  return n.isEmpty ? '' : '${n.first.street.name} (${n.first.pos.distanceM.round()} m, ${n.first.pos.side == Side.left ? 'trái' : 'phải'})';
}
