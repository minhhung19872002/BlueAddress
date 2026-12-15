import 'dart:async';
import 'dart:typed_data';

import 'package:flutter/material.dart';
import 'package:flutter_map/flutter_map.dart';
import 'package:image_picker/image_picker.dart';
import 'package:latlong2/latlong.dart';
import 'package:provider/provider.dart';
import 'package:uuid/uuid.dart';

import '../core/api.dart';
import '../core/app_state.dart';
import '../core/repo.dart';
import '../domain/numbering.dart';
import '../widgets/common.dart';
import 'house_detail_screen.dart';
import 'map_screen.dart';

class _Photo {
  _Photo(this.key, this.type, this.bytes);
  final String key;
  String type;
  final Uint8List bytes;
}

/// DD-05 Lập / cập nhật hồ sơ tại hiện trường. Lưu trên máy trước, đồng bộ sau (DD-06).
class SurveyFormScreen extends StatefulWidget {
  const SurveyFormScreen({super.key, this.existing, this.initialPoint, this.useGps = false, this.taskId});
  final Map<String, dynamic>? existing;
  /// DD-04: survey done inside a field task → the server links the house to the task (KS-03 progress).
  final String? taskId;
  final LatLng? initialPoint;
  final bool useGps;
  @override
  State<SurveyFormScreen> createState() => _SurveyFormScreenState();
}

final _squareBtn = OutlinedButton.styleFrom(shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(8)), padding: const EdgeInsets.all(4));

class _SurveyFormScreenState extends State<SurveyFormScreen> {
  final _form = GlobalKey<FormState>();
  final _number = TextEditingController();
  final _owner = TextEditingController();
  final _cccd = TextEditingController();
  final _phone = TextEditingController();
  final _rep = TextEditingController();
  final _households = TextEditingController();
  final _floors = TextEditingController();
  final _land = TextEditingController();
  final _floorArea = TextEditingController();
  final _oldAddress = TextEditingController();
  final _rawStreet = TextEditingController();
  final _notes = TextEditingController();
  final _reason = TextEditingController();

  double? _lng, _lat, _acc;
  String _locSource = 'Gps';
  String? _streetId, _hamletId, _buildingTypeId, _usageStatusId, _numberStatus;
  bool _needsPlate = false;
  bool _fromSuggestion = false, _needsReconfirm = false;
  bool _locating = false, _saving = false, _suggesting = false;
  LocalSuggestion? _suggestion;
  List<NearStreet> _nearStreets = [];
  List<(Map<String, dynamic>, double)> _nearby = [];
  List<String> _warnings = [];
  final List<_Photo> _photos = [];
  Timer? _validateDebounce;

  HouseRepo get repo => context.read<AppState>().repo;
  bool get isEdit => widget.existing != null;

  @override
  void initState() {
    super.initState();
    final e = widget.existing;
    if (e != null) {
      _number.text = (e['currentNumber'] as String?) ?? '';
      _owner.text = (e['ownerName'] as String?) ?? '';
      _rep.text = (e['representativeName'] as String?) ?? '';
      _households.text = e['householdCount']?.toString() ?? '';
      _floors.text = e['floors']?.toString() ?? '';
      _land.text = e['landAreaM2']?.toString() ?? '';
      _floorArea.text = e['floorAreaM2']?.toString() ?? '';
      _oldAddress.text = (e['oldAddress'] as String?) ?? '';
      _rawStreet.text = (e['rawStreetName'] as String?) ?? '';
      _notes.text = (e['notes'] as String?) ?? '';
      _lng = (e['lng'] as num?)?.toDouble();
      _lat = (e['lat'] as num?)?.toDouble();
      _streetId = e['streetId'] as String?;
      _hamletId = e['hamletId'] as String?;
      _buildingTypeId = e['buildingTypeId'] as String?;
      _usageStatusId = e['usageStatusId'] as String?;
      _numberStatus = e['numberStatus'] as String?;
      _needsPlate = e['needsPlate'] == true;
      _locSource = 'Map';
    } else {
      _numberStatus = 'HasNumber';
    }
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (widget.initialPoint != null) {
        _setPoint(widget.initialPoint!.longitude, widget.initialPoint!.latitude, null, 'Map');
      } else if (widget.useGps && !isEdit) {
        _gps();
      } else if (_lng != null) {
        _setPoint(_lng!, _lat!, _acc, _locSource, keepStreet: true);
      }
    });
  }

  Future<void> _gps() async {
    setState(() => _locating = true);
    final p = await currentPosition(context);
    if (!mounted) return;
    setState(() => _locating = false);
    if (p != null) _setPoint(p.longitude, p.latitude, p.accuracy, 'Gps');
  }

  /// New point → street suggestion, hamlet, nearby houses (30 m) and re-validation.
  Future<void> _setPoint(double lng, double lat, double? acc, String source, {bool keepStreet = false}) async {
    final near = repo.nearestStreets(lng, lat);
    final hamlet = repo.hamletAt(lng, lat);
    final nearby = await repo.nearbyHouses(lng, lat, excludeId: widget.existing?['id'] as String?);
    if (!mounted) return;
    setState(() {
      _lng = lng;
      _lat = lat;
      _acc = acc;
      _locSource = source;
      _nearStreets = near;
      _nearby = nearby;
      if (!keepStreet && near.isNotEmpty && (_streetId == null || !isEdit)) _streetId = near.first.street.id;
      if (hamlet != null) _hamletId = hamlet['id'] as String;
      _hamletId ??= repo.hamlets.length == 1 ? repo.hamlets.first['id'] as String : null;
      _suggestion = null;
    });
    _revalidate();
  }

  Future<void> _pickOnMap() async {
    final s = context.read<AppState>();
    final r = await Navigator.of(context).push<LatLng>(MaterialPageRoute(
      builder: (_) => ChangeNotifierProvider.value(value: s, child: _MapPicker(initial: _lat == null ? null : LatLng(_lat!, _lng!))),
    ));
    if (r != null) _setPoint(r.longitude, r.latitude, null, 'Map');
  }

  Future<void> _suggest() async {
    if (_streetId == null || _lng == null) {
      toast(context, 'Cần chọn tuyến đường và vị trí trước khi gợi ý số', error: true);
      return;
    }
    setState(() => _suggesting = true);
    try {
      final r = await repo.suggestNumber(
        streetId: _streetId!, lng: _lng!, lat: _lat!,
        houseId: widget.existing?['id'] as String?, synced: widget.existing?['houseCode'] != null,
      );
      if (mounted) setState(() => _suggestion = r);
      if (r == null && mounted) toast(context, 'Tuyến chưa có tim đường, không gợi ý được', error: true);
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message, error: true);
    } finally {
      if (mounted) setState(() => _suggesting = false);
    }
  }

  void _applySuggestion(String n) {
    _number.text = n;
    _fromSuggestion = true;
    _needsReconfirm = _suggestion?.offline == true;
    _numberStatus = 'HasNumber';
    _revalidate();
  }

  Future<void> _takePhoto(ImageSource src) async {
    final db = context.read<AppState>().db;
    try {
      final x = await ImagePicker().pickImage(source: src, maxWidth: 2048, imageQuality: 80);
      if (x == null) return;
      final bytes = await x.readAsBytes();
      final key = 'photo-${const Uuid().v7()}';
      await db.putFile(key, bytes, x.name.isEmpty ? 'photo.jpg' : x.name);
      final types = _photos.map((p) => p.type).toSet();
      setState(() => _photos.add(_Photo(key, types.contains('Facade') ? (types.contains('Plate') ? 'Current' : 'Plate') : 'Facade', bytes)));
    } catch (e) {
      if (mounted) toast(context, 'Không chụp được ảnh: $e', error: true);
    }
  }

  Map<String, dynamic> _input() {
    String? t(TextEditingController c) => c.text.trim().isEmpty ? null : c.text.trim();
    num? n(TextEditingController c) => num.tryParse(c.text.trim().replaceAll(',', '.'));
    return {
      'hamletId': _hamletId,
      'streetId': _streetId,
      if (_streetId == null) 'rawStreetName': t(_rawStreet),
      'currentNumber': _number.text.trim(),
      'numberStatus': _numberStatus,
      'ownerName': t(_owner),
      if (t(_cccd) != null) 'ownerIdNumber': t(_cccd),
      if (t(_phone) != null) 'ownerPhone': t(_phone),
      'representativeName': t(_rep),
      'householdCount': n(_households)?.toInt(),
      'floors': n(_floors)?.toInt(),
      'landAreaM2': n(_land),
      'floorAreaM2': n(_floorArea),
      'buildingTypeId': _buildingTypeId,
      'usageStatusId': _usageStatusId,
      'needsPlate': _needsPlate,
      'oldAddress': t(_oldAddress),
      'notes': t(_notes),
      'lng': _lng,
      'lat': _lat,
      'locationAccuracyM': _acc,
      'locationSource': _locSource,
      'source': 'Survey',
      if (widget.taskId != null) 'taskId': widget.taskId,
      'fromSuggestion': _fromSuggestion,
      'needsReconfirm': _needsReconfirm,
      if (t(_reason) != null) 'reason': t(_reason),
    }..removeWhere((k, v) => v == null);
  }

  void _revalidate() {
    _validateDebounce?.cancel();
    _validateDebounce = Timer(const Duration(milliseconds: 300), () async {
      final w = await repo.validate({..._input(), 'id': widget.existing?['id'] ?? ''});
      if (mounted) setState(() => _warnings = w);
    });
  }

  bool get _numberChanged => isEdit && HouseNumber.normalize(_number.text) != HouseNumber.normalize(widget.existing!['currentNumber'] as String?);
  bool get _numberLocked {
    final until = DateTime.tryParse('${widget.existing?['numberEditableUntil'] ?? ''}');
    return until != null && until.isBefore(DateTime.now());
  }

  Future<void> _save() async {
    if (!_form.currentState!.validate()) return;
    final required = ((repo.settings['requiredPhotoTypes'] as List?) ?? const ['Facade']).cast<String>();
    if (!isEdit) {
      final missing = required.where((t) => !_photos.any((p) => p.type == t)).toList();
      if (missing.isNotEmpty) {
        toast(context, 'Thiếu ảnh bắt buộc: ${missing.map((t) => repo.label('PhotoType', t).toLowerCase()).join(', ')}', error: true);
        return;
      }
    }
    if (_lng == null) {
      toast(context, 'Chưa có vị trí — bấm "Lấy GPS" hoặc "Chọn trên bản đồ"', error: true);
      return;
    }
    if (_numberChanged && _numberLocked && _reason.text.trim().isEmpty) {
      toast(context, 'Số nhà đã khóa: phải nhập lý do sửa số', error: true);
      return;
    }
    final close = _nearby.where((x) => x.$2 <= 10).toList();
    if (!isEdit && close.isNotEmpty) {
      final go = await showDialog<bool>(
        context: context,
        builder: (_) => AlertDialog(
          title: const Text('Có thể trùng hồ sơ'),
          content: Text('Đã có ${close.length} nhà cách vị trí này dưới 10 m:\n${close.map((x) => '• ${x.$1['currentNumber'] ?? 'Chưa số'} — ${x.$1['ownerName'] ?? ''} (${x.$2.round()} m)').join('\n')}\n\nVẫn lập hồ sơ mới?'),
          actions: [
            TextButton(onPressed: () => Navigator.pop(context, false), child: const Text('Xem lại')),
            FilledButton(onPressed: () => Navigator.pop(context, true), child: const Text('Vẫn lưu')),
          ],
        ),
      );
      if (go != true) return;
    }
    setState(() => _saving = true);
    try {
      final id = await repo.save(_input(), existing: widget.existing, photos: [for (final p in _photos) (p.key, p.type)]);
      if (!mounted) return;
      final online = context.read<AppState>().sync.online;
      toast(context, online ? 'Đã lưu và gửi lên máy chủ' : 'Đã lưu trên máy — sẽ đồng bộ khi có mạng');
      Navigator.of(context).pop();
      if (!isEdit) Navigator.of(context).push(MaterialPageRoute(builder: (_) => HouseDetailScreen(id: id)));
    } catch (e) {
      if (mounted) toast(context, 'Không lưu được: $e', error: true);
    } finally {
      if (mounted) setState(() => _saving = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final s = context.watch<AppState>();
    final r = s.repo;
    final cs = Theme.of(context).colorScheme;
    final street = r.streetById(_streetId);
    final enums = (r.boot['enums'] as Map?) ?? const {};
    final numberStatuses = ((enums['NumberStatus'] as Map?) ?? const {}).cast<String, dynamic>();
    final photoTypes = ((enums['PhotoType'] as Map?) ?? const {'Facade': 'Mặt tiền', 'Plate': 'Biển số', 'Current': 'Hiện trạng'}).cast<String, dynamic>();
    Widget section(String title) => Padding(padding: const EdgeInsets.fromLTRB(0, 20, 0, 8), child: Text(title, style: TextStyle(fontSize: 16, fontWeight: FontWeight.bold, color: cs.primary)));
    const gap = SizedBox(height: 12);

    return Scaffold(
      appBar: AppBar(title: Text(isEdit ? 'Cập nhật hồ sơ' : 'Lập hồ sơ mới'), actions: const [SyncBadge()]),
      bottomNavigationBar: SafeArea(
        child: Padding(
          padding: const EdgeInsets.all(12),
          child: FilledButton.icon(
            onPressed: _saving ? null : _save,
            icon: _saving ? const SizedBox(width: 20, height: 20, child: CircularProgressIndicator(strokeWidth: 2)) : const Icon(Icons.save),
            label: Text(s.sync.online ? 'Lưu hồ sơ' : 'Lưu trên máy (ngoại tuyến)'),
          ),
        ),
      ),
      body: Form(
        key: _form,
        onChanged: _revalidate,
        child: ListView(padding: const EdgeInsets.fromLTRB(16, 4, 16, 24), children: [
          // ---------- Vị trí ----------
          section('1. Vị trí'),
          Card(
            child: Padding(
              padding: const EdgeInsets.all(12),
              child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                if (_lng == null)
                  const Text('Chưa có tọa độ')
                else ...[
                  Text('${_lat!.toStringAsFixed(6)}, ${_lng!.toStringAsFixed(6)}', style: const TextStyle(fontWeight: FontWeight.w600)),
                  Text('Nguồn: ${r.label('LocationSource', _locSource)}${_acc != null ? ' · sai số ${_acc!.round()} m' : ''}'),
                  if (_acc != null && _acc! > r.gpsThresholdM)
                    Padding(
                      padding: const EdgeInsets.only(top: 6),
                      child: Text('⚠ Độ chính xác GPS kém (> ${r.gpsThresholdM} m). Chờ thêm, ra chỗ thoáng hoặc chọn trên bản đồ.', style: TextStyle(color: Colors.orange.shade900, fontWeight: FontWeight.w600)),
                    ),
                ],
                const SizedBox(height: 8),
                Row(children: [
                  Expanded(
                    child: OutlinedButton.icon(
                      onPressed: _locating ? null : _gps,
                      icon: _locating ? const SizedBox(width: 18, height: 18, child: CircularProgressIndicator(strokeWidth: 2)) : const Icon(Icons.gps_fixed),
                      label: const Text('Lấy GPS'),
                    ),
                  ),
                  const SizedBox(width: 8),
                  Expanded(child: OutlinedButton.icon(onPressed: _pickOnMap, icon: const Icon(Icons.place), label: const Text('Chọn trên bản đồ'))),
                ]),
              ]),
            ),
          ),
          if (_nearby.isNotEmpty)
            Card(
              color: Colors.amber.shade50,
              child: Padding(
                padding: const EdgeInsets.all(12),
                child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                  Text('Nhà đã có trong bán kính ${r.duplicateRadiusM} m (tránh lập trùng):', style: const TextStyle(fontWeight: FontWeight.bold, color: Colors.black)),
                  for (final (h, d) in _nearby.take(5))
                    Text('• ${h['currentNumber'] ?? 'Chưa số'} ${r.streetById(h['streetId'] as String?)?.name ?? ''} — ${h['ownerName'] ?? ''} (${d.round()} m)', style: const TextStyle(color: Colors.black)),
                ]),
              ),
            ),

          // ---------- Địa chỉ ----------
          section('2. Tuyến đường và số nhà'),
          if (_nearStreets.isNotEmpty) ...[
            const Text('Tuyến gần vị trí:'),
            Wrap(spacing: 6, children: [
              for (final n in _nearStreets.take(4))
                ChoiceChip(
                  label: Text('${n.street.name} · ${n.pos.distanceM.round()} m'),
                  selected: _streetId == n.street.id,
                  onSelected: (_) {
                    setState(() {
                      _streetId = n.street.id;
                      _suggestion = null;
                    });
                    _revalidate();
                  },
                ),
            ]),
            gap,
          ],
          _StreetField(
            value: street,
            onChanged: (st) {
              setState(() {
                _streetId = st?.id;
                _suggestion = null;
              });
              _revalidate();
            },
          ),
          if (_streetId == null) ...[
            gap,
            TextFormField(controller: _rawStreet, decoration: const InputDecoration(labelText: 'Tên đường (nếu chưa có trong danh mục)')),
          ],
          gap,
          DropdownButtonFormField<String>(
            initialValue: r.hamlets.any((h) => h['id'] == _hamletId) ? _hamletId : null,
            isExpanded: true,
            decoration: const InputDecoration(labelText: 'Khu phố / ấp *'),
            items: [for (final h in r.hamlets) DropdownMenuItem(value: h['id'] as String, child: Text(h['name'] as String))],
            onChanged: (v) => setState(() => _hamletId = v),
            validator: (v) => v == null ? 'Chọn khu phố' : null,
          ),
          gap,
          Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
            Expanded(
              child: TextFormField(
                controller: _number,
                textCapitalization: TextCapitalization.characters,
                style: const TextStyle(fontSize: 20, fontWeight: FontWeight.bold),
                decoration: const InputDecoration(labelText: 'Số nhà', hintText: 'VD: 15, 15A, 15/1'),
                onChanged: (_) => _fromSuggestion = false,
                validator: (v) => v != null && v.trim().isNotEmpty && HouseNumber.tryParse(v) == null ? 'Số nhà không đúng định dạng' : null,
              ),
            ),
            const SizedBox(width: 8),
            SizedBox(
              height: 60,
              child: FilledButton.tonalIcon(
                onPressed: _suggesting ? null : _suggest,
                icon: _suggesting ? const SizedBox(width: 18, height: 18, child: CircularProgressIndicator(strokeWidth: 2)) : const Icon(Icons.auto_fix_high),
                label: const Text('Gợi ý số'),
              ),
            ),
          ]),
          if (_suggestion != null)
            Card(
              color: _suggestion!.offline ? Colors.orange.shade50 : Colors.green.shade50,
              child: Padding(
                padding: const EdgeInsets.all(12),
                child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                  Row(children: [
                    Text('Đề xuất: ', style: TextStyle(color: Colors.grey.shade800)),
                    Text(_suggestion!.s.number, style: const TextStyle(fontSize: 22, fontWeight: FontWeight.bold, color: Colors.black)),
                    const Spacer(),
                    FilledButton(onPressed: () => _applySuggestion(_suggestion!.s.number), child: const Text('Dùng số này')),
                  ]),
                  Text(_suggestion!.s.reason.replaceAll(' → ', ': '), style: const TextStyle(color: Colors.black87)),
                  if (_suggestion!.offline)
                    const Padding(
                      padding: EdgeInsets.only(top: 4),
                      child: Text('Gợi ý ngoại tuyến theo dữ liệu trên máy — cần xác nhận lại khi đồng bộ.', style: TextStyle(color: Colors.deepOrange, fontWeight: FontWeight.w600)),
                    ),
                  if (_suggestion!.s.alternatives.isNotEmpty)
                    Wrap(spacing: 6, children: [
                      const Text('Phương án khác:', style: TextStyle(color: Colors.black87)),
                      for (final a in _suggestion!.s.alternatives) ActionChip(label: Text(a), onPressed: () => _applySuggestion(a)),
                    ]),
                ]),
              ),
            ),
          gap,
          DropdownButtonFormField<String>(
            initialValue: numberStatuses.containsKey(_numberStatus) ? _numberStatus : null,
            isExpanded: true,
            decoration: const InputDecoration(labelText: 'Trạng thái số nhà'),
            items: [for (final e in numberStatuses.entries) DropdownMenuItem(value: e.key, child: Text('${e.value}'))],
            onChanged: (v) => setState(() => _numberStatus = v),
          ),
          if (_numberChanged) ...[
            gap,
            TextFormField(
              controller: _reason,
              decoration: InputDecoration(labelText: _numberLocked ? 'Lý do sửa số nhà * (số đã khóa)' : 'Lý do sửa số nhà'),
              validator: (v) => _numberLocked && (v == null || v.trim().isEmpty) ? 'Bắt buộc nhập lý do' : null,
            ),
          ],
          gap,
          TextFormField(controller: _oldAddress, decoration: const InputDecoration(labelText: 'Địa chỉ cũ (nếu có)')),

          // ---------- Chủ hộ ----------
          section('3. Chủ hộ'),
          TextFormField(controller: _owner, textCapitalization: TextCapitalization.words, decoration: const InputDecoration(labelText: 'Họ tên chủ hộ')),
          gap,
          TextFormField(
            controller: _cccd,
            keyboardType: TextInputType.number,
            maxLength: 12,
            decoration: InputDecoration(labelText: 'Số CCCD', helperText: isEdit ? 'Để trống nếu không thay đổi' : null),
            validator: (v) => v != null && v.isNotEmpty && !RegExp(r'^\d{12}$').hasMatch(v.trim()) ? 'CCCD gồm 12 chữ số' : null,
          ),
          TextFormField(
            controller: _phone,
            keyboardType: TextInputType.phone,
            maxLength: 10,
            decoration: InputDecoration(labelText: 'Số điện thoại', helperText: isEdit ? 'Để trống nếu không thay đổi' : null),
            validator: (v) => v != null && v.isNotEmpty && !RegExp(r'^0\d{9}$').hasMatch(v.trim()) ? 'Số điện thoại gồm 10 chữ số, bắt đầu bằng 0' : null,
          ),
          TextFormField(controller: _rep, textCapitalization: TextCapitalization.words, decoration: const InputDecoration(labelText: 'Người đại diện / người cung cấp thông tin')),
          gap,
          TextFormField(controller: _households, keyboardType: TextInputType.number, decoration: const InputDecoration(labelText: 'Số hộ trong nhà')),

          // ---------- Công trình ----------
          section('4. Công trình'),
          DropdownButtonFormField<String>(
            initialValue: _catalogValue(r.boot['buildingTypes'], _buildingTypeId),
            isExpanded: true,
            decoration: const InputDecoration(labelText: 'Loại công trình'),
            items: _catalogItems(r.boot['buildingTypes']),
            onChanged: (v) => setState(() => _buildingTypeId = v),
          ),
          gap,
          DropdownButtonFormField<String>(
            initialValue: _catalogValue(r.boot['usageStatuses'], _usageStatusId),
            isExpanded: true,
            decoration: const InputDecoration(labelText: 'Hiện trạng sử dụng'),
            items: _catalogItems(r.boot['usageStatuses']),
            onChanged: (v) => setState(() => _usageStatusId = v),
          ),
          gap,
          Row(children: [
            Expanded(child: TextFormField(controller: _floors, keyboardType: TextInputType.number, decoration: const InputDecoration(labelText: 'Số tầng'))),
            const SizedBox(width: 8),
            Expanded(child: TextFormField(controller: _land, keyboardType: const TextInputType.numberWithOptions(decimal: true), decoration: const InputDecoration(labelText: 'DT đất (m²)'))),
            const SizedBox(width: 8),
            Expanded(child: TextFormField(controller: _floorArea, keyboardType: const TextInputType.numberWithOptions(decimal: true), decoration: const InputDecoration(labelText: 'DT sàn (m²)'))),
          ]),
          SwitchListTile(contentPadding: EdgeInsets.zero, title: const Text('Cần cấp / gắn biển số'), value: _needsPlate, onChanged: (v) => setState(() => _needsPlate = v)),
          TextFormField(controller: _notes, maxLines: 3, decoration: const InputDecoration(labelText: 'Ghi chú')),

          // ---------- Ảnh ----------
          section('5. Ảnh hiện trường'),
          Text('Bắt buộc: ${(((r.settings['requiredPhotoTypes'] as List?) ?? const ['Facade']).cast<String>()).map((t) => r.label('PhotoType', t).toLowerCase()).join(', ')}'
              '${isEdit ? ' (đã có trên hồ sơ thì không cần chụp lại)' : ''}'),
          const SizedBox(height: 8),
          Wrap(spacing: 8, runSpacing: 8, children: [
            for (final p in _photos)
              Stack(children: [
                ClipRRect(borderRadius: BorderRadius.circular(8), child: Image.memory(p.bytes, width: 110, height: 110, fit: BoxFit.cover)),
                Positioned(
                  left: 0,
                  right: 0,
                  bottom: 0,
                  child: Container(
                    color: Colors.black54,
                    child: DropdownButton<String>(
                      value: p.type,
                      isExpanded: true,
                      dropdownColor: Colors.black87,
                      style: const TextStyle(color: Colors.white, fontSize: 12),
                      underline: const SizedBox(),
                      items: [for (final e in photoTypes.entries) DropdownMenuItem(value: e.key, child: Text('${e.value}'))],
                      onChanged: (v) => setState(() => p.type = v ?? p.type),
                    ),
                  ),
                ),
                Positioned(
                  right: 0,
                  top: 0,
                  child: IconButton.filled(tooltip: 'Bỏ ảnh', iconSize: 16, icon: const Icon(Icons.close), onPressed: () => setState(() => _photos.remove(p))),
                ),
              ]),
            SizedBox(
              width: 110,
              height: 110,
              child: OutlinedButton(
                style: _squareBtn,
                onPressed: () => _takePhoto(ImageSource.camera),
                child: const Column(mainAxisAlignment: MainAxisAlignment.center, children: [Icon(Icons.photo_camera, size: 32), Text('Chụp ảnh', textAlign: TextAlign.center)]),
              ),
            ),
            SizedBox(
              width: 110,
              height: 110,
              child: OutlinedButton(
                style: _squareBtn,
                onPressed: () => _takePhoto(ImageSource.gallery),
                child: const Column(mainAxisAlignment: MainAxisAlignment.center, children: [Icon(Icons.photo_library, size: 32), Text('Thư viện', textAlign: TextAlign.center)]),
              ),
            ),
          ]),

          // ---------- Kiểm tra ----------
          if (_warnings.isNotEmpty) ...[
            section('Kiểm tra dữ liệu'),
            for (final w in _warnings)
              ListTile(dense: true, contentPadding: EdgeInsets.zero, leading: const Icon(Icons.warning_amber, color: Colors.orange), title: Text(w)),
          ],
        ]),
      ),
    );
  }

  List<DropdownMenuItem<String>> _catalogItems(Object? list) => [
        for (final c in ((list as List?) ?? const []).cast<Map<String, dynamic>>()) DropdownMenuItem(value: c['id'] as String, child: Text(c['name'] as String)),
      ];

  String? _catalogValue(Object? list, String? v) => ((list as List?) ?? const []).any((c) => (c as Map)['id'] == v) ? v : null;
}

/// Street picker with accent-insensitive search over names and aliases.
class _StreetField extends StatelessWidget {
  const _StreetField({required this.value, required this.onChanged});
  final StreetInfo? value;
  final ValueChanged<StreetInfo?> onChanged;

  @override
  Widget build(BuildContext context) {
    return InkWell(
      onTap: () async {
        final s = context.read<AppState>();
        final r = await showModalBottomSheet<StreetInfo?>(
          context: context,
          isScrollControlled: true,
          showDragHandle: true,
          builder: (_) => ChangeNotifierProvider.value(value: s, child: const _StreetSearch()),
        );
        if (r != null) onChanged(r);
      },
      child: InputDecorator(
        decoration: InputDecoration(
          labelText: 'Tuyến đường',
          suffixIcon: value == null ? const Icon(Icons.search) : IconButton(tooltip: 'Bỏ chọn', icon: const Icon(Icons.clear), onPressed: () => onChanged(null)),
        ),
        child: Text(value?.name ?? 'Chọn tuyến…', style: TextStyle(fontSize: 16, fontWeight: value == null ? null : FontWeight.w600)),
      ),
    );
  }
}

class _StreetSearch extends StatefulWidget {
  const _StreetSearch();
  @override
  State<_StreetSearch> createState() => _StreetSearchState();
}

class _StreetSearchState extends State<_StreetSearch> {
  String _q = '';
  @override
  Widget build(BuildContext context) {
    final list = context.read<AppState>().repo.searchStreets(_q);
    return SizedBox(
      height: MediaQuery.of(context).size.height * 0.75,
      child: Column(children: [
        Padding(
          padding: const EdgeInsets.symmetric(horizontal: 16),
          child: TextField(autofocus: true, decoration: const InputDecoration(prefixIcon: Icon(Icons.search), hintText: 'Tìm tên đường (không cần dấu)'), onChanged: (v) => setState(() => _q = v)),
        ),
        Expanded(
          child: ListView.builder(
            itemCount: list.length,
            itemBuilder: (_, i) => ListTile(
              title: Text(list[i].name),
              subtitle: list[i].aliases.isEmpty ? null : Text('Tên khác: ${list[i].aliases.join(', ')}'),
              onTap: () => Navigator.pop(context, list[i]),
            ),
          ),
        ),
      ]),
    );
  }
}

/// Pick a point: the map moves under a fixed cross-hair.
class _MapPicker extends StatefulWidget {
  const _MapPicker({this.initial});
  final LatLng? initial;
  @override
  State<_MapPicker> createState() => _MapPickerState();
}

class _MapPickerState extends State<_MapPicker> {
  final _map = MapController();
  @override
  Widget build(BuildContext context) {
    final s = context.watch<AppState>();
    final office = s.repo.settings['officeLocation'] as List?;
    final center = widget.initial ?? (office != null && office.length == 2 ? LatLng((office[1] as num).toDouble(), (office[0] as num).toDouble()) : const LatLng(10.5359, 106.4139));
    return Scaffold(
      appBar: AppBar(title: const Text('Chọn vị trí nhà')),
      body: Stack(children: [
        FlutterMap(
          mapController: _map,
          options: MapOptions(initialCenter: center, initialZoom: 18, maxZoom: 20),
          children: [
            TileLayer(urlTemplate: s.basemap.$1, tileProvider: s.tiles, maxNativeZoom: s.basemap.$3, maxZoom: 20, userAgentPackageName: 'vn.bluestar.blueaddress_mobile'),
            PolylineLayer(polylines: [
              for (final st in s.repo.streets)
                if (st.geometry != null) Polyline(points: st.geometry!.map((c) => LatLng(c[1], c[0])).toList(), strokeWidth: 3, color: Colors.indigo.withValues(alpha: 0.5)),
            ]),
          ],
        ),
        const IgnorePointer(child: Center(child: Padding(padding: EdgeInsets.only(bottom: 40), child: Icon(Icons.location_on, size: 48, color: Colors.red)))),
        Positioned(
          right: 12,
          top: 12,
          child: FloatingActionButton.small(heroTag: 'pick-sat', tooltip: 'Ảnh vệ tinh', onPressed: s.toggleSatellite, child: Icon(s.satellite ? Icons.map : Icons.satellite_alt)),
        ),
      ]),
      bottomNavigationBar: SafeArea(
        child: Padding(
          padding: const EdgeInsets.all(12),
          child: FilledButton.icon(icon: const Icon(Icons.check), label: const Text('Chọn điểm này'), onPressed: () => Navigator.pop(context, _map.camera.center)),
        ),
      ),
    );
  }
}
